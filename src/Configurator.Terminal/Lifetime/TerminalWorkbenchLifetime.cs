namespace Configurator.Terminal.Lifetime;

using System.ComponentModel;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Presentation;
using Configurator.Terminal.Buffers;
using Configurator.Terminal.Operations;
using Configurator.Terminal.Resources;
using Configurator.Terminal.Views.Layout;
using Configurator.Terminal.Views.Windows;
using global::Terminal.Gui.App;
using global::Terminal.Gui.ViewBase;

/// <summary>Owns observer subscriptions, callback generations and the bounded shutdown sequence.</summary>
internal sealed class TerminalWorkbenchLifetime(TerminalWindow host, IApplication application,
    PresentationWorkspace workspace, TerminalArtifactOperation operation,
    TerminalSecretBuffer secret, Action<Action> dispatch, TimeProvider timeProvider,
    Func<string, CancellationToken, Task<ReadOnlyMemory<byte>>>? readImport,
    Func<CancellationToken, ValueTask> cooperativeYield) : IDisposable
{
    internal TerminalImportOperation Imports { get; } = new(operation.Form, dispatch, readImport,
        cooperativeYield: cooperativeYield);
    private readonly WeakReference<TerminalWindow> _owner = new(host);
    private readonly CancellationTokenSource _secretCancellation = new();
    private readonly CancellationTokenSource _preparationCancellation = new();
    private bool _disposed;
    private int _closeRequested;
    private int _callbackGeneration;
    private bool _observersDetached;

    internal CancellationToken SecretToken => _secretCancellation.Token;
    internal CancellationToken PreparationToken => _preparationCancellation.Token;
    internal bool IsClosing => Volatile.Read(ref _closeRequested) != 0;
    internal bool IsDisposed => Volatile.Read(ref _disposed);
    internal bool IsInteractive => !IsClosing && !IsDisposed;
    internal int Generation => Volatile.Read(ref _callbackGeneration);
    internal bool AllowStop { get; private set; }
    internal Task Shutdown { get; private set; } = Task.CompletedTask;

    internal void BindEvents(TerminalWorkbenchViewport viewport)
    {
        operation.Invalidated += OperationInvalidated;
        operation.PublicationChanged += host.Publication.PublicationChanged;
        operation.Form.ViewChanged += FormViewChanged;
        operation.Form.ImportComparisonChanged += host.Import.ImportComparisonChanged;
        workspace.PropertyChanged += WorkspaceChanged;
        host.ViewportChanged += viewport.ViewportUpdated;
    }

    internal void ClearPrivateState()
    {
        host.Secrets.ClearSecretDialog();
        host.Transitions.RetireTransfer();
        Imports.RequestCancellationAsync();
        host.Editing.UpdateInputs(() =>
        {
            host.MaskedInput.ClearSensitiveState();
            host.ImportPathInput.Text = string.Empty;
            host.ImportPathInput.ClearHistoryChanges();
            operation.ClearPrivateState();
        });
        host.ShowField();
        host.PublicInput.ClearHistoryChanges();
        host.Status("PrivateCleared");
    }

    internal void RequestStopFromSignal()
    {
        secret.Clear();
        if (IsDisposed || Interlocked.Exchange(ref _closeRequested, 1) != 0) return;
        _secretCancellation.Cancel();
        _preparationCancellation.Cancel();
        Observe(Imports.RequestCancellationAsync());
        Observe(workspace.RequestCancellationAsync());
        CaptureCallback().Post(static window => window.Lifetime.BeginClose(), duringClose: true);
    }

    private void BeginClose()
    {
        ClearPrivateState();
        foreach (View view in host.SubViews) view.Enabled = false;
        host.Status("ShutdownWaiting");
        Task pending = Task.WhenAll(Imports.Completion, workspace.WaitForPendingOperationsAsync(),
            host.SecretCompletion, host.PreparationCompletion);
        Observe(pending);
        Shutdown = FinishCloseAsync(pending, timeProvider, CaptureCallback());
        Observe(Shutdown);
    }

    private static async Task FinishCloseAsync(Task pending, TimeProvider timeProvider, TerminalWindowCallback callback)
    {
        bool unknown = false;
        try { await pending.WaitAsync(TimeSpan.FromSeconds(2), timeProvider).ConfigureAwait(continueOnCapturedContext: false); }
        catch (TimeoutException) { unknown = true; }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception) && (pending.IsFaulted || pending.IsCanceled))
        {
            // Containment reason: Treat a faulted or cancelled save during close as an unknown outcome rather than reporting completion.
            unknown = true;
        }
        callback.Post(window => window.Lifetime.FinishClose(unknown), duringClose: true);
    }

    private void FinishClose(bool unknown)
    {
        if (unknown)
        {
            operation.MarkPublicationUnknown();
            host.Status("ShutdownUnknown");
        }
        ProtectedArtifactPublicationReceipt? receipt = operation.LatestPublication;
        if (host.ExitCode == 4) host.ExitCode = host.Publication.Presenter.ExitCode(receipt);
        if (receipt is not null)
            host.Feedback.Text = (unknown ? host.LocalizedText("ShutdownUnknown") + " " : string.Empty)
                + TerminalStrings.FormatClosingReceipt(receipt, operation.Form.Locale);
        DetachObservers();
        AllowStop = true;
        application.RequestStop(host);
    }

    internal TerminalWindowCallback CaptureCallback() => new(_owner, Generation, dispatch);
    internal void DispatchToOwner(Action<TerminalWindow> callback) => CaptureCallback().Post(callback);

    internal static void Observe(Task task) => _ = task.ContinueWith(completed => _ = completed.Exception,
        CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
        TaskScheduler.Default);

    private void DetachObservers()
    {
        if (_observersDetached) return;
        _observersDetached = true;
        Interlocked.Increment(ref _callbackGeneration);
        Imports.Settled -= host.Import.ImportSettled;
        Imports.Dispose();
        workspace.PropertyChanged -= WorkspaceChanged;
        operation.Invalidated -= OperationInvalidated;
        operation.PublicationChanged -= host.Publication.PublicationChanged;
        operation.Form.ViewChanged -= FormViewChanged;
        operation.Form.ImportComparisonChanged -= host.Import.ImportComparisonChanged;
        host.ViewportChanged -= host.WorkbenchViewport.ViewportUpdated;
    }

    private void OperationInvalidated(object? sender, EventArgs args)
    {
        workspace.Deactivate();
        workspace.Activate();
    }

    private void WorkspaceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(PresentationWorkspace.IsBusy))
            DispatchToOwner(static window => window.Publication.UpdateResult());
    }

    private void FormViewChanged(object? sender, EventArgs args) =>
        DispatchToOwner(static window =>
        {
            window.SectionNavigator.Refresh();
            window.ShowField();
        });

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        host.Transitions.RetireProfile();
        host.Secrets.ClearSecretDialog();
        host.Transitions.RetireTransfer();
        _secretCancellation.Cancel();
        _secretCancellation.Dispose();
        _preparationCancellation.Cancel();
        _preparationCancellation.Dispose();
        DetachObservers();
        host.MaskedInput.ClearSensitiveState();
        host.ImportPathInput.Text = string.Empty;
        workspace.Deactivate();
        operation.ClearPrivateState();
    }
}

/// <summary>Posts asynchronous results without retaining a closed window or crossing its observer generation.</summary>
internal sealed class TerminalWindowCallback(WeakReference<TerminalWindow> owner, int generation, Action<Action> dispatch)
{
    internal void Post(Action<TerminalWindow> callback, bool duringClose = false)
    {
        try
        {
            dispatch(() =>
            {
                if (owner.TryGetTarget(out TerminalWindow? window) && !window.Lifetime.IsDisposed
                    && window.Lifetime.Generation == generation && window.Lifetime.IsClosing == duringClose)
                    callback(window);
            });
        }
        catch (Exception exception) when (exception is NotInitializedException or ObjectDisposedException)
        {
            // Containment reason: Drop callbacks when the terminal dispatcher is uninitialized or disposed during teardown.
        }
    }
}
