using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Core;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;

namespace Configurator.Cli.Execution.Handlers;

internal static class CliArtifactHandlers
{
    internal static Task<CliCommandResult> AssessAsync(ArtifactInput input, ArtifactDestination? destination,
        CliExecution invocation, CancellationToken token) =>
        WithArtifactAsync(input, invocation, (definition, artifact) =>
            CliArtifactInspection.AssessExistingAsync(input, destination, invocation, definition, artifact, invocation.Ledger, token), token);

    internal static Task<CliCommandResult> CompareAsync(ArtifactInput input, CliExecution invocation, CancellationToken token) =>
        WithArtifactAsync(input, invocation, (definition, artifact) =>
            CliArtifactInspection.CompareAsync(input, invocation, definition, artifact, token), token);

    internal static Task<CliCommandResult> ComposeAsync(ArtifactComposition command, CliExecution invocation, CancellationToken token) =>
        WithArtifactAsync(command.Source, invocation, (definition, artifact) =>
            ProcessAsync(command, invocation, definition, artifact, invocation.Ledger, token), token);

    private static async Task<CliCommandResult> WithArtifactAsync(ArtifactInput input, CliExecution invocation,
        Func<Definition, ArtifactDefinition, Task<CliCommandResult>> consume, CancellationToken token)
    {
        Definition definition = await CliIoOperations.DefinitionAsync(invocation, input.Definition, token).ConfigureAwait(continueOnCapturedContext: false);
        ArtifactDefinition? artifact = definition.Preparation.Artifacts.FirstOrDefault(item => item.Id == input.Artifact);
        if (artifact is null)
            return CliResults.Failure(CliExitCode.Validation, code: "artifact-unknown", path: "/artifact");
        if (input.Format is not null && artifact.Format.ToToken() != input.Format)
            return CliResults.Failure(CliExitCode.Usage, code: "artifact-format-mismatch", path: "/artifact");
        return await consume(definition, artifact).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task<CliCommandResult> ProcessAsync(ArtifactComposition command, CliExecution invocation,
        Definition definition, ArtifactDefinition artifact, CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        if (artifact.ApplySemantics == DefinitionTargetUpdateMode.Import && command.Destination is not null && command.Revision is null)
            return CliResults.Failure(CliExitCode.Blocked, code: "import-command-required", path: "/artifact");

        AnswerSnapshot answers = await CliIoOperations.AnswersAsync(invocation,
            path: command.Source.Answers ?? command.Source.Input!, revision: command.Source.InputRevision, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        if (command.Revision is { } revision && BindRevision(revision, definition, artifact, ref answers) is { } refusal)
            return refusal;
        return await ComposeAsync(command, invocation, definition, artifact, answers, ledger, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
    }

    private static CliCommandResult? BindRevision(RevisionBinding command, Definition definition,
        ArtifactDefinition artifact, ref AnswerSnapshot answers)
    {
        if (artifact.ApplySemantics != DefinitionTargetUpdateMode.Import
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

    private static async Task<CliCommandResult> ComposeAsync(ArtifactComposition command, CliExecution invocation,
        Definition definition, ArtifactDefinition artifact, AnswerSnapshot answers, CliOutcomeLedger ledger,
        CancellationToken cancellationToken)
    {
        DefinitionValidationResult validation = DefinitionValidator.Validate(definition.Preparation, answers, cancellationToken);
        if (command.Revision?.RevisionField is { } revisionId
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
            if (command.Source.Answers is not null && !await CliArtifactEquivalence.MatchesInputAsync(
                invocation, command.Source.Input!, artifact, outputBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false))
                return CliResults.Failure(CliExitCode.Data, code: "artifact-projection-mismatch", path: "/input");
            if (command.Baseline is not null)
                return await DiffAsync(command, invocation, definition, artifact, outputBytes, cancellationToken)
                    .ConfigureAwait(continueOnCapturedContext: false);
            if (command.CoverageOnly)
                return CliResults.Success(coverage: coverage);

            CliCommandResult result = Plan(command, definition, artifact, validation, coverage, output);
            return await PublishAsync(command, invocation, artifact, outputBytes, result, ledger, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
        }
        finally { Clear(outputBytes); }
    }

    private static async Task<CliCommandResult> DiffAsync(ArtifactComposition command, CliExecution invocation,
        Definition definition, ArtifactDefinition artifact, ReadOnlyMemory<byte> outputBytes, CancellationToken cancellationToken)
    {
        if (command.Source.Answers is not null)
        {
            bool equal = await CliArtifactEquivalence.MatchesInputAsync(invocation, command.Baseline!, artifact, outputBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            var compared = new CliMachineCoverage(coveredKeys: equal ? [artifact.Id] : [], missingKeys: equal ? [] : [artifact.Id]);
            return CliResults.Success(coverage: compared);
        }
        AnswerSnapshot baseline = await CliIoOperations.AnswersAsync(invocation, command.Baseline!, command.Source.InputRevision, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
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


    private static CliCommandResult Plan(ArtifactComposition command, Definition definition, ArtifactDefinition artifact,
        DefinitionValidationResult validation, CliMachineCoverage coverage, DefinitionArtifact output)
    {
        bool write = command.Destination is not null;
        var hostReadiness = new CliMachineReadiness("incomplete", missingKeys: ["host-validation-required"], blockedKeys: []);
        var receipt = new CliMachineArtifact
        {
            Kind = "definition-artifact",
            Id = artifact.Id,
            MediaType = output.MediaType,
            Digest = output.Digest.Value,
            Sensitivity = "restricted",
            PathIntent = write ? CliResults.PathIntent(command.Destination?.Output) : "input",
            WriteStatus = write ? command.Destination?.DryRun == true ? "planned" : "not-attempted" : "none"
        };
        return CliResults.Success([receipt], coverage, hostReadiness) with
        {
            DefinitionDigest = definition.Digest.Value,
            Preparation = "ready",
            Diagnostics = validation.Diagnostics.Select(CliResults.Diagnostic).ToArray()
        };
    }

    private static async Task<CliCommandResult> PublishAsync(ArtifactComposition command, CliExecution invocation,
        ArtifactDefinition artifact, ReadOnlyMemory<byte> outputBytes, CliCommandResult result, CliOutcomeLedger ledger,
        CancellationToken cancellationToken)
    {
        if (command.Destination?.Output == "-") return CliResults.Failure(CliExitCode.Blocked, code: "restricted-stdout", path: "/output");
        if (command.Destination is null || command.Destination.DryRun) return result;
        ledger.Plan(result);
        cancellationToken.ThrowIfCancellationRequested();
        ledger.BeginPublication();
        CliPublicationResult publication = await invocation.Io.Output.WriteArtifactAsync(command.Destination.Output!,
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
