using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Core.Dotenv;
using static Configurator.Cli.CliDefinitionAuthoring;

namespace Configurator.Cli;

internal static class CliDefinitionInitializationHandler
{
    private static readonly string[] SecretTerms = ["TOKEN", "PASSWORD", "SECRET", "CREDENTIAL", "PRIVATE_KEY", "API_KEY", "CONNECTION_STRING"];

    internal static async Task<CliCommandResult> ExecuteAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        string root = command.Root ?? ".";
        ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
        int maximumBytes = invocation.Io.MaximumBytes;
        if (command.FromEnvSchema is { } envSchema)
            return await InitializeEnvironmentAsync(command, invocation, ledger, sourcePath: envSchema, root: root, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
        if (command.ForkFrom is not null)
        {
            if (command.Output is null || command.FromSchema is not null || command.FromEnvExample is not null)
                return CliResults.Failure(CliExitCode.Usage, "definition-fork-options");
            using CliInputBuffer original = await files.ReadAsync(command.ForkFrom, maximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            bool yaml = IsYaml(command.ForkFrom);
            if (command.Format is not null && command.Format != (yaml ? "yaml" : "json") || IsYaml(command.Output) != yaml)
                return CliResults.Failure(CliExitCode.Usage, "definition-source-format");
            RejectSourceDestination(source: command.ForkFrom, destination: command.Output, rejectDiscoveryCandidates: false);
            byte[] fork = DefinitionAuthoringIdentityEditor.Fork(original.Bytes, yaml, Guid.NewGuid());
            Definition definition = DefinitionAuthoringCompiler.Compile(Parse(fork, yaml, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
            CliCommandResult forkResult = Receipt("authoring-source", yaml, fork, status: "not-attempted", digest: definition.Digest.Value);
            ledger.Plan(invocation, command, forkResult);
            using ICliPublicFilePreparation preparedFork = files.PrepareCreate(command.Output, fork, maximumBytes, acceptIdentical: false);
            return await PublishAsync([preparedFork], forkResult, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        }
        if (command.ProjectId is null || command.ProjectName is null || command.ApplicationVersion is null)
            return CliResults.Failure(CliExitCode.Usage, "definition-project-metadata-required");
        if (command.FromSchema is not null && command.FromEnvExample is not null)
            return CliResults.Failure(CliExitCode.Usage, "definition-scaffold-conflict");
        if (command.AcceptBoundedSemantics && command.FromSchema is null)
            return CliResults.Failure(CliExitCode.Usage, "definition-schema-required");
        string format = command.Format ?? (command.Output is null || IsYaml(command.Output) ? "yaml" : "json");
        if (format is not ("yaml" or "json")) return CliResults.Failure(CliExitCode.Usage, "definition-source-format");
        string output = command.Output ?? Path.Combine(path1: root, path2: format == "yaml" ? "configurator.yaml" : "configurator.json");
        if (command.Output is null)
            foreach (string name in SourceNames)
                if (await files.ExistsAsync(Path.Combine(path1: root, path2: name), cancellationToken).ConfigureAwait(continueOnCapturedContext: false))
                    throw new DefinitionFileException("definition-output-conflict");
        if (IsYaml(output) != (format == "yaml")) return CliResults.Failure(CliExitCode.Usage, "definition-source-format");
        JsonObject configuration = new() { ["type"] = "object", ["properties"] = new JsonObject(), ["additionalProperties"] = false };
        IReadOnlyList<DefinitionSchemaTransformation> transformations = [];
        if (command.FromSchema is not null)
        {
            DefinitionSchemaImportResult imported = await DefinitionSchemaSourceFiles.ImportAsync(files, maximumBytes,
                command.FromSchema, command.AcceptBoundedSemantics, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            configuration = JsonNode.Parse(imported.Configuration.GetRawText())!.AsObject();
            transformations = imported.Transformations;
        }
        else if (command.FromEnvExample is not null)
        {
            using CliInputBuffer example = await files.ReadAsync(command.FromEnvExample, maximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            configuration["properties"] = EnvironmentKeys(example.Bytes, cancellationToken);
        }
        JsonObject source = new()
        {
            ["$schema"] = DefinitionAuthoringCodec.SchemaId,
            ["identity"] = new JsonObject { ["familyId"] = Guid.NewGuid().ToString("D"), ["revision"] = 1 },
            ["project"] = new JsonObject { ["id"] = command.ProjectId, ["name"] = command.ProjectName },
            ["applicationVersions"] = new JsonArray(command.ApplicationVersion),
            ["configuration"] = configuration,
            ["outputs"] = new JsonObject
            {
                [command.FromEnvExample is null ? "config.json" : ".env"] = new JsonObject { ["format"] = command.FromEnvExample is null ? "json" : "dotenv" }
            }
        };
        if (command.FromEnvExample is not null)
        {
            var bindings = new JsonObject();
            foreach ((string name, _) in configuration["properties"]!.AsObject())
                bindings[name] = new JsonObject
                {
                    ["scope"] = "root",
                    ["path"] = DefinitionPath.FromSegments([name]).ToPointer()
                };
            source["outputs"]![".env"]!["bindings"] = bindings;
        }
        byte[] bytes = Serialize(source, format == "yaml", cancellationToken);
        Definition compiled = DefinitionAuthoringCompiler.Compile(Parse(bytes, format == "yaml", cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
        CliCommandResult result = Receipt("authoring-source", format == "yaml", bytes, status: "not-attempted", digest: compiled.Digest.Value) with
        { Diagnostics = transformations.Select(TransformationDiagnostic).ToArray() };
        ledger.Plan(invocation, command, result);
        using ICliPublicFilePreparation preparedSource = files.PrepareCreate(output, bytes, maximumBytes, acceptIdentical: false);
        return await PublishAsync([preparedSource], result, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task<CliCommandResult> InitializeEnvironmentAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, string sourcePath, string root, CancellationToken cancellationToken)
    {
        ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
        int maximumBytes = invocation.Io.MaximumBytes;
        bool yaml = command.Format == "yaml" || command.Format is null && (command.Output is null || IsYaml(command.Output));
        string destination = command.Output ?? Path.Combine(path1: root, path2: yaml ? "configurator.yaml" : "configurator.json");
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
        var report = new CliMachineEnvSchemaReport(dialect, Array.AsReadOnly(imported.LocatedTransformations.Select(row =>
            new CliMachineEnvSchemaTransformation(Code: row.Entry.Code, Classification: row.Entry.Classification,
                Location: row.Position.ItemOrdinal == 0 ? "/header" : FormattableString.Invariant($"/items/{row.Position.ItemOrdinal}"),
                new(DocumentOrdinal: row.Position.DocumentOrdinal, Line: row.Position.Line, Column: row.Position.Column,
                    EndColumn: Math.Max(val1: row.Position.Column + 1, val2: row.Position.EndColumn)))).ToArray()));
        if (imported.Candidate is not { } candidate)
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

        JsonObject source = new()
        {
            ["$schema"] = DefinitionAuthoringCodec.SchemaId,
            ["identity"] = new JsonObject { ["familyId"] = Guid.NewGuid().ToString("D"), ["revision"] = 1 },
            ["project"] = new JsonObject { ["id"] = command.ProjectId, ["name"] = command.ProjectName },
            ["applicationVersions"] = new JsonArray(command.ApplicationVersion),
            ["configuration"] = JsonNode.Parse(candidate.Configuration.GetRawText()),
            ["outputs"] = JsonNode.Parse(candidate.Outputs.GetRawText())
        };
        byte[] bytes = Serialize(source, yaml, cancellationToken);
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

        static CliCommandResult ReportDoesNotFit() =>
            CliResults.Failure(CliExitCode.Io, code: "definition-env-schema-report-bound", path: "/env-schema");
    }

    internal static CliMachineDiagnostic TransformationDiagnostic(DefinitionSchemaTransformation transformation)
    {
        string location = "/schema/documents/" + transformation.DocumentOrdinal.ToString(CultureInfo.InvariantCulture)
            + transformation.Location;
        // The machine envelope bounds diagnostic pointers; retain the nearest representable schema ancestor.
        while (location.Length > 256 || location.Any(char.IsControl))
            location = location[..location.LastIndexOf('/')];
        return new(Code: transformation.Code.ToLowerInvariant(), Path: location, Severity: transformation.Classification switch
        {
            "unsupported" => "error",
            "advisory" or "discarded" => "warning",
            _ => "info"
        });
    }

    private static JsonObject EnvironmentKeys(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var fields = new JsonObject();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        string text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes.Span);
        foreach (string line in text.Split('\n'))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
            int equals = trimmed.IndexOf('=');
            string key = equals < 0 ? "" : trimmed[..equals];
            if (key.StartsWith("export ", StringComparison.Ordinal)) key = key[7..];
            if (key.Length is < 1 or > 128 || !(char.IsAsciiLetter(key[0]) || key[0] == '_')
                || key.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_')
                || !keys.Add(key) || keys.Count > 1024)
                throw new DefinitionFileException("definition-env-example-invalid");
            bool secret = SecretTerms.Any(term => key.Contains(term, StringComparison.OrdinalIgnoreCase));
            fields[key] = new JsonObject
            {
                ["type"] = "string",
                ["x-configurator"] = new JsonObject { ["sensitivity"] = secret ? "secret" : "sensitive" }
            };
        }
        return fields;
    }

    private static byte[] Serialize(JsonObject source, bool yaml, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!yaml) return Encoding.UTF8.GetBytes(source.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        using JsonDocument document = JsonDocument.Parse(source.ToJsonString());
        var text = new StringBuilder();
        WriteYaml(document.RootElement, text, 0, cancellationToken);
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static void WriteYaml(JsonElement value, StringBuilder text, int indentation, CancellationToken cancellationToken)
    {
        foreach (JsonProperty property in value.EnumerateObject())
        {
            cancellationToken.ThrowIfCancellationRequested();
            text.Append(' ', indentation).Append(JsonSerializer.Serialize(property.Name)).Append(':');
            if (property.Value.ValueKind == JsonValueKind.Object && property.Value.EnumerateObject().Any())
            {
                text.Append('\n');
                WriteYaml(property.Value, text, indentation + 2, cancellationToken);
            }
            else text.Append(' ').Append(property.Value.GetRawText()).Append('\n');
        }
    }
}
