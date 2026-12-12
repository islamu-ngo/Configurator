using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Core;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;

namespace Configurator.Cli;

internal static class CliArtifactHandlers
{
    internal static async Task<CliCommandResult> ExecuteAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        if (command.SourceFormat is not null)
            return await CliLocalPreparation.ExecuteAsync(command, invocation, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        Definition definition = await CliIoOperations.DefinitionAsync(invocation, command.Definition!, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        if (command.Operation is "bundle-check" or "bundle-create")
            return await CliArtifactBundleHandler.ExecuteAsync(command, invocation, definition, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        ArtifactDefinition? artifact = definition.Preparation.Artifacts.FirstOrDefault(item => item.Id == command.Artifact);
        if (artifact is null)
            return CliResults.Failure(CliExitCode.Validation, code: "artifact-unknown", path: "/artifact");
        return await ProcessAsync(command, invocation, definition, artifact, ledger, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task<CliCommandResult> ProcessAsync(CliCommand command, CliInvocation invocation,
        Definition definition, ArtifactDefinition artifact, CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        if (command.Format is not null && artifact.Format.ToToken() != command.Format)
            return CliResults.Failure(CliExitCode.Usage, code: "artifact-format-mismatch", path: "/artifact");
        if (artifact.ApplySemantics == DefinitionTargetUpdateMode.Import && command.Operation == "create")
            return CliResults.Failure(CliExitCode.Blocked, code: "import-command-required", path: "/artifact");

        if (command.Operation is "check-existing" or "prefill")
            return await CliArtifactInspection.AssessExistingAsync(command, invocation, definition, artifact, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        if (command.Operation == "compare")
            return await CliArtifactInspection.CompareAsync(command, invocation, definition, artifact, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);

        AnswerSnapshot answers = await CliIoOperations.AnswersAsync(invocation,
            path: command.Answers ?? command.Input!, revision: command.InputRevision, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        if (command.Operation == "import" && BindRevision(command, definition, artifact, ref answers) is { } refusal)
            return refusal;
        return await ComposeAsync(command, invocation, definition, artifact, answers, ledger, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
    }

    private static CliCommandResult? BindRevision(CliCommand command, Definition definition,
        ArtifactDefinition artifact, ref AnswerSnapshot answers)
    {
        if (artifact.ApplySemantics != DefinitionTargetUpdateMode.Import
            || command.RevisionField is null
            || definition.Preparation.Fields.SingleOrDefault(field => field.Id == command.RevisionField) is not { Type: "string" } revision
            || !CopiesRevision(artifact, revision.Name))
            return CliResults.Failure(CliExitCode.Blocked, "revision-projection-required");
        string revisionName = revision.Name;
        if (answers.Values.TryGetValue(revisionName, out JsonElement supplied)
            && (supplied.ValueKind != JsonValueKind.String || supplied.GetString() != command.ExpectedRevision))
            return CliResults.Failure(CliExitCode.Validation, code: "revision-conflict", path: "/input");
        if (answers.Omitted.Any(path => path.Segments.Count == 1 && path.Segments[0] == revisionName))
            return CliResults.Failure(CliExitCode.Validation, code: "revision-conflict", path: "/input");
        var values = answers.Values.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
        values[revisionName] = JsonSerializer.SerializeToElement(command.ExpectedRevision);
        answers = new(answers.InputRevision, values, answers.Omitted);
        return null;
    }

    private static CliCommandResult Incomplete(Definition definition, DefinitionValidationResult validation,
        CliMachineCoverage coverage)
    {
        bool missingOnly = validation.Diagnostics.All(item =>
            item.Severity == DefinitionDiagnosticSeverity.Warning || item.Code == "value-required");
        var readiness = new CliMachineReadiness("incomplete",
            missingKeys: coverage.MissingKeys.Count > 0 ? coverage.MissingKeys : ["input-invalid"], blockedKeys: []);
        return new()
        {
            Exit = missingOnly ? CliExitCode.Incomplete : CliExitCode.Validation,
            Diagnostics = validation.Diagnostics.Select(CliResults.Diagnostic).ToArray(),
            Coverage = coverage,
            Readiness = readiness,
            DefinitionDigest = definition.Digest.Value,
            Preparation = "incomplete"
        };
    }

    private static async Task<CliCommandResult> ComposeAsync(CliCommand command, CliInvocation invocation,
        Definition definition, ArtifactDefinition artifact, AnswerSnapshot answers, CliOutcomeLedger ledger,
        CancellationToken cancellationToken)
    {
        DefinitionValidationResult validation = DefinitionValidator.Validate(definition.Preparation, answers, cancellationToken);
        if (command.RevisionField is { } revisionId
            && validation.FindField(revisionId) is not { IsActive: true, IsProvided: true, HasError: false })
            return CliResults.Failure(CliExitCode.Blocked, "revision-projection-required");
        CliMachineCoverage coverage = CliResults.Coverage(validation);
        if (!validation.IsReady)
            return Incomplete(definition, validation, coverage);
        DefinitionArtifactResult composed = DefinitionArtifactComposer.Compose(definition.Preparation, artifact.Id, answers, cancellationToken);
        if (!composed.Succeeded)
            return CliResults.Failure(CliExitCode.Validation, code: "artifact-composition-failed", path: "/input");
        using DefinitionArtifact output = composed.Artifact!;
        ReadOnlyMemory<byte> outputBytes = output.Bytes;
        try
        {
            if (command.Answers is not null && !await CliArtifactEquivalence.MatchesInputAsync(
                invocation, command.Input!, artifact, outputBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false))
                return CliResults.Failure(CliExitCode.Data, code: "artifact-projection-mismatch", path: "/input");
            if (command.Operation == "diff")
                return await DiffAsync(command, invocation, definition, artifact, outputBytes, cancellationToken)
                    .ConfigureAwait(continueOnCapturedContext: false);
            if (command.Operation == "coverage")
                return CliResults.Success(coverage: coverage);

            CliCommandResult result = Plan(command, definition, artifact, validation, coverage, output);
            return await PublishAsync(command, invocation, artifact, outputBytes, result, ledger, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
        }
        finally { Clear(outputBytes); }
    }

    private static async Task<CliCommandResult> DiffAsync(CliCommand command, CliInvocation invocation,
        Definition definition, ArtifactDefinition artifact, ReadOnlyMemory<byte> outputBytes, CancellationToken cancellationToken)
    {
        if (command.Answers is not null)
        {
            bool equal = await CliArtifactEquivalence.MatchesInputAsync(invocation, command.Baseline!, artifact, outputBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            var compared = new CliMachineCoverage(coveredKeys: equal ? [artifact.Id] : [], missingKeys: equal ? [] : [artifact.Id]);
            return CliResults.Success(coverage: compared);
        }
        AnswerSnapshot baseline = await CliIoOperations.AnswersAsync(invocation, command.Baseline!, command.InputRevision, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        DefinitionArtifactResult previous = DefinitionArtifactComposer.Compose(definition.Preparation, artifact.Id, baseline, cancellationToken);
        if (!previous.Succeeded)
            return CliResults.Failure(CliExitCode.Validation, code: "baseline-invalid", path: "/baseline");
        using DefinitionArtifact prior = previous.Artifact!;
        ReadOnlyMemory<byte> priorBytes = prior.Bytes;
        try
        {
            bool same = priorBytes.Span.SequenceEqual(outputBytes.Span);
            var facts = new CliMachineCoverage(coveredKeys: same ? [artifact.Id] : [], missingKeys: same ? [] : [artifact.Id]);
            return CliResults.Success(coverage: facts);
        }
        finally { Clear(priorBytes); }
    }

    private static bool WritesOutput(CliCommand command) => command.Operation is "create" or "import";

    private static CliCommandResult Plan(CliCommand command, Definition definition, ArtifactDefinition artifact,
        DefinitionValidationResult validation, CliMachineCoverage coverage, DefinitionArtifact output)
    {
        bool write = WritesOutput(command);
        var hostReadiness = new CliMachineReadiness("incomplete", missingKeys: ["host-validation-required"], blockedKeys: []);
        var receipt = new CliMachineArtifact
        {
            Kind = "definition-artifact",
            Id = artifact.Id,
            MediaType = output.MediaType,
            Digest = output.Digest.Value,
            Sensitivity = "restricted",
            PathIntent = write ? CliResults.PathIntent(command.Output) : "input",
            WriteStatus = write ? command.DryRun ? "planned" : "not-attempted" : "none"
        };
        return CliResults.Success([receipt], coverage, hostReadiness) with
        {
            DefinitionDigest = definition.Digest.Value,
            Preparation = "ready",
            Diagnostics = validation.Diagnostics.Select(CliResults.Diagnostic).ToArray()
        };
    }

    private static async Task<CliCommandResult> PublishAsync(CliCommand command, CliInvocation invocation,
        ArtifactDefinition artifact, ReadOnlyMemory<byte> outputBytes, CliCommandResult result, CliOutcomeLedger ledger,
        CancellationToken cancellationToken)
    {
        if (command.Output == "-") return CliResults.Failure(CliExitCode.Blocked, code: "restricted-stdout", path: "/output");
        if (!WritesOutput(command) || command.DryRun) return result;
        ledger.Plan(invocation, command, result);
        cancellationToken.ThrowIfCancellationRequested();
        ledger.BeginPublication();
        CliPublicationResult publication = await invocation.Io.Output.WriteArtifactAsync(command.Output!,
            artifact.Format == DefinitionArtifactFormat.Dotenv ? ArtifactKind.Environment : ArtifactKind.Configuration,
            outputBytes, invocation.Io.MaximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        return ledger.Apply(publication, result);
    }

    private static void Clear(ReadOnlyMemory<byte> bytes)
    {
        if (MemoryMarshal.TryGetArray(bytes, out ArraySegment<byte> segment))
            CryptographicOperations.ZeroMemory(segment.AsSpan());
    }

    private static bool CopiesRevision(ArtifactDefinition artifact, string field)
    {
        JsonElement projection = artifact.Projection;
        if (projection.TryGetProperty("when", out _)) return false;
        if (projection.GetProperty("op").GetString() == "copy")
        {
            JsonElement rootReference = projection.GetProperty("reference");
            return rootReference.GetProperty("scope").GetString() == "root"
                && rootReference.GetProperty("path").GetString() is { Length: 0 };
        }

        // An unconditional top-level copy ensures the option is actually emitted.
        string fieldPointer = DefinitionPath.FromSegments([field]).ToPointer();
        return projection.GetProperty("op").GetString() == "object"
            && projection.GetProperty("members").EnumerateObject().Any(member =>
                member.Value.GetProperty("op").GetString() == "copy"
                && member.Value.GetProperty("reference").GetProperty("scope").GetString() == "root"
                && member.Value.GetProperty("reference").GetProperty("path").GetString() == fieldPointer
                && !member.Value.TryGetProperty("when", out _));
    }
}
