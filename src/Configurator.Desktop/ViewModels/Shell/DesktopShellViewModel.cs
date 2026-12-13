namespace Configurator.Desktop.ViewModels.Shell;

using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Messages;
using Configurator.Desktop.ViewModels.Editors;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Presentation;

/// <summary>Coordinates operation lifetime and status without owning field or artifact behavior.</summary>
internal sealed partial class DesktopShellViewModel : DesktopShellCommands, IDisposable
{
    private readonly TimeProvider _timeProvider;
    private DesktopOperationMonitor? _activeOperation;
    private readonly DesktopWorkspaceAdmission _admission;
    private TaskCompletionSource<bool>? _closeDecision;
    private Task<bool>? _closeTask;
    private long _generation;
    private DesktopStatusGuidance _guidance = DesktopStatusGuidance.DefinitionRequired;
    [ObservableProperty]
    private bool _isBusy;
    [ObservableProperty]
    private bool _isSaving;
    private string? _activeOperationKind;
    [ObservableProperty]
    private bool _isSelecting;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusHelp))]
    [NotifyPropertyChangedFor(nameof(StatusDisplay))]
    private string _status = "definition-required";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CloseMessage))]
    [NotifyCanExecuteChangedFor(nameof(StayOpenCommand))]
    private bool _isClosing;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CloseMessage))]
    [NotifyCanExecuteChangedFor(nameof(ForceCloseCommand))]
    private bool _closeDecisionRequired;

    public DesktopShellViewModel(IMessenger messenger, DefinitionLoaderViewModel loader,
        FormWorkspaceViewModel workspace, ArtifactPublisherViewModel publisher,
        DesktopImportReviewViewModel importReview, TimeProvider? timeProvider = null, IDesktopAppearance? theme = null,
        ISecretClipboardService? clipboard = null)
        : base(messenger, loader, workspace, publisher, importReview, theme, clipboard)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _admission = new DesktopWorkspaceAdmission(this, messenger);
        RegisterOperations(messenger);
        workspace.PropertyChanged += WorkspaceChanged;
        RegisterFocus(messenger);
    }

    private void RegisterOperations(IMessenger messenger)
    {
        messenger.Register<DesktopShellViewModel, OperationRequestedMessage>(this,
            static (root, message) => message.Reply(root.Begin(message.Kind, message.CancellationToken)));
        messenger.Register<DesktopShellViewModel, InputsInvalidatedMessage>(this,
            static (root, _) => root.Invalidate());
        messenger.Register<DesktopShellViewModel, DefinitionPathEditedMessage>(this,
            static (root, _) =>
            {
                root._admission.Cancel();
                if (root._activeOperation is not null) root.Invalidate();
            });
        messenger.Register<DesktopShellViewModel, FormInputsChangedMessage>(this,
            static (root, _) => root.Invalidate());
        messenger.Register<DesktopShellViewModel, AdmissionRequestedMessage>(this,
            static (root, message) => message.Reply(root._admission.Begin(root._generation, message.CancellationToken)));
        messenger.Register<DesktopShellViewModel, WorkspaceReplacementRequestedMessage>(this,
            static (root, message) => message.Reply(root._admission.ReplaceWorkspaceAsync(message)));
        messenger.Register<DesktopShellViewModel, LocalWorkspaceOpeningMessage>(this,
            static (root, message) => message.Reply(root._admission.RetireForLocalOpenAsync(message.Operation)));
        messenger.Register<DesktopShellViewModel, LocalWorkspaceOpenedMessage>(this,
            static (root, message) => message.Reply(root._admission.AdoptLocalWorkspaceAsync(message)));
        messenger.Register<DesktopShellViewModel, StatusChangedMessage>(this, static (root, message) =>
        {
            if (!root._disposed && (message.Generation is null || message.Generation == root._generation))
                root.SetStatus(message.Status, message.Guidance);
        });
    }

    internal bool CanContinueAdmission => !_disposed && !IsClosing;
    internal bool CanAdmit => CanContinueAdmission && !IsCloseAuthorized;
    internal void AdmissionsChanged() => OnPropertyChanged(nameof(HasPendingAdmission));

    /// <summary>Physical settlement, including consumer-owned cleanup; cancellation alone never completes this task.</summary>
    public Task ActiveCompletion => Task.WhenAll(_admission.Completions
        .Append(_activeOperation?.Completion ?? Task.CompletedTask));
    public bool HasPendingAdmission => _admission.HasPending;
    internal Func<CancellationToken, Task<bool>>? ConfirmWorkspaceDiscard { get; set; }
    public bool IsCloseAuthorized { get; private set; }
    public string CloseMessage => Workspace.Strings.Read(CloseDecisionRequired ? "CloseUnknown" : "ClosePending");
    public bool CanForceClose => !_disposed && CloseDecisionRequired;
    public bool CanStayOpen => !_disposed && IsClosing;
    public string StatusHelp => Workspace.Strings.Read("Status" + _guidance);
    public string StatusDisplay => DesktopStatusDisplay.Resolve(Status, Workspace.Strings);

    internal void SetStatus(string status, DesktopStatusGuidance guidance)
    {
        _guidance = guidance;
        Status = status;
        OnPropertyChanged(nameof(StatusHelp));
        OnPropertyChanged(nameof(StatusDisplay));
    }

    private void WorkspaceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(FormWorkspaceViewModel.Form) or nameof(FormWorkspaceViewModel.HasChanges)
            or nameof(FormWorkspaceViewModel.Strings))
        {
            OnPropertyChanged(nameof(WorkspaceIdentity));
            OnPropertyChanged(nameof(WorkspaceDigestPreview));
            OnPropertyChanged(nameof(WorkspaceContext));
            OnPropertyChanged(nameof(LocalWorkspaceDisclosure));
            NotifyOpenMode();
        }
        if (args.PropertyName != nameof(FormWorkspaceViewModel.Strings)) return;
        Loader.SetLocale(Workspace.SelectedLocale);
        OnPropertyChanged(nameof(StatusHelp));
        OnPropertyChanged(nameof(StatusDisplay));
        OnPropertyChanged(nameof(CloseMessage));
    }

    private DesktopOperation? Begin(string kind, CancellationToken token)
    {
        if (_disposed || IsBusy || IsClosing || IsCloseAuthorized) return null;
        long generation = _generation;
        DesktopOperation? operation = null;
        operation = new DesktopOperation(generation,
            () => !_disposed && generation == _generation,
            () =>
            {
                if (_activeOperation?.Tracks(operation) == true)
                {
                    _activeOperation = null;
                    SetOperationState(busy: false, null);
                }
            }, token);
        _activeOperation = new DesktopOperationMonitor(operation);
        SetOperationState(busy: true, kind);
        return operation;
    }

    private void SetOperationState(bool busy, string? kind)
    {
        _activeOperationKind = busy ? kind : null;
        IsBusy = busy;
        IsSaving = busy && kind == "save";
        IsSelecting = busy && kind == "selection";
        if (_disposed)
        {
            Loader.IsBusy = busy;
            Workspace.IsBusy = busy;
            Publisher.IsBusy = busy;
            Publisher.IsSaving = IsSaving;
            Publisher.IsSelecting = IsSelecting;
            ImportReview.IsBusy = busy;
        }
        else _messenger.Send(new OperationStateMessage(busy, kind));
        NotifyReviewCancellation();
    }

    public bool CanCancelReviewWork => !_disposed && !IsClosing &&
        _activeOperationKind is "prepare" or "save" && _activeOperation?.IsCurrent == true;

    private void NotifyReviewCancellation()
    {
        OnPropertyChanged(nameof(CanCancelReviewWork));
        CancelReviewWorkCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsClosingChanged(bool value) => NotifyReviewCancellation();

    internal void Invalidate(bool explicitlyCancelled = false)
    {
        checked { _generation++; }
        _activeOperation?.Cancel(explicitlyCancelled);
        NotifyReviewCancellation();
        _messenger.Send(new WorkspaceInvalidatedMessage(_generation));
        if (!_disposed) SetStatus(Workspace.Form is null ? "definition-required" : "inputs-changed",
            Workspace.Form is null ? DesktopStatusGuidance.DefinitionRequired : DesktopStatusGuidance.InputsChanged);
    }

    [RelayCommand(CanExecute = nameof(CanCancelReviewWork))]
    private void CancelReviewWork()
    {
        if (!CanCancelReviewWork) return;
        Invalidate(explicitlyCancelled: true);
        SetStatus("review-cancellation-requested", DesktopStatusGuidance.Cancelled);
    }

    [RelayCommand]
    public void Cancel()
    {
        if (_disposed) return;
        _admission.Cancel(explicitlyRequested: true);
        Invalidate(explicitlyCancelled: true);
        SetStatus("operation-cancelled", DesktopStatusGuidance.Cancelled);
    }

    /// <summary>Shares one close intent while retaining the exact physical settlement task.</summary>
    public Task<bool> RequestCloseAsync()
    {
        if (_disposed || IsCloseAuthorized) return Task.FromResult(result: true);
        if (_closeDecision is not null) return _closeTask!;
        Task settlement = ActiveCompletion;
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _closeDecision = decision;
        IsClosing = true;
        _admission.CancelAll();
        Invalidate();
        _closeTask = DrainForCloseAsync(settlement, decision);
        return _closeTask;
    }

    internal void ReportCloseFailure()
    {
        if (!_disposed) SetStatus("close-failed", DesktopStatusGuidance.General);
    }

    internal void ReportStartupFailure()
    {
        if (!_disposed) SetStatus("startup-failed", DesktopStatusGuidance.General);
    }

    private async Task<bool> DrainForCloseAsync(Task settlement, TaskCompletionSource<bool> decision)
    {
        using var deadlineCancellation = new CancellationTokenSource();
        try
        {
            if (!settlement.IsCompleted)
            {
                Task deadline = Task.Delay(TimeSpan.FromSeconds(2), _timeProvider, deadlineCancellation.Token);
                await Task.WhenAny(settlement, deadline, decision.Task).ConfigureAwait(continueOnCapturedContext: true);
                if (!ReferenceEquals(objA: _closeDecision, objB: decision)) return false;
                if (!settlement.IsCompleted && !decision.Task.IsCompleted)
                {
                    Publisher.MarkPublicationUnknown();
                    CloseDecisionRequired = true;
                    _messenger.Send(new FocusRequestedMessage("StayOpen"));
                    await Task.WhenAny(task1: settlement, task2: decision.Task).ConfigureAwait(continueOnCapturedContext: true);
                }
            }
            if (!ReferenceEquals(objA: _closeDecision, objB: decision)) return false;
            if (settlement.IsCompleted) await settlement.ConfigureAwait(continueOnCapturedContext: true);
            IsCloseAuthorized = !decision.Task.IsCompleted || await decision.Task.ConfigureAwait(continueOnCapturedContext: true);
            CloseDecisionRequired = false;
            return IsCloseAuthorized;
        }
        finally
        {
            await deadlineCancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
            if (ReferenceEquals(objA: _closeDecision, objB: decision))
            {
                _closeDecision = null;
                CloseDecisionRequired = false;
                if (!IsCloseAuthorized) IsClosing = false;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanStayOpen))]
    public void StayOpen()
    {
        if (!CanStayOpen || _closeDecision is not { } decision) return;
        _closeDecision = null;
        decision.TrySetResult(result: false);
        CloseDecisionRequired = false;
        IsClosing = false;
        _admission.CancelAll();
        _messenger.Send(new FocusRequestedMessage("Cancel"));
    }

    [RelayCommand(CanExecute = nameof(CanForceClose))]
    public void ForceClose()
    {
        if (CanForceClose) _closeDecision?.TrySetResult(result: true);
    }

    public void Dispose()
    {
        Workspace.PropertyChanged -= WorkspaceChanged;
        if (_disposed) return;
        _disposed = true;
        DetachAppearance();
        _closeDecision?.TrySetResult(result: false);
        _closeDecision = null;
        CloseDecisionRequired = false;
        IsClosing = false;
        Invalidate();
        Loader.Dispose();
        ImportReview.Dispose();
        Profiles.Dispose();
        Publisher.Dispose();
        DocumentEditor.Dispose();
        Inspector.Dispose();
        Navigation.Dispose();
        Workspace.Dispose();
        _messenger.UnregisterAll(this);
        ForceCloseCommand.NotifyCanExecuteChanged();
        StayOpenCommand.NotifyCanExecuteChanged();
    }

    public override string ToString() => nameof(DesktopShellViewModel);
}
