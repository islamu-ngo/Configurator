namespace Configurator.Core.Definitions;

/// <summary>Owns private evidence; only the detached report participates in ordinary serialization.</summary>
public sealed class DefinitionImportAssessment<TFacts> : IDisposable where TFacts : DefinitionImportFacts
{
    private PreparationDefinition? _definition;
    private DefinitionImportEvidence? _evidence;
    private readonly string? _refusal;
    private readonly long? _inputRevision;
    private bool _disposed;

    internal DefinitionImportAssessment(TFacts report, PreparationDefinition? definition = null,
        DefinitionImportEvidence? evidence = null, string? refusal = null, long? inputRevision = null)
    {
        Report = report;
        _definition = definition;
        _evidence = evidence;
        _refusal = refusal;
        _inputRevision = inputRevision;
#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
        Configurator.Engineering.ImportComparisonOwnershipProbe.ObserveProposal(
            owner: this, evidence: evidence, answers: evidence?.Answers, assignments: evidence?.Assignments);
#endif
    }
    public TFacts Report { get; }
    public DefinitionImportResult AssessAutofill(AnswerSnapshot current,
        IReadOnlySet<DefinitionFieldId>? replaceableDefaults = null, CancellationToken cancellationToken = default)
    {
        var (definition, evidence) = CaptureAutofill(current, cancellationToken);
        return AutofillRefusal(current, definition, evidence) is { } refusal
            ? new(Succeeded: false, null, refusal)
            : DefinitionImport.Merge(definition!, evidence!, current, replaceableDefaults, cancellationToken);
    }

    /// <summary>Cooperatively assesses a candidate without mutating the workspace. In-flight work retains its immutable evidence across disposal.</summary>
    public ValueTask<DefinitionImportResult> AssessAutofillAsync(AnswerSnapshot current,
        IReadOnlySet<DefinitionFieldId>? replaceableDefaults, Func<CancellationToken, ValueTask> cooperativeYield,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cooperativeYield);
        return AssessAutofillCoreAsync(current, replaceableDefaults, cooperativeYield, cancellationToken);
    }

    private async ValueTask<DefinitionImportResult> AssessAutofillCoreAsync(AnswerSnapshot current,
        IReadOnlySet<DefinitionFieldId>? replaceableDefaults, Func<CancellationToken, ValueTask> cooperativeYield,
        CancellationToken cancellationToken)
    {
        var (definition, evidence) = CaptureAutofill(current, cancellationToken);
        await cooperativeYield(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        cancellationToken.ThrowIfCancellationRequested();
        if (AutofillRefusal(current, definition, evidence) is { } refusal)
            return new(Succeeded: false, null, refusal);
        return await DefinitionImport.MergeAsync(definition!, evidence!, current, replaceableDefaults, null,
            cooperativeYield, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
    }

    private (PreparationDefinition? Definition, DefinitionImportEvidence? Evidence) CaptureAutofill(
        AnswerSnapshot current, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(current);
        cancellationToken.ThrowIfCancellationRequested();
        DefinitionImportEvidence? evidence = _evidence;
        return (_definition, evidence);
    }

    private string? AutofillRefusal(AnswerSnapshot current, PreparationDefinition? definition, DefinitionImportEvidence? evidence)
    {
        if (evidence is null || definition is null || _refusal is not null)
            return _refusal ?? Report.Code;
        return _inputRevision is { } revision && current.InputRevision != revision ? "context-stale" : null;
    }

    public void Dispose()
    {
        _disposed = true;
#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
        Configurator.Engineering.ImportComparisonOwnershipProbe.DisposeProposal(this);
#endif
        _evidence = null;
        _definition = null;
    }
    public override string ToString() => $"{nameof(DefinitionImportAssessment<TFacts>)}:{Report.Code}";
}
