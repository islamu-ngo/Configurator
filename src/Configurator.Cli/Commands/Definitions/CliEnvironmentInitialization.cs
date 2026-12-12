using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Core.Dotenv;
using static Configurator.Cli.CliDefinitionAuthoring;

namespace Configurator.Cli;

internal static class CliEnvironmentInitialization
{
    internal static async Task<CliCommandResult> ExecuteAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, string sourcePath, string root, CancellationToken cancellationToken)
    {
        ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
        int maximumBytes = invocation.Io.MaximumBytes;
        bool yaml = UseYaml(command);
        string destination = command.Output ?? Path.Combine(path1: root, path2: yaml ? "configurator.yaml" : "configurator.json");
        await ValidateDestinationAsync(files, sourcePath: sourcePath, destination: destination, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
        using CliInputBuffer input = await files.ReadAsync(sourcePath, maximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        string dialect = command.EnvironmentDialect!;
        EnvSchemaImportResult imported = EnvSchemaReader.Import(input.Bytes,
            new(dialect == "compose" ? EnvironmentDestinationDialect.Compose : EnvironmentDestinationDialect.DockerRun,
                command.OnUnsupported == "manual-secret" ? EnvSchemaUnsupportedPolicy.ManualSecret : EnvSchemaUnsupportedPolicy.Fail,
                EnvSchemaMetadata.Direct),
            cancellationToken);
        if (imported.LocatedTransformations.Count > 4096
            || imported.Diagnostics.Any(diagnostic => diagnostic.Code == "env-schema-limit"))
            return CliResults.Failure(CliExitCode.Data, code: "env-schema-limit", path: "/env-schema");
        CliMachineEnvSchemaReport report = Report(imported, dialect);
        if (imported.Candidate is not { } candidate)
            return Refusal(command, invocation, imported, report);

        byte[] bytes = CliDefinitionScaffold.Serialize(CreateSource(command, candidate), yaml, cancellationToken);
        if (bytes.Length > maximumBytes)
            throw new DefinitionFileException("definition-source-bound");
        Definition compiled = DefinitionAuthoringCompiler.Compile(Parse(bytes, yaml, cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
        CliCommandResult result = Receipt("authoring-source", yaml, bytes, status: "not-attempted", digest: compiled.Digest.Value)
            with
        { EnvSchemaReport = report };
        // The planner sizes the complete report with the operational receipt reserve. The report is not inline diagnostics.
        try { ledger.Plan(invocation, command, result); }
        catch (IOException) { return ReportDoesNotFit(); }
        using ICliPublicFilePreparation prepared = files.PrepareCreate(destination, bytes, maximumBytes, acceptIdentical: false);
        return await PublishAsync([prepared], result, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static bool UseYaml(CliCommand command) =>
        command.Format == "yaml" || command.Format is null && (command.Output is null || IsYaml(command.Output));

    private static async Task ValidateDestinationAsync(ICliAuthoringFiles files, string sourcePath, string destination,
        CancellationToken cancellationToken)
    {
        RejectSourceDestination(source: sourcePath, destination: destination, rejectDiscoveryCandidates: false);
        if (await files.ExistsAsync(destination, cancellationToken).ConfigureAwait(continueOnCapturedContext: false))
            throw new DefinitionFileException("definition-output-conflict");

        string fullDestination = Path.GetFullPath(destination);
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (SourceNames.Any(name => name.Equals(Path.GetFileName(fullDestination), comparison)))
        {
            string directory = Path.GetDirectoryName(fullDestination)!;
            foreach (string name in SourceNames)
            {
                string sibling = Path.Combine(path1: directory, path2: name);
                if (sibling.Equals(fullDestination, comparison)) continue;
                RejectSourceDestination(source: sourcePath, destination: sibling, rejectDiscoveryCandidates: false);
                if (await files.ExistsAsync(sibling, cancellationToken).ConfigureAwait(continueOnCapturedContext: false))
                    throw new DefinitionFileException("definition-output-conflict");
            }
        }
    }

    private static CliMachineEnvSchemaReport Report(EnvSchemaImportResult imported, string dialect) =>
        new(dialect, Array.AsReadOnly(imported.LocatedTransformations.Select(row =>
            new CliMachineEnvSchemaTransformation(Code: row.Entry.Code, Classification: row.Entry.Classification,
                Location: row.Position.ItemOrdinal == 0 ? "/header" : FormattableString.Invariant($"/items/{row.Position.ItemOrdinal}"),
                new(DocumentOrdinal: row.Position.DocumentOrdinal, Line: row.Position.Line, Column: row.Position.Column,
                    EndColumn: Math.Max(val1: row.Position.Column + 1, val2: row.Position.EndColumn)))).ToArray()));

    private static CliCommandResult Refusal(CliCommand command, CliInvocation invocation, EnvSchemaImportResult imported,
        CliMachineEnvSchemaReport report)
    {
        CliCommandResult refusal = CliResults.Failure(CliExitCode.Data, code: "definition-env-schema-refused", path: "/env-schema")
            with
        {
            EnvSchemaReport = report,
            Preparation = "incomplete",
            Diagnostics = imported.Diagnostics.Select(item => new CliMachineDiagnostic(Code: item.Code, Path: "/env-schema", Severity: "error")
            {
                Line = item.Path.Line,
                Column = item.Path.Column
            }).ToArray()
        };
        try { _ = CliMachineOutput.Serialize(command, refusal, invocation.Io.MaximumOutputBytes); }
        catch (IOException) { return ReportDoesNotFit(); }
        return refusal;
    }

    private static JsonObject CreateSource(CliCommand command, EnvSchemaCandidate candidate) =>
        CliDefinitionScaffold.Create(command, configuration: JsonNode.Parse(candidate.Configuration.GetRawText()),
            outputs: JsonNode.Parse(candidate.Outputs.GetRawText()));

    private static CliCommandResult ReportDoesNotFit() =>
        CliResults.Failure(CliExitCode.Io, code: "definition-env-schema-report-bound", path: "/env-schema");
}
