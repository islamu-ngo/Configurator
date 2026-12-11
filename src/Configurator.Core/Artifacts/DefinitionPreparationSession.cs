namespace Configurator.Core.Artifacts;

using Configurator.Core.Composition;
using Configurator.Core.Definitions;

internal enum ArtifactPreparationMode
{
    SelectedComplete,
    SelectedDraft,
    ActiveComplete,
    ActiveDraft
}

/// <summary>Result of a single-pass cooperative or synchronous artifact bundle preparation.</summary>
public sealed class DefinitionPreparationResult : IDisposable
{
    internal DefinitionPreparationResult(
        DefinitionValidationResult? validation,
        IEnumerable<DefinitionArtifact> artifacts,
        IEnumerable<DefinitionDiagnostic> diagnostics,
        IEnumerable<DefinitionDraftCompletion> completions,
        bool isDraftMode)
    {
        Validation = validation;
        Artifacts = Array.AsReadOnly(artifacts.ToArray());
        Diagnostics = Array.AsReadOnly(diagnostics.ToArray());
        Completions = Array.AsReadOnly(completions.ToArray());
        IsDraftMode = isDraftMode;
    }

    public DefinitionValidationResult? Validation { get; }
    public IReadOnlyList<DefinitionArtifact> Artifacts { get; }
    public IReadOnlyList<DefinitionDiagnostic> Diagnostics { get; }
    public IReadOnlyList<DefinitionDraftCompletion> Completions { get; }
    public bool IsDraftMode { get; }
    public bool IsDraft => Completions.Count != 0;
    public bool Succeeded => (!IsDraftMode || Artifacts.Count > 0)
        && Diagnostics.All(item => item.Severity != DefinitionDiagnosticSeverity.Error);

    public void Dispose()
    {
        foreach (DefinitionArtifact artifact in Artifacts) artifact.Dispose();
        GC.SuppressFinalize(this);
    }

    public override string ToString() =>
        $"{nameof(DefinitionPreparationResult)}:Succeeded={Succeeded}:Draft={IsDraftMode}:Count={Artifacts.Count}:Deferred={Completions.Count}";
}

/// <summary>Owns single-pass cooperative validation and artifact projection with bounded yielding and private-buffer zeroing.</summary>
public static class DefinitionPreparationSession
{
    private const int DefaultYieldQuantum = 256;

    /// <summary>Prepares the explicitly selected artifacts in one validation pass.</summary>
    public static ValueTask<DefinitionPreparationResult> PrepareAsync(
        PreparationDefinition definition,
        IEnumerable<string> artifactIds,
        AnswerSnapshot answers,
        bool draft = false,
        Func<CancellationToken, ValueTask>? cooperativeYield = null,
        CancellationToken cancellationToken = default) =>
        PrepareCoreAsync(definition, artifactIds, answers,
            draft ? ArtifactPreparationMode.SelectedDraft : ArtifactPreparationMode.SelectedComplete,
            cooperativeYield, cancellationToken);

    /// <summary>Prepares all active, eligible complete artifacts in one validation pass.</summary>
    public static ValueTask<DefinitionPreparationResult> PrepareActiveAsync(
        PreparationDefinition definition,
        AnswerSnapshot answers,
        Func<CancellationToken, ValueTask>? cooperativeYield = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return PrepareCoreAsync(definition, definition.Artifacts.Select(item => item.Id), answers,
            ArtifactPreparationMode.ActiveComplete, cooperativeYield, cancellationToken);
    }

    /// <summary>Prepares all active, eligible draft artifacts (explicitly deferring missing secrets) in one validation pass.</summary>
    public static ValueTask<DefinitionPreparationResult> PrepareActiveDraftAsync(
        PreparationDefinition definition,
        AnswerSnapshot answers,
        Func<CancellationToken, ValueTask>? cooperativeYield = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return PrepareCoreAsync(definition, definition.Artifacts.Select(item => item.Id), answers,
            ArtifactPreparationMode.ActiveDraft, cooperativeYield, cancellationToken);
    }

    private static async ValueTask<DefinitionPreparationResult> PrepareCoreAsync(
        PreparationDefinition definition,
        IEnumerable<string> artifactIds,
        AnswerSnapshot answers,
        ArtifactPreparationMode mode,
        Func<CancellationToken, ValueTask>? cooperativeYield,
        CancellationToken cancellationToken)
    {
        var (validation, artifacts, diagnostics, completions) =
            await PreparePartsAsync(definition, artifactIds, answers, mode, cooperativeYield, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
        return new(validation, artifacts, diagnostics, completions, IsDraft(mode));
    }

    internal sealed record PreparationParts(DefinitionValidationResult? Validation,
        IReadOnlyList<DefinitionArtifact> Artifacts,
        IReadOnlyList<DefinitionDiagnostic> Diagnostics,
        IReadOnlyList<DefinitionDraftCompletion> Completions);

    internal static PreparationParts PrepareParts(
        PreparationDefinition definition, IEnumerable<string> artifactIds, AnswerSnapshot answers,
        ArtifactPreparationMode mode, CancellationToken cancellationToken)
    {
        var (selected, refusal) = Select(definition, artifactIds, answers, cancellationToken);
        if (refusal is not null) return Refused(refusal);
        cancellationToken.ThrowIfCancellationRequested();
        var composition = new DefinitionArtifactComposer.ValidatedComposition(definition, answers, IsDraft(mode), cancellationToken);
        using var batch = new PreparationBatch(composition, selected, mode);
        if (!composition.Validation.IsReady) return batch.Failed(composition.ValidationDiagnostics);
        foreach (ArtifactDefinition artifact in definition.Artifacts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!batch.Includes(artifact)) continue;
            List<DefinitionDraftCompletion> locations = [];
            if (batch.Accept(composition.Compose(artifact.Id, locations), locations) is { } failure)
                return failure;
        }
        cancellationToken.ThrowIfCancellationRequested();
        return batch.Finish();
    }

    private static async ValueTask<PreparationParts> PreparePartsAsync(
        PreparationDefinition definition,
        IEnumerable<string> artifactIds,
        AnswerSnapshot answers,
        ArtifactPreparationMode mode,
        Func<CancellationToken, ValueTask>? cooperativeYield,
        CancellationToken cancellationToken)
    {
        var (selected, refusal) = Select(definition, artifactIds, answers, cancellationToken);
        if (refusal is not null) return Refused(refusal);
        CooperativeYieldGate? yieldGate = cooperativeYield is null
            ? null
            : new CooperativeYieldGate(cooperativeYield, DefaultYieldQuantum, cancellationToken);

        DefinitionArtifactComposer.ValidatedComposition composition =
            await DefinitionArtifactComposer.ValidatedComposition.CreateAsync(
                definition, answers, IsDraft(mode), yieldGate, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        using var batch = new PreparationBatch(composition, selected, mode);
        if (!composition.Validation.IsReady) return batch.Failed(composition.ValidationDiagnostics);
        int artifactIndex = 0;
        foreach (ArtifactDefinition artifact in definition.Artifacts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!batch.Includes(artifact)) continue;
            if (artifactIndex++ > 0 && yieldGate is not null)
                await yieldGate.YieldStageAsync().ConfigureAwait(continueOnCapturedContext: false);

            List<DefinitionDraftCompletion> locations = [];
            DefinitionArtifactResult result = await composition.ComposeAsync(artifact.Id, locations).ConfigureAwait(continueOnCapturedContext: false);
            if (batch.Accept(result, locations) is { } failure) return failure;
        }
        cancellationToken.ThrowIfCancellationRequested();
        return batch.Finish();
    }

    private static (HashSet<string> Selected, string? Refusal) Select(
        PreparationDefinition definition, IEnumerable<string> artifactIds, AnswerSnapshot answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(artifactIds);
        ArgumentNullException.ThrowIfNull(answers);
        cancellationToken.ThrowIfCancellationRequested();
        var selected = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in artifactIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (id is null || !selected.Add(id)) return (selected, DefinitionDiagnosticCodes.ArtifactDuplicate);
            if (selected.Count > definition.Artifacts.Count) return (selected, DefinitionDiagnosticCodes.ArtifactLimit);
        }
        if (selected.Count == 0) return (selected, DefinitionDiagnosticCodes.ArtifactEmpty);
        if (selected.Any(id => definition.Artifacts.All(item => item.Id != id)))
            return (selected, DefinitionDiagnosticCodes.ArtifactUnknown);
        return (selected, null);
    }

    private static PreparationParts Refused(string code) => new(null, [], [new(Code: code, FieldId: "")], []);

    private static bool IsDraft(ArtifactPreparationMode mode) =>
        mode is ArtifactPreparationMode.SelectedDraft or ArtifactPreparationMode.ActiveDraft;

    private sealed class PreparationBatch(DefinitionArtifactComposer.ValidatedComposition composition,
        HashSet<string> selected, ArtifactPreparationMode mode) : IDisposable
    {
        private readonly List<DefinitionArtifact> _composed = new(selected.Count);
        private readonly List<DefinitionDraftCompletion> _completions = [];
        private readonly List<DefinitionDiagnostic> _diagnostics = new(composition.ValidationDiagnostics);
        private long _totalBytes;
        private bool _transferred;

        internal bool Includes(ArtifactDefinition artifact) =>
            selected.Contains(artifact.Id) &&
            (mode is not (ArtifactPreparationMode.ActiveComplete or ArtifactPreparationMode.ActiveDraft) ||
                composition.IsEligible(artifact.Id));

        internal PreparationParts Failed(IReadOnlyList<DefinitionDiagnostic> diagnostics) =>
            new(composition.Validation, [], diagnostics, []);

        internal PreparationParts? Accept(DefinitionArtifactResult result, List<DefinitionDraftCompletion> locations)
        {
            if (!result.Succeeded)
            {
                if (IsDraft(mode) && result.Diagnostics.All(item => item.Code is "draft-dependency-unresolved" or "artifact-omitted"))
                {
                    _diagnostics.AddRange(result.Diagnostics);
                    return null;
                }
                if (mode == ArtifactPreparationMode.ActiveComplete &&
                    result.Diagnostics.Count == 1 && result.Diagnostics[0].Code == "artifact-omitted")
                    return null;
                return Failed(result.Diagnostics);
            }

            DefinitionArtifact output = result.Artifact!;
            _composed.Add(output);
            _totalBytes += output.ByteLength;
            if (_totalBytes > CompositionLimits.DefaultAggregateSourceBytes)
                return Failed([new(Code: DefinitionDiagnosticCodes.BundleLimit, FieldId: "")]);
            if (IsDraft(mode)) _completions.AddRange(locations);
            return null;
        }

        internal PreparationParts Finish()
        {
            if (!IsDraft(mode) && _composed.Count == 0)
                return Failed([new(Code: DefinitionDiagnosticCodes.ArtifactEmpty, FieldId: "")]);
            var result = new PreparationParts(composition.Validation, _composed, _diagnostics, _completions);
            _transferred = true;
            return result;
        }

        public void Dispose()
        {
            if (_transferred) return;
            foreach (DefinitionArtifact artifact in _composed) artifact.Dispose();
        }
    }
}
