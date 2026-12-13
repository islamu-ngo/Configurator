using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;

namespace Configurator.Cli.Execution.Handlers;

internal static class CliArtifactBundleHandler
{
    internal static async Task<CliCommandResult> ExecuteAsync(BundleRequest command, CliExecution invocation,
        CancellationToken cancellationToken)
    {
        CliOutcomeLedger ledger = invocation.Ledger;
        Definition definition = await CliIoOperations.DefinitionAsync(invocation, command.Definition, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
        string[] ids = command.Artifacts!;
        if (definition.Preparation.Artifacts.Any(item => ids.Contains(item.Id, StringComparer.Ordinal)
            && item.ApplySemantics == DefinitionTargetUpdateMode.Import))
            return CliResults.Failure(CliExitCode.Blocked, code: "import-command-required", path: "/artifacts");
        AnswerSnapshot answers = await CliIoOperations.AnswersAsync(invocation, command.Input!, command.InputRevision, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        if (command.Destination is not null && command.Draft)
            return await DraftBundleAsync(command, invocation, definition, ids, answers, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);

        using DefinitionBundleResult bundle = DefinitionBundleComposer.Compose(definition.Preparation, ids, answers, cancellationToken);
        if (!bundle.Succeeded)
            return InvalidBundle(definition, bundle.Diagnostics);

        bool inspectedOnly = command.Destination is null || command.DryRun;
        var planned = CliResults.Success(bundle.Artifacts.Select(artifact =>
            new CliMachineArtifact
            {
                Kind = "definition-artifact",
                Id = artifact.ArtifactId,
                MediaType = artifact.MediaType,
                Digest = artifact.Digest.Value,
                Sensitivity = "restricted",
                PathIntent = CliResults.PathIntent(command.Output),
                WriteStatus = command.Destination is null ? "none" : command.DryRun ? "planned" : "not-attempted"
            }).ToArray(),
            new(coveredKeys: bundle.Artifacts.Select(item => item.ArtifactId), missingKeys: []),
            new("incomplete", missingKeys: ["host-validation-required"], blockedKeys: [])) with
        {
            DefinitionDigest = definition.Digest.Value,
            Preparation = "ready",
            Diagnostics = bundle.Diagnostics.Select(CliResults.Diagnostic).ToArray()
        };
        if (inspectedOnly) return planned;
        return await PublishAsync(command, invocation, ledger, planned, bundle.Artifacts, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
    }

    private static CliCommandResult InvalidBundle(Definition definition, IEnumerable<DefinitionDiagnostic> diagnostics) => new()
    {
        Exit = CliExitCode.Validation,
        Diagnostics = diagnostics.Select(CliResults.Diagnostic).ToArray(),
        Readiness = new("incomplete", missingKeys: ["input-invalid"], blockedKeys: []),
        DefinitionDigest = definition.Digest.Value,
        Preparation = "incomplete"
    };

    private static async Task<CliCommandResult> DraftBundleAsync(BundleRequest command, CliExecution invocation,
        Definition definition, string[] ids, AnswerSnapshot answers, CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        using DefinitionDraftBundleResult draftBundle = DefinitionDraftArtifactComposer.ComposeBundle(definition.Preparation, ids, answers, cancellationToken);
        if (!draftBundle.Succeeded)
            return InvalidBundle(definition, draftBundle.Diagnostics);

        Dictionary<string, string[]> deferredByArtifact = DeferredFields(draftBundle);
        bool hasDeferred = draftBundle.Completions.Count > 0;
        CliMachineDiagnostic[] diagnostics = draftBundle.Completions
            .Select(item => string.IsNullOrEmpty(item.FieldPath) ? "/" : item.FieldPath)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Select(path => new CliMachineDiagnostic(Code: "secret-deferred", Path: path, Severity: "warning"))
            .Concat(draftBundle.Diagnostics.Select(CliResults.Diagnostic))
            .ToArray();
        string[] usableIds = draftBundle.Artifacts
            .Where(artifact => !deferredByArtifact.ContainsKey(artifact.ArtifactId))
            .Select(artifact => artifact.ArtifactId)
            .ToArray();
        string[] deferredArtifactIds = draftBundle.Artifacts
            .Where(artifact => deferredByArtifact.ContainsKey(artifact.ArtifactId))
            .Select(artifact => artifact.ArtifactId)
            .ToArray();
        CliMachineArtifact[] plannedArtifacts = DraftArtifacts(command, draftBundle, deferredByArtifact);

        string[] missingReasons = hasDeferred
            ? ["secret-deferred", "host-validation-required"]
            : ["host-validation-required"];
        var planned = new CliCommandResult
        {
            Exit = CliExitCode.Success,
            Diagnostics = diagnostics,
            Artifacts = plannedArtifacts,
            Coverage = new(coveredKeys: usableIds, missingKeys: deferredArtifactIds),
            Readiness = new("incomplete", missingKeys: missingReasons, blockedKeys: []),
            DefinitionDigest = definition.Digest.Value,
            Preparation = hasDeferred ? "incomplete" : "ready"
        };
        if (command.DryRun) return planned;
        return await PublishAsync(command, invocation, ledger, planned, draftBundle.Artifacts, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
    }

    private static Dictionary<string, string[]> DeferredFields(DefinitionDraftBundleResult draftBundle) =>
        draftBundle.Completions
            .GroupBy(item => item.ArtifactId, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Select(item => string.IsNullOrEmpty(item.FieldPath) ? "/" : item.FieldPath)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)
                    .ToArray(),
                StringComparer.Ordinal);

    private static CliMachineArtifact[] DraftArtifacts(BundleRequest command, DefinitionDraftBundleResult draftBundle,
        Dictionary<string, string[]> deferredByArtifact) =>
        draftBundle.Artifacts.Select(artifact =>
        {
            bool deferred = deferredByArtifact.TryGetValue(artifact.ArtifactId, out string[]? deferredFields);
            return new CliMachineArtifact
            {
                Kind = "definition-artifact",
                MediaType = artifact.MediaType,
                Digest = artifact.Digest.Value,
                Sensitivity = "restricted",
                PathIntent = CliResults.PathIntent(command.Output),
                WriteStatus = command.DryRun ? "planned" : "not-attempted",
                Id = artifact.ArtifactId,
                Completeness = deferred ? "deferred" : "complete",
                DeferredFieldCount = deferred ? deferredFields!.Length : 0
            };
        }).ToArray();

    private static async Task<CliCommandResult> PublishAsync(BundleRequest command, CliExecution invocation,
        CliOutcomeLedger ledger, CliCommandResult planned, IReadOnlyList<DefinitionArtifact> artifacts,
        CancellationToken cancellationToken)
    {
        ledger.Plan(planned);
        cancellationToken.ThrowIfCancellationRequested();
        ledger.BeginPublication();
        CliPublicationResult publication = await invocation.Io.Output.WriteBundleAsync(artifacts, command.Output!,
            invocation.Io.MaximumBytes, ledger.Record, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        return ledger.Apply(publication, planned, blockedRejections: true);
    }
}
