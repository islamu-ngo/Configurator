namespace Configurator.Terminal;

using Configurator.Artifacts;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Presentation;


/// <summary>Tracks selected outputs and current readiness while the workspace fences native publication.</summary>
internal sealed class TerminalArtifactOperation : IPresentationOperation, IDisposable
{
    private readonly IProtectedArtifactWriter _writer;
    private readonly LocalEnvWorkspace? _local;
    private readonly string _baseDirectory;
    private readonly Func<CancellationToken, Task>? _beforePublication;
    private readonly Func<CancellationToken, Task>? _beforePreparation;
    private readonly Action<ProtectedArtifactBundleOutcome>? _outcomeObserver;
    private readonly Func<IReadOnlyList<DefinitionArtifact>, string, Action<ProtectedArtifactBundleOutcome>,
        CancellationToken, Task<TerminalArtifactResult>> _publishBundle;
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
    internal string? ProbeDirectory { get; set; }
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
        _writer = writer;
        _baseDirectory = baseDirectory;
        _beforePublication = beforePublication;
        _beforePreparation = beforePreparation;
        _outcomeObserver = outcomeObserver;
        _publishBundle = publishBundle ?? (async (artifacts, directory, observe, token) =>
        {
            ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(
                writer, artifacts, directory, observe, token).ConfigureAwait(continueOnCapturedContext: false);
            return new(result.Outcomes, result.CompletionCode, result.CleanupFailed);
        });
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
    internal bool ProtectedOutputAvailable => _writer.IsAvailable;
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
        if (IsPublishing) return new(TerminalPreparationCode.Retired);
        Invalidate();
        if (cancellationToken.IsCancellationRequested) return new(TerminalPreparationCode.Cancelled);
        if (Form.HasInputErrors) return new(TerminalPreparationCode.Invalid);
        long generation = Volatile.Read(ref _preparationGeneration);
        if (_local is { } local)
        {
            long revision = Form.InputRevision;
            string[] ids = SelectedArtifactIds.ToArray();
            try
            {
                var receipt = await Task.Run(async () =>
                    await local.PrepareAsync(ids, draft: false, cancellationToken: cancellationToken),
                    cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
                return receipt is { Succeeded: true, IsDraft: false }
                    ? new(TerminalPreparationCode.Ready, InputRevision: revision, Generation: generation, receipt.ArtifactIds.Count,
                        CancellationToken: cancellationToken, LocalReceipt: receipt)
                    : new(cancellationToken.IsCancellationRequested ? TerminalPreparationCode.Cancelled :
                        receipt is null ? TerminalPreparationCode.Retired : TerminalPreparationCode.Invalid);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new(TerminalPreparationCode.Cancelled);
            }
        }
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("capture-start");
#endif
        var snapshot = Form.Snapshot();
        var definition = Form.Definition;
        string[] selected = SelectedArtifactIds.ToArray();
        DefinitionOutputExportContext exportContext = Form.CaptureOutputExportContext(snapshot.InputRevision,
            EligibleArtifacts.Select(artifact => artifact.Id));
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("capture-end");
        Configurator.Engineering.MeasureNativePreparation.Mark("dispatch");
#endif
        try
        {
            int count = await Task.Run(async () =>
            {
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
                Configurator.Engineering.MeasureNativePreparation.Mark("worker-start");
#endif
                if (_beforePreparation is not null) await _beforePreparation(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
                using DefinitionBundleResult bundle = DefinitionBundleComposer.Compose(
                    definition, selected, snapshot, cancellationToken);
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
                Configurator.Engineering.MeasureNativePreparation.Mark("composition-end");
#endif
                return bundle.Succeeded ? bundle.Artifacts.Count : 0;
            }, cancellationToken).ConfigureAwait(false);
            return new(count > 0 ? TerminalPreparationCode.Ready : TerminalPreparationCode.Invalid,
                InputRevision: snapshot.InputRevision, Generation: generation, count, exportContext, CancellationToken: cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(TerminalPreparationCode.Cancelled);
        }
        catch (Exception)
        {
            // Containment reason: Settle preparation with a value-free failure outcome without treating caller cancellation as a fault.
            return new(TerminalPreparationCode.Failed);
        }
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        finally
        {
            Configurator.Engineering.MeasureNativePreparation.Mark("physical-settled");
        }
#endif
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
            TerminalArtifactResult result = await PublishAsync(selected, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            ProtectedArtifactPublicationReceipt receipt = SettlePublication(attemptId, PublicationSettlement.Returned(result));
            return new(new TerminalArtifactResult(receipt.Outcomes, receipt.CompletionCode ?? result.CompletionCode,
                receipt.CleanupFailed), ReadOnlyMemory<byte>.Empty);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            SettlePublication(attemptId, PublicationSettlement.Cancelled);
            throw;
        }
        catch
        {
            // Containment reason: Settle the publication attempt as failed before propagating an unexpected writer or observer fault.
            SettlePublication(attemptId, PublicationSettlement.Failed);
            throw;
        }
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        finally
        {
            Configurator.Engineering.MeasureNativePreparation.Mark("physical-settled");
        }
#endif
    }

    private Task<TerminalArtifactResult> PublishAsync(string[] selected, CancellationToken cancellationToken)
    {
        TerminalPreparation? prepared = Preparation;
        Preparation = null;
        cancellationToken.ThrowIfCancellationRequested();
        if (prepared?.InputRevision != Form.InputRevision || selected.Length == 0)
            return Task.FromResult(Outcome(selected, ProtectedArtifactStatus.InvalidRequest));
        if (!_writer.IsAvailable)
            return Task.FromResult(Outcome(selected, ProtectedArtifactStatus.UnsupportedPlatform));
        if (_local is { } local)
            return prepared.LocalReceipt is { } receipt
                ? PublishLocalAsync(local, receipt, selected, cancellationToken)
                : Task.FromResult(Outcome(selected, ProtectedArtifactStatus.InvalidRequest));

#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("capture-start");
#endif
        var snapshot = Form.Snapshot();
        if (snapshot.InputRevision != prepared.InputRevision)
            return Task.FromResult(Outcome(selected, ProtectedArtifactStatus.InvalidRequest));
        PreparationDefinition definition = Form.Definition;
        long generation = Volatile.Read(ref _preparationGeneration);
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("capture-end");
        Configurator.Engineering.MeasureNativePreparation.Mark("dispatch");
#endif
        return Task.Run(async () =>
        {
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            Configurator.Engineering.MeasureNativePreparation.Mark("worker-start");
#endif
            using DefinitionBundleResult bundle = DefinitionBundleComposer.Compose(definition, selected, snapshot, cancellationToken);
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            Configurator.Engineering.MeasureNativePreparation.Mark("composition-end");
#endif
            if (!bundle.Succeeded || generation != Volatile.Read(ref _preparationGeneration))
                return Outcome(selected, ProtectedArtifactStatus.InvalidRequest);
            if (_beforePublication is not null) await _beforePublication(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            cancellationToken.ThrowIfCancellationRequested();
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            Configurator.Engineering.MeasureNativePreparation.Mark("consumer-start");
#endif
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            TerminalArtifactResult result = await _publishBundle(bundle.Artifacts, ProbeDirectory ?? _baseDirectory,
                RecordOutcome, cancellationToken).ConfigureAwait(false);
            Configurator.Engineering.MeasureNativePreparation.Mark("consumer-end");
            return result;
#else
            return await _publishBundle(bundle.Artifacts, _baseDirectory, RecordOutcome, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
#endif
        }, cancellationToken);
    }

    private Task<TerminalArtifactResult> PublishLocalAsync(LocalEnvWorkspace local, LocalPreparationReceipt receipt,
        string[] selected, CancellationToken cancellationToken) => Task.Run(async () =>
    {
        TerminalArtifactResult? result = null;
        await local.ExportAsync(receipt, async (artifacts, token) =>
        {
            if (_beforePublication is not null) await _beforePublication(token).ConfigureAwait(continueOnCapturedContext: false);
            token.ThrowIfCancellationRequested();
            result = await _publishBundle(artifacts, _baseDirectory, RecordOutcome, token).ConfigureAwait(continueOnCapturedContext: false);
        }, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        return result ?? Outcome(selected, ProtectedArtifactStatus.InvalidRequest);
    }, cancellationToken);

    private static TerminalArtifactResult Outcome(IEnumerable<string> selected, ProtectedArtifactStatus status) =>
        new(selected.Select(id => new ProtectedArtifactBundleOutcome(id, ProtectedArtifactCommitResult.NotInstalled(status))));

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

    private ProtectedArtifactPublicationReceipt SettlePublication(Guid attemptId, PublicationSettlement settlement)
    {
        ProtectedArtifactPublicationReceipt receipt;
        lock (_receiptGate)
        {
            receipt = new(attemptId, settlement.Result?.Outcomes ?? _currentPublication?.Outcomes ?? [],
                isSettled: true, settlement.CompletionCode, cleanupFailed: settlement.Result?.CleanupFailed == true,
                isUnknown: settlement.IsFailed, failed: settlement.IsFailed);
            _publishing = false;
            _currentPublication = null;
            if (_disposed) return receipt;
            _history.Enqueue(receipt);
            if (_history.Count > 16) _history.Dequeue();
        }
        try { PublicationChanged?.Invoke(this, EventArgs.Empty); }
        catch (Exception)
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

    private readonly struct PublicationSettlement
    {
        private PublicationSettlement(TerminalArtifactResult? result, ProtectedArtifactBundleCompletionCode? completionCode)
        {
            Result = result;
            CompletionCode = completionCode;
        }

        internal TerminalArtifactResult? Result { get; }
        internal ProtectedArtifactBundleCompletionCode? CompletionCode { get; }
        internal bool IsFailed => CompletionCode is null;

        internal static PublicationSettlement Returned(TerminalArtifactResult result) => new(result, result.CompletionCode);
        internal static PublicationSettlement Cancelled => new(result: null, ProtectedArtifactBundleCompletionCode.Cancelled);
        internal static PublicationSettlement Failed => default;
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
