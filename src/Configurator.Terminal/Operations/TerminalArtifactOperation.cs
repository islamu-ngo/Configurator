namespace Configurator.Terminal.Operations;

using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Presentation;

/// <summary>Tracks selected outputs and current readiness while the workspace fences native publication.</summary>
internal sealed class TerminalArtifactOperation : IPresentationOperation, IDisposable
{
    private readonly LocalEnvWorkspace? _local;
    private readonly Action<ProtectedArtifactBundleOutcome>? _outcomeObserver;
    private readonly TerminalBundleWorker _worker;
    private readonly HashSet<string> _selected = new(StringComparer.Ordinal);
    private readonly object _receiptGate = new();
    private readonly Queue<ProtectedArtifactPublicationReceipt> _history = new();
    private ProtectedArtifactPublicationReceipt? _currentPublication;
    private bool _publishing;
    private string _artifactId;
    private string[] _eligibleArtifactIds;
    private bool _disposed;
    private long _preparationGeneration;
    private DefinitionOutputExportContext? _publicationExportContext;
    private Guid _exportAttemptId;
    private long _exportGeneration;
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
    internal string? ProbeDirectory { get => _worker.ProbeDirectory; set => _worker.ProbeDirectory = value; }
#endif

    internal TerminalArtifactOperation(
        DefinitionFormModel form, IProtectedArtifactWriter writer, string baseDirectory,
        Func<CancellationToken, Task>? beforePublication = null,
        Action<ProtectedArtifactBundleOutcome>? outcomeObserver = null,
        Func<IReadOnlyList<DefinitionArtifact>, string, Action<ProtectedArtifactBundleOutcome>,
            CancellationToken, Task<TerminalArtifactResult>>? publishBundle = null,
        Func<CancellationToken, Task>? beforePreparation = null, LocalEnvWorkspace? local = null)
    {
        Form = form;
        if (local is not null && !ReferenceEquals(objA: local.Form, objB: form))
            throw new ArgumentException(message: "local-workspace-form-mismatch", paramName: nameof(local));
        _local = local;
        _outcomeObserver = outcomeObserver;
        _worker = new(writer, baseDirectory, beforePublication: beforePublication, beforePreparation: beforePreparation,
            publishBundle, RecordOutcome, () => Volatile.Read(ref _preparationGeneration));
        _eligibleArtifactIds = form.EligibleArtifacts.Select(artifact => artifact.Id).ToArray();
        _artifactId = form.ConfigurationContext?.PrimaryArtifactId ?? _eligibleArtifactIds.FirstOrDefault() ?? string.Empty;
        if (_artifactId.Length > 0) _selected.Add(_artifactId);
        Form.InputChanged += InputChanged;
    }

    internal DefinitionFormModel Form { get; }
    internal LocalEnvWorkspace? LocalWorkspace => _local;
    internal IReadOnlyList<ProtectedArtifactPublicationReceipt> PublicationHistory
    {
        get { lock (_receiptGate) return Array.AsReadOnly(_history.ToArray()); }
    }
    internal ProtectedArtifactPublicationReceipt? CurrentPublication { get { lock (_receiptGate) return _currentPublication; } }
    internal IReadOnlyList<ProtectedArtifactPublicationReceipt> Publications()
    {
        lock (_receiptGate)
            return _currentPublication is { } current ? [.. _history, current] : [.. _history];
    }
    internal ProtectedArtifactPublicationReceipt? LatestPublication
    {
        get { lock (_receiptGate) return _currentPublication ?? _history.LastOrDefault(); }
    }
    internal bool IsPublishing { get { lock (_receiptGate) return _publishing; } }
    internal event EventHandler? PublicationChanged;
    internal event EventHandler? Invalidated;
    internal TerminalPreparation? Preparation { get; private set; }
    internal bool IsPrepared
    {
        get { lock (_receiptGate) return !_disposed && !_publishing && Preparation?.InputRevision == Form.InputRevision; }
    }
    internal bool ProtectedOutputAvailable => _worker.ProtectedOutputAvailable;
    internal IReadOnlyList<ArtifactDefinition> EligibleArtifacts => Form.EligibleArtifacts;
    internal IReadOnlyList<string> SelectedArtifactIds => EligibleArtifacts
        .Where(item => _selected.Contains(item.Id)).Select(item => item.Id).ToArray();
    internal string ArtifactId
    {
        get => _artifactId;
        set
        {
            if (_artifactId == value) return;
            _ = EligibleArtifacts.Single(item => item.Id == value);
            _artifactId = value;
        }
    }

    internal bool CurrentArtifactSelected => _selected.Contains(_artifactId);

    internal void ToggleCurrentArtifact()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!EligibleArtifacts.Any(artifact => artifact.Id == _artifactId)) return;
        if (!_selected.Add(_artifactId)) _selected.Remove(_artifactId);
        Invalidate();
    }

    internal async Task<TerminalPreparationOutcome> PrepareAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsPublishing) return new() { Code = TerminalPreparationCode.Retired };
        Invalidate();
        if (cancellationToken.IsCancellationRequested) return new() { Code = TerminalPreparationCode.Cancelled };
        if (Form.HasInputErrors) return new() { Code = TerminalPreparationCode.Invalid };
        long generation = Volatile.Read(ref _preparationGeneration);
        if (_local is { } local)
        {
            long revision = Form.InputRevision;
            string[] ids = SelectedArtifactIds.ToArray();
            return await TerminalBundleWorker.PrepareLocalAsync(local, revision, ids, generation, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
        }
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("capture-start");
#endif
        var snapshot = Form.Snapshot();
        var definition = Form.Definition;
        string[] selected = SelectedArtifactIds.ToArray();
        DefinitionOutputExportContext exportContext = Form.CaptureOutputExportContext(snapshot.InputRevision,
            EligibleArtifacts.Select(artifact => artifact.Id));
        return await _worker.PrepareAsync(definition, snapshot, selected, exportContext, generation, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
    }

    internal TerminalPreparationCode AdoptPreparation(TerminalPreparationOutcome outcome)
    {
        lock (_receiptGate)
        {
            if (outcome.Code != TerminalPreparationCode.Ready) return outcome.Code;
            if (outcome.CancellationToken.IsCancellationRequested) return TerminalPreparationCode.Cancelled;
            if (_disposed || _publishing || outcome.Generation != _preparationGeneration
                || outcome.InputRevision != Form.InputRevision) return TerminalPreparationCode.Retired;
            _preparationGeneration++;
            Preparation = new(outcome.InputRevision, outcome.ArtifactCount, outcome.ExportContext, outcome.LocalReceipt);
            return TerminalPreparationCode.Ready;
        }
    }

    public async Task<PresentationOutcome> ExecuteAsync(CancellationToken cancellationToken)
    {
        string[] selected = _local is null ? SelectedArtifactIds.ToArray() :
            Preparation?.LocalReceipt?.ArtifactIds.ToArray() ?? [];
        Guid attemptId = Guid.CreateVersion7();
        lock (_receiptGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_publishing) throw new InvalidOperationException("publication-still-running");
            _publishing = true;
            _publicationExportContext = Preparation?.ExportContext;
            _exportGeneration = _preparationGeneration;
            _exportAttemptId = attemptId;
            _currentPublication = new(attemptId, selected.Select(id => new ProtectedArtifactBundleOutcome(id, null)), isSettled: false);
        }
        try
        {
            TerminalPreparation? prepared = Preparation;
            Preparation = null;
            TerminalArtifactResult result = await _worker.PublishAsync(Form, _local, prepared, selected, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
            ProtectedArtifactPublicationReceipt receipt = SettlePublication(attemptId, TerminalPublicationSettlement.Returned(result));
            return new(receipt, ReadOnlyMemory<byte>.Empty);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            SettlePublication(attemptId, TerminalPublicationSettlement.Cancelled);
            throw;
        }
        catch
        {
            // Containment reason: Settle the publication attempt as failed before propagating an unexpected writer or observer fault.
            SettlePublication(attemptId, TerminalPublicationSettlement.Failed);
            throw;
        }
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        finally
        {
            Configurator.Engineering.MeasureNativePreparation.Mark("physical-settled");
        }
#endif
    }

    /// <summary>Adopts settled physical facts on the Terminal owner without certifying retired answers.</summary>
    internal void AcknowledgePublication(ProtectedArtifactPublicationReceipt receipt)
    {
        DefinitionOutputExportContext? context;
        lock (_receiptGate)
        {
            if (!receipt.IsSettled || receipt.AttemptId != _exportAttemptId || _disposed
                || _exportGeneration != _preparationGeneration) return;
            context = _publicationExportContext;
            _publicationExportContext = null;
        }
        if (context is null) return;
        string[] verified = receipt.Outcomes.Where(outcome => outcome.Result is { VerificationSucceeded: true })
            .Select(outcome => outcome.ArtifactId).ToArray();
        if (verified.Length > 0)
            Form.RecordOutputExport(context, verified, DefinitionOutputDeliveryKind.NativeSaveVerified);
    }

    private void RecordOutcome(ProtectedArtifactBundleOutcome outcome)
    {
        lock (_receiptGate)
        {
            if (!_disposed && _currentPublication is { } current)
                _currentPublication = new(current.AttemptId, current.Outcomes.Select(item =>
                    item.ArtifactId == outcome.ArtifactId ? outcome : item), isSettled: false, isUnknown: current.IsUnknown);
        }
        PublicationChanged?.Invoke(this, EventArgs.Empty);
        _outcomeObserver?.Invoke(outcome);
    }

    private ProtectedArtifactPublicationReceipt SettlePublication(Guid attemptId, TerminalPublicationSettlement settlement)
    {
        ProtectedArtifactPublicationReceipt receipt;
        lock (_receiptGate)
        {
            receipt = settlement.CreateReceipt(attemptId, _currentPublication);
            _publishing = false;
            _currentPublication = null;
            if (_disposed) return receipt;
            _history.Enqueue(receipt);
            if (_history.Count > 16) _history.Dequeue();
        }
        try { PublicationChanged?.Invoke(this, EventArgs.Empty); }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: Flag the settled receipt as ObserverFailed without retracting any already recorded artifact outcome.
            receipt = new(attemptId, receipt.Outcomes, isSettled: true, ProtectedArtifactBundleCompletionCode.ObserverFailed,
                receipt.CleanupFailed, isUnknown: receipt.IsUnknown, failed: receipt.Failed);
            lock (_receiptGate)
            {
                ProtectedArtifactPublicationReceipt[] retained = _history.Select(item => item.AttemptId == attemptId ? receipt : item).ToArray();
                _history.Clear();
                foreach (ProtectedArtifactPublicationReceipt item in retained) _history.Enqueue(item);
            }
        }
        return receipt;
    }

    internal void MarkPublicationUnknown()
    {
        lock (_receiptGate)
            if (_currentPublication is { } current)
                _currentPublication = new(current.AttemptId, current.Outcomes, isSettled: false, isUnknown: true);
    }

    private void InputChanged(object? sender, EventArgs args)
    {
        string[] eligible = EligibleArtifacts.Select(artifact => artifact.Id).ToArray();
        if (!_eligibleArtifactIds.SequenceEqual(eligible))
        {
            _eligibleArtifactIds = eligible;
            _selected.IntersectWith(eligible);
            if (!eligible.Contains(_artifactId, StringComparer.Ordinal))
                _artifactId = Form.ConfigurationContext?.PrimaryArtifactId ?? eligible.FirstOrDefault() ?? string.Empty;
            if (_selected.Count == 0 && _artifactId.Length > 0) _selected.Add(_artifactId);
        }
        Invalidate();
    }

    internal void Invalidate()
    {
        lock (_receiptGate)
        {
            _preparationGeneration++;
            Preparation = null;
        }
        Invalidated?.Invoke(this, EventArgs.Empty);
    }

    internal void ClearPrivateState()
    {
        if (!Form.ClearPrivateState()) Invalidate();
    }

    public void Dispose()
    {
        lock (_receiptGate)
        {
            if (_disposed) return;
            _disposed = true;
            _history.Clear();
            _currentPublication = null;
            PublicationChanged = null;
        }
        Form.InputChanged -= InputChanged;
        try
        {
            if (_local is { } local) local.Dispose();
            else ClearPrivateState();
        }
        finally { Invalidated = null; }
    }
}
