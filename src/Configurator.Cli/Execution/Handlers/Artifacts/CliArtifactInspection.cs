using System.Collections.ObjectModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Core;
using Configurator.Core.Definitions;

namespace Configurator.Cli.Execution.Handlers;

internal static class CliArtifactInspection
{
    internal static async Task<CliCommandResult> CompareAsync(ArtifactInput command, CliExecution invocation,
        Definition definition, ArtifactDefinition artifact, CancellationToken cancellationToken)
    {
        AnswerSnapshot? context = command.Answers is null ? null
            : await CliIoOperations.AnswersAsync(invocation, path: command.Answers, revision: command.InputRevision, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        using CliInputBuffer source = await CliIoOperations.ReadAsync(invocation, command.Input!, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        using DefinitionImportAssessment<DefinitionImportReport> assessment = DefinitionImport.Inspect(definition, artifact.Id, source.Bytes,
            context, cancellationToken);
        DefinitionImportReport report = assessment.Report;
        string compatibility = Compatibility(report);
        CliExitCode exit = ExitCode(report);
        CliMachineFinding[] findings = Findings(report);
        return new()
        {
            Exit = exit,
            Diagnostics = report.ExecutionCompleted ? [] : [new(Code: report.Code, Path: "/input", Severity: "error")],
            Readiness = new("unassessed", missingKeys: [], blockedKeys: []),
            DefinitionDigest = report.DefinitionDigest,
            Completion = report.ExecutionCompleted ? "completed" : "failed",
            Preparation = "not-evaluated",
            Assessment = new()
            {
                DefinitionDigest = report.DefinitionDigest,
                ArtifactId = artifact.Id,
                Compatibility = compatibility,
                Coverage = report.CoverageComplete ? "complete" : "incomplete",
                Inventory = report.InventoryComplete ? "complete" : "stopped",
                Autofill = report.AutofillEligible ? "eligible" : "ineligible",
                RetainedCount = report.RetainedFindingCount,
                Total = report.TotalFindingCount,
                Findings = findings
            }
        };
    }

    private static string Compatibility(DefinitionImportReport report) => report.Compatibility switch
    {
        DefinitionImportCompatibility.Compatible => "compatible",
        DefinitionImportCompatibility.ChangesRequired => "changes-required",
        DefinitionImportCompatibility.Incomplete => "incomplete",
        DefinitionImportCompatibility.Unsupported => "unsupported",
        DefinitionImportCompatibility.InvalidInput => "invalid-input",
        _ => throw new InvalidOperationException("assessment-classification")
    };

    private static CliExitCode ExitCode(DefinitionImportReport report) => report.Compatibility switch
    {
        DefinitionImportCompatibility.InvalidInput => CliExitCode.Data,
        DefinitionImportCompatibility.Unsupported => CliExitCode.Blocked,
        DefinitionImportCompatibility.ChangesRequired => CliExitCode.Validation,
        _ when !report.CoverageComplete || !report.InventoryComplete => CliExitCode.Incomplete,
        DefinitionImportCompatibility.Incomplete => CliExitCode.Incomplete,
        _ => CliExitCode.Success
    };

    private static CliMachineFinding[] Findings(DefinitionImportReport report) =>
        report.Findings.Select(finding => new CliMachineFinding(
            Classification: finding.Kind switch
            {
                DefinitionImportFindingKind.MissingRequired => "missing-required",
                DefinitionImportFindingKind.InvalidSuppliedValue => "invalid-supplied-value",
                DefinitionImportFindingKind.UnrecognizedInput => "unrecognized-input",
                DefinitionImportFindingKind.StructuralOutputChange => "structural-output-change",
                DefinitionImportFindingKind.Unassessed => "unassessed",
                DefinitionImportFindingKind.ContextDerivedValue => "context-derived-value",
                DefinitionImportFindingKind.Advisory => "advisory",
                _ => throw new InvalidOperationException("assessment-finding")
            }, Code: finding.Code,
            finding.Source is { } location ? new(Array.AsReadOnly(location.Ordinals.ToArray())) : null,
            finding.Schema is { } schema ? new(schema.FieldId.ToString(), BoundedSchemaPath(schema.RelativePath)) : null))
            .OrderBy(item => item.Classification, StringComparer.Ordinal)
            .ThenBy(item => item.Code, StringComparer.Ordinal)
            .ThenBy(item => JsonSerializer.Serialize(item.Schema, CliJsonContext.Default.CliMachineFindingSchema), StringComparer.Ordinal)
            .ThenBy(item => JsonSerializer.Serialize(item.Source, CliJsonContext.Default.CliMachineFindingSource), StringComparer.Ordinal)
            .ToArray();

    // Long declared paths navigate to a safe enclosing schema, never a private imported key.
    private static ReadOnlyCollection<string> BoundedSchemaPath(IReadOnlyList<string> path)
    {
        var result = new List<string>();
        int characters = 0;
        foreach (string segment in path.Take(32))
        {
            if (segment.Length > 256 - characters) break;
            characters += segment.Length;
            result.Add(segment);
        }
        return result.AsReadOnly();
    }

    internal static async Task<CliCommandResult> AssessExistingAsync(ArtifactInput command, ArtifactDestination? destination, CliExecution invocation,
        Definition definition, ArtifactDefinition artifact, CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        AnswerSnapshot current = command.Answers is null
            ? new(long.Parse(command.InputRevision, CultureInfo.InvariantCulture),
                new Dictionary<string, JsonElement>(StringComparer.Ordinal))
            : await CliIoOperations.AnswersAsync(invocation, path: command.Answers, revision: command.InputRevision, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        using CliInputBuffer source = await CliIoOperations.ReadAsync(invocation, command.Input!, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        using DefinitionImportAssessment<DefinitionImportReport> assessment = DefinitionImport.Inspect(definition, artifact.Id, source.Bytes,
            current, cancellationToken);
        DefinitionImportResult result = assessment.AssessAutofill(current, cancellationToken: cancellationToken);
        if (!result.Succeeded)
            return AutofillFailure(result.Code);

        DefinitionValidationResult validation = DefinitionValidator.Validate(definition.Preparation, result.Answers!, cancellationToken);
        CliMachineCoverage coverage = CliResults.Coverage(validation);
        var readiness = validation.IsReady ? CliResults.Ready()
            : new CliMachineReadiness("incomplete", missingKeys: coverage.MissingKeys, blockedKeys: []);
        if (destination is null)
            return CliResults.Success(coverage: coverage, readiness: readiness) with
            {
                DefinitionDigest = definition.Digest.Value,
                Preparation = validation.IsReady ? "ready" : "incomplete"
            };

        if (destination.Output == "-")
            return CliResults.Failure(CliExitCode.Blocked, code: "restricted-stdout", path: "/output");
        byte[] bytes = AnswerSnapshotCodec.Serialize(result.Answers!);
        try
        {
            CliCommandResult receipt = CliResults.Success([CliResults.Artifact(kind: "answer-snapshot", mediaType: "application/json", bytes,
                sensitivity: "restricted", pathIntent: CliResults.PathIntent(destination.Output),
                writeStatus: destination.DryRun ? "planned" : "not-attempted")], coverage, readiness)
                with
            { DefinitionDigest = definition.Digest.Value, Preparation = validation.IsReady ? "ready" : "incomplete" };
            if (destination.DryRun) return receipt;
            ledger.Plan(receipt);
            cancellationToken.ThrowIfCancellationRequested();
            ledger.BeginPublication();
            return ledger.Apply(await invocation.Io.Output.WriteArtifactAsync(destination.Output!, ArtifactKind.Configuration, bytes,
                invocation.Io.MaximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false), receipt);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static CliCommandResult AutofillFailure(string code) =>
        CliResults.Failure(code == "answer-conflict" ? CliExitCode.Validation
            : code == "inverse-unsupported" || code == "import-unsupported"
                ? CliExitCode.Blocked : CliExitCode.Data, code: code, path: "/input");
}
