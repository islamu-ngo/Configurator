namespace Configurator.Presentation;

using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

public sealed partial class PresentationWorkspace : ObservableRecipient, IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<OperationGeneration, OperationLifetime> _pending = [];
    private readonly IPresentationOperation _operation;
    private readonly PresentationSession _session;
    private readonly IMessenger _sessionMessenger;
    private PresentationOutcome? _ownedOutcome;
    private OperationLifetime? _ownedOperation;
    private OperationGeneration _generation;
    private bool _disposed;
    private bool _isTerminated;
    private bool _isBusy;
    private ReadOnlyMemory<byte> _output;
    private object? _result;

    internal PresentationWorkspace(PresentationSession session, IMessenger messenger,
        WorkspaceId workspaceId, IPresentationOperation operation) : base(messenger)
    {
        _session = session;
        _sessionMessenger = messenger;
        WorkspaceId = workspaceId;
        _operation = operation;
    }

    public event EventHandler<CompletionDiscardedEventArgs>? CompletionDiscarded;
    public event EventHandler<OperationInvalidatedEventArgs>? Invalidated;
    public WorkspaceId WorkspaceId { get; }
    public OperationGeneration Generation { get { lock (_gate) return _generation; } }
    public bool IsBusy { get { lock (_gate) return _isBusy; } }
    public bool IsTerminated { get { lock (_gate) return _isTerminated; } }
    public ReadOnlyMemory<byte> Output { get { lock (_gate) return _output; } }
    public object? Result { get { lock (_gate) return _result; } }

    // The executing caller retires the lifetime only after its worker and cancellation callbacks settle.
    private OperationLifetime? ActiveOperation => _isBusy ? _pending[_generation] : null;

    public void Activate()
    {
        lock (_gate)
        {
            if (_disposed || _isTerminated || IsActive) return;
            IsActive = true;
        }
        NotifyState(WorkspaceNotifications.IsActive);
    }

    public void Deactivate() => Invalidate(OperationInvalidationReason.Deactivated);

    [RelayCommand(CanExecute = nameof(CanExecuteOperation))]
    public async Task ExecuteAsync(Guid operationId)
    {
        if (operationId == Guid.Empty || !_session.TryAllocate(out OperationGeneration next)) return;
        OperationLifetime? previous;
        OperationLifetime current;
        WorkspaceNotifications notifications;
        lock (_gate)
        {
            if (_disposed || _isTerminated) return;
            WorkspaceState before = CaptureState();
            previous = ActiveOperation;
            current = new OperationLifetime(operationId, next);
            _pending.Add(next, current);
            _generation = next;
            _isBusy = true;
            notifications = CaptureState().ChangesSince(before);
        }
        await ExecuteOperationAsync(current: current, previous: previous, notifications)
            .ConfigureAwait(continueOnCapturedContext: true);
    }

    private async Task ExecuteOperationAsync(OperationLifetime current, OperationLifetime? previous, WorkspaceNotifications notifications)
    {
        Task<PresentationOutcome>? pending = null;
        bool observeLate = false;
        Exception? failure = null;
        try
        {
            if (previous is not null)
            {
                try { RaiseInvalidated(previous.Generation, OperationInvalidationReason.Replaced); }
                finally { OperationLifetime.Observe(previous.RequestCancellationAsync()); }
            }
            OnPropertyChanged(nameof(Generation));
            NotifyState(notifications);
            current.Token.ThrowIfCancellationRequested();
            pending = _operation.ExecuteAsync(current.Token);
            PresentationOutcome outcome = await pending.WaitAsync(current.Token).ConfigureAwait(continueOnCapturedContext: true);
            Commit(current, outcome);
        }
        catch (OperationCanceledException) when (current.Token.IsCancellationRequested)
        {
            observeLate = pending is not null;
            failure = InvalidateFailedOperation(current, OperationInvalidationReason.Cancelled);
        }
        catch (Exception operationFailure) when (Configurator.Core.ExceptionPolicy.IsRecoverable(operationFailure))
        {
            // Containment reason: Invalidate the faulted operation before rethrowing, rather than leaving its result or busy state current.
            failure = InvalidateFailedOperation(current, OperationInvalidationReason.Faulted, operationFailure);
        }
        finally
        {
            if (observeLate) OperationLifetime.Observe(ObserveDiscardedAsync(pending!, current));
            else
            {
                try { await RetireAsync(current).ConfigureAwait(continueOnCapturedContext: true); }
                catch (Exception retirementFailure) when (Configurator.Core.ExceptionPolicy.IsRecoverable(retirementFailure))
                {
                    // Containment reason: Include retirement failure in the reported outcome without hiding an earlier operation or observer failure.
                    failure = failure is null ? retirementFailure : new AggregateException(failure, retirementFailure);
                }
            }
        }
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }

    private Exception? InvalidateFailedOperation(OperationLifetime current, OperationInvalidationReason reason, Exception? failure = null)
    {
        try { Invalidate(reason, current); }
        catch (Exception notificationFailure) when (Configurator.Core.ExceptionPolicy.IsRecoverable(notificationFailure))
        {
            // Containment reason: Preserve observer and operation failures while the caller retires the lifetime.
            return failure is null ? notificationFailure : new AggregateException(failure, notificationFailure);
        }
        return failure;
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    public void Cancel() => Invalidate(OperationInvalidationReason.Cancelled);

    /// <summary>Requests cancellation without publishing model changes or running callbacks on the caller.</summary>
    public Task RequestCancellationAsync()
    {
        OperationLifetime? operation;
        lock (_gate) operation = ActiveOperation;
        return operation?.RequestCancellationAsync() ?? Task.CompletedTask;
    }

    /// <summary>Waits for currently owned workers and cancellation callbacks, including discarded operations.</summary>
    public Task WaitForPendingOperationsAsync()
    {
        lock (_gate) return Task.WhenAll(_pending.Values.Select(operation => operation.Completion));
    }

    internal void TerminateFromSession() =>
        Invalidate(OperationInvalidationReason.SessionTerminated);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        try { Invalidate(OperationInvalidationReason.Disposed); }
        finally { _session.Release(this); }
    }

    public override string ToString() => nameof(PresentationWorkspace);

    private bool CanExecuteOperation(Guid operationId)
    {
        lock (_gate) return operationId != Guid.Empty && !_disposed && !_isTerminated && !_isBusy;
    }

    private bool CanCancel()
    {
        lock (_gate) return !_disposed && !_isTerminated && _isBusy;
    }

    private void Commit(OperationLifetime operation, PresentationOutcome outcome)
    {
        bool accepted;
        PresentationOutcome? previous = null;
        WorkspaceNotifications notifications;
        lock (_gate)
        {
            WorkspaceState before = CaptureState();
            accepted = !_disposed && !_isTerminated && Matches(operation) && !operation.Token.IsCancellationRequested;
            if (accepted)
            {
                previous = _ownedOutcome;
                _ownedOutcome = outcome;
                _ownedOperation = operation;
                _result = outcome.CoreResult;
                _output = outcome.Output;
                _isBusy = false;
            }
            notifications = CaptureState().ChangesSince(before);
        }
        if (!accepted)
        {
            outcome.Dispose();
            RaiseDiscarded(operation);
            return;
        }
        if (!ReferenceEquals(objA: previous, objB: outcome)) previous?.Dispose();
        NotifyState(notifications);
        _sessionMessenger.Send(new OperationSettledMessage(_session.SessionId, WorkspaceId,
            operation.OperationId, operation.Generation, OperationStatus.Succeeded));
    }

    private bool Matches(OperationLifetime operation) => ReferenceEquals(objA: ActiveOperation, objB: operation);

    private void Invalidate(OperationInvalidationReason reason, OperationLifetime? matching = null)
    {
        OperationLifetime? operation;
        PresentationOutcome? outcome = null;
        OperationGeneration generation;
        WorkspaceNotifications notifications;
        lock (_gate)
        {
            if (!CanInvalidate(reason, matching, out bool matchesActive)) return;
            WorkspaceState before = CaptureState();
            ApplyInvalidation(reason);
            operation = matchesActive ? ActiveOperation : null;
            generation = (matching ?? operation)?.Generation ?? _generation;
            if (matchesActive) _isBusy = false;
            if (reason != OperationInvalidationReason.Cancelled) outcome = ReleaseOutcome();
            notifications = CaptureState().ChangesSince(before);
        }
        outcome?.Dispose();
        try
        {
            WorkspaceObservers.NotifyAll([() => RaiseInvalidated(generation, reason), () => NotifyState(notifications)]);
        }
        finally
        {
            if (operation is not null) OperationLifetime.Observe(operation.RequestCancellationAsync());
        }
    }

    private bool CanInvalidate(OperationInvalidationReason reason, OperationLifetime? matching, out bool matchesActive)
    {
        matchesActive = matching is null || Matches(matching);
        if (!matchesActive && !ReferenceEquals(objA: _ownedOperation, objB: matching)) return false;
        return reason != OperationInvalidationReason.SessionTerminated || !_isTerminated;
    }

    private void ApplyInvalidation(OperationInvalidationReason reason)
    {
        if (reason == OperationInvalidationReason.SessionTerminated) _isTerminated = true;
        if (reason is OperationInvalidationReason.Deactivated or OperationInvalidationReason.Disposed
            or OperationInvalidationReason.SessionTerminated) IsActive = false;
    }

    private PresentationOutcome? ReleaseOutcome()
    {
        PresentationOutcome? outcome = _ownedOutcome;
        _ownedOutcome = null;
        _ownedOperation = null;
        _result = null;
        _output = ReadOnlyMemory<byte>.Empty;
        return outcome;
    }

    private async Task ObserveDiscardedAsync(Task<PresentationOutcome> pending, OperationLifetime operation)
    {
        try { await OperationLifetime.DisposeDiscardedOutcomeAsync(pending).ConfigureAwait(continueOnCapturedContext: true); }
        finally { await RetireAsync(operation).ConfigureAwait(continueOnCapturedContext: true); }
        RaiseDiscarded(operation);
    }

    private async Task RetireAsync(OperationLifetime operation)
    {
        try { await operation.DisposeAsync().ConfigureAwait(continueOnCapturedContext: false); }
        finally { lock (_gate) _pending.Remove(operation.Generation); }
    }

    private WorkspaceState CaptureState() => new()
    {
        Result = _result,
        Output = _output,
        IsBusy = _isBusy,
        IsTerminated = _isTerminated,
        IsActive = IsActive
    };

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        // ObservableRecipient changes registration atomically; its notifications join the post-lock batch.
        if (!Monitor.IsEntered(_gate)) base.OnPropertyChanged(e);
    }

    protected override void OnPropertyChanging(PropertyChangingEventArgs e)
    {
        if (!Monitor.IsEntered(_gate)) base.OnPropertyChanging(e);
    }

    private void NotifyState(WorkspaceNotifications notifications) =>
        WorkspaceObservers.NotifyState(this, notifications, changing: OnPropertyChanging, changed: OnPropertyChanged);

    private void RaiseInvalidated(OperationGeneration generation, OperationInvalidationReason reason) =>
        WorkspaceObservers.NotifyAll((Invalidated?.GetInvocationList() ?? []).Cast<EventHandler<OperationInvalidatedEventArgs>>()
            .Select<EventHandler<OperationInvalidatedEventArgs>, Action>(subscriber =>
                () => subscriber(this, new OperationInvalidatedEventArgs(generation, reason))));

    private void RaiseDiscarded(OperationLifetime operation) => CompletionDiscarded?.Invoke(this,
        new CompletionDiscardedEventArgs(operation.OperationId, operation.Generation));
}
