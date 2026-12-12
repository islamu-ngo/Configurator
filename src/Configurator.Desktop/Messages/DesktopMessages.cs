namespace Configurator.Desktop.Messages;

using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.Mvvm.Messaging.Messages;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Presentation;

internal sealed record FormWorkspaceChangedMessage(DefinitionFormModel? Form, LocalEnvWorkspace? LocalWorkspace = null);
internal sealed record FormInputsChangedMessage;
internal sealed record InputsInvalidatedMessage;
internal sealed record DefinitionPathEditedMessage;
internal sealed record WorkspaceInvalidatedMessage(long Generation);
internal sealed record OperationStateMessage(bool IsBusy, string? Kind);
internal sealed record StatusChangedMessage(string Status, long? Generation = null,
    DesktopStatusGuidance Guidance = DesktopStatusGuidance.General);
internal sealed record FocusRequestedMessage(string Target);
internal sealed record FormFocusRequestedMessage;
internal sealed record FormValidationRequestedMessage(Action<bool> Reply);
internal sealed record OperationRequestedMessage(string Kind, Action<DesktopOperation?> Reply,
    CancellationToken CancellationToken);

internal sealed record AdmissionRequestedMessage(Action<DesktopOperation?> Reply, CancellationToken CancellationToken);

internal enum WorkspaceReplacementMode { NonInteractive, Interactive }

internal sealed class WorkspaceReplacementRequestedMessage : AsyncRequestMessage<bool>
{
    public required DesktopOperation Operation { get; init; }
    public required Definition Release { get; init; }
    public required DefinitionFormModel Candidate { get; init; }
    public required DefinitionFormModel? ExpectedForm { get; init; }
    public required long ExpectedRevision { get; init; }
    public required WorkspaceReplacementMode Mode { get; init; }
    public Func<bool>? IsSourceCurrent { get; init; }
}

internal sealed record LocalWorkspaceOpeningMessage(DesktopOperation Operation, Action<Task<bool>> Reply);
internal sealed record LocalWorkspaceOpenedMessage(DesktopOperation Operation, LocalEnvWorkspace Workspace, Action<Task<bool>> Reply);

/// <summary>The shell may cancel and observe work. Only the executing command can settle it.</summary>
internal readonly struct DesktopOperationMonitor(DesktopOperation operation)
{
    internal bool IsCurrent => operation.IsCurrent;
    internal Task Completion => operation.Completion;
    internal bool Tracks(DesktopOperation? candidate) => ReferenceEquals(objA: operation, objB: candidate);
    internal void Cancel(bool explicitlyRequested = false) => operation.Cancel(explicitlyRequested);
}

/// <summary>Owns physical settlement independently of owner-context adoption and UI release.</summary>
internal sealed class DesktopOperation : IDisposable
{
    private readonly object _gate = new();
    private readonly Func<bool> _isCurrent;
    private readonly Action _complete;
    private readonly SynchronizationContext? _owner;
    private readonly CancellationTokenSource _cancellation;
    private readonly CancellationToken _requestedCancellation;
    private bool _completed;
    private bool _explicitCancellation;
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public DesktopOperation(long generation, Func<bool> isCurrent, Action complete, CancellationToken token)
    {
        Generation = generation;
        _isCurrent = isCurrent;
        _complete = complete;
        _owner = SynchronizationContext.Current;
        _requestedCancellation = token;
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        Token = _cancellation.Token;
    }

    public long Generation { get; }
    public CancellationToken Token { get; }
    public bool IsCurrent => !_completed && !Token.IsCancellationRequested && _isCurrent();
    public Task Completion => _completion.Task;
    internal DefinitionFormModel? ExpectedForm { get; init; }
    internal long ExpectedRevision { get; init; }
    internal bool WasCancelled => _requestedCancellation.IsCancellationRequested || _explicitCancellation;

    public static DesktopOperation? Begin(IMessenger messenger, string kind,
        CancellationToken cancellationToken = default)
    {
        DesktopOperation? operation = null;
        messenger.Send(new OperationRequestedMessage(kind, value => operation = value, cancellationToken));
        return operation;
    }

    internal static DesktopOperation? BeginAdmission(IMessenger messenger, CancellationToken cancellationToken = default)
    {
        DesktopOperation? operation = null;
        messenger.Send(new AdmissionRequestedMessage(value => operation = value, cancellationToken));
        return operation;
    }

    internal Task<bool> TryCommitAsync(Func<bool> commit)
    {
        if (_owner is null || ReferenceEquals(objA: SynchronizationContext.Current, objB: _owner))
            return Task.FromResult(IsCurrent && commit());

        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _owner.Post(_ =>
        {
            try { result.TrySetResult(IsCurrent && commit()); }
            catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
            {
                // Containment reason: Fault the awaiting commit task instead of letting a posted callback escape onto the UI thread.
                result.TrySetException(exception);
            }
        }, null);
        return result.Task;
    }

    internal void Cancel(bool explicitlyRequested = false)
    {
        lock (_gate)
        {
            if (_completed) return;
            _explicitCancellation |= explicitlyRequested;
            _cancellation.Cancel();
        }
    }

    /// <summary>Cancellation retires queued adoption, but never releases storage underneath an executing adoption.</summary>
    internal async Task<bool> TryApplyAsync(Action apply)
    {
        var applied = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool executing = false;
        using CancellationTokenRegistration registration = Token.Register(() =>
        {
            lock (_gate)
                if (!executing) applied.TrySetResult(result: false);
        });
        void Apply()
        {
            lock (_gate)
            {
                if (applied.Task.IsCompleted) return;
                executing = true;
                try
                {
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
                    Configurator.Engineering.MeasureNativePreparation.Mark("adoption-start");
#endif
                    if (IsCurrent) apply();
                    applied.TrySetResult(IsCurrent);
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
                    Configurator.Engineering.MeasureNativePreparation.Mark("adoption-end");
#endif
                }
                catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
                {
                    // Containment reason: Complete the adoption task with the callback failure so the awaiting operation cannot hang.
                    applied.TrySetException(exception);
                }
                finally { executing = false; }
            }
        }
        if (_owner is null || ReferenceEquals(objA: SynchronizationContext.Current, objB: _owner)) Apply();
        else _owner.Post(_ => Apply(), null);
        return await applied.Task.ConfigureAwait(continueOnCapturedContext: false);
    }

    internal void Finish(Action? apply = null)
    {
        lock (_gate)
        {
            if (_completed) return;
            _completed = true;
        }
        _cancellation.Dispose();
        void Complete()
        {
            try
            {
                if (!Token.IsCancellationRequested && _isCurrent()) apply?.Invoke();
            }
            finally { _complete(); }
        }
        try
        {
            if (_owner is null || ReferenceEquals(objA: SynchronizationContext.Current, objB: _owner)) Complete();
            else _owner.Post(_ => Complete(), null);
        }
        finally
        {
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            Configurator.Engineering.MeasureNativePreparation.Mark("physical-settled");
#endif
            _completion.TrySetResult();
        }
    }

    public void Dispose() => Finish();
}
