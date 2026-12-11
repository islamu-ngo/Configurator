namespace Configurator.Desktop.ViewModels;

using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Resources;
using Configurator.Desktop.Services;
using Configurator.Presentation;

/// <summary>Coordinates operation lifetime and status without owning field or artifact behavior.</summary>
public sealed partial class DesktopShellViewModel : ObservableObject, IDisposable
{
    private enum DesktopEntryTask { Fresh, Import, SavedProfile }

    private readonly IMessenger _messenger;
    private readonly TimeProvider _timeProvider;
    private readonly DesktopSukiThemeService? _theme;
    private WorkspaceNamingMode _defaultNamingMode = WorkspaceNamingMode.Humanized;
    private DesktopOperation? _activeOperation;
    private DesktopOperation? _currentAdmission;
    private readonly HashSet<DesktopOperation> _admissions = [];
    private readonly Dictionary<(Guid Family, long Revision), Configurator.Core.ArtifactDigest> _admittedDefinitions = [];
    private const int MaximumAdmittedDefinitions = 128;
    private TaskCompletionSource<bool>? _closeDecision;
    private Task<bool>? _closeTask;
    private long _generation;
    private bool _disposed;
    private DesktopEntryTask? _pendingEntryTask;
    private DesktopEntryTask _openMode;
    public bool IsFreshEntry => _openMode == DesktopEntryTask.Fresh;
    public bool IsExistingEntry => _openMode == DesktopEntryTask.Import;
    public bool IsProfileEntry => _openMode == DesktopEntryTask.SavedProfile;
    public bool NeedsEntryDefinition => !IsFreshEntry && Workspace.Form is null;
    public bool ShowEntryDefinitionSources => IsFreshEntry || Workspace.Form is null;
    public bool ShowEntryProfile => IsProfileEntry && Workspace.Form is not null;

    [ObservableProperty]
    private bool _profileTaskExpanded;

    [ObservableProperty]
    private bool _importTaskExpanded;
    private DesktopStatusGuidance _guidance = DesktopStatusGuidance.DefinitionRequired;
    private readonly ISecretClipboardService? _clipboard;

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
    private string? _focusTarget = "DefinitionPath";
    [ObservableProperty]
    private int _focusRequestGeneration = 1;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CloseMessage))]
    [NotifyCanExecuteChangedFor(nameof(StayOpenCommand))]
    private bool _isClosing;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CloseMessage))]
    [NotifyCanExecuteChangedFor(nameof(ForceCloseCommand))]
    private bool _closeDecisionRequired;
    [ObservableProperty]
    private bool _shortcutsDialogOpen;

    public DesktopShellViewModel(IMessenger messenger, DefinitionLoaderViewModel loader,
        FormWorkspaceViewModel workspace, ArtifactPublisherViewModel publisher,
        DesktopImportReviewViewModel importReview, TimeProvider? timeProvider = null, DesktopSukiThemeService? theme = null,
        ISecretClipboardService? clipboard = null)
    {
        _messenger = messenger;
        _clipboard = clipboard;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _theme = theme ?? (Avalonia.Application.Current as App)?.Appearance;
        if (_theme is not null) _theme.PropertyChanged += OnAppearanceChanged;
        Loader = loader;
        Workspace = workspace;
        Navigation = new DesktopNavigationViewModel(workspace);
        Inspector = new DesktopInspectorViewModel(workspace, clipboard);
        DocumentEditor = new DocumentEditorViewModel(workspace, Navigation, messenger);
        Publisher = publisher;
        ImportReview = importReview;
        Profiles = new ProfileManagerViewModel(workspace, messenger, dialogs: loader.StorageDialogs);
        messenger.Register<DesktopShellViewModel, OperationRequestedMessage>(this,
            static (root, message) => root.Begin(message));
        messenger.Register<DesktopShellViewModel, InputsInvalidatedMessage>(this,
            static (root, _) => root.Invalidate());
        messenger.Register<DesktopShellViewModel, DefinitionPathEditedMessage>(this,
            static (root, _) =>
            {
                root._currentAdmission?.Cancel();
                if (root._activeOperation is not null) root.Invalidate();
            });
        messenger.Register<DesktopShellViewModel, FormInputsChangedMessage>(this,
            static (root, _) => root.Invalidate());
        messenger.Register<DesktopShellViewModel, AdmissionRequestedMessage>(this,
            static (root, message) => message.Reply(root.BeginAdmission(message.CancellationToken)));
        messenger.Register<DesktopShellViewModel, WorkspaceReplacementRequestedMessage>(this,
            static (root, message) => message.Reply(root.ReplaceWorkspaceAsync(message)));
        messenger.Register<DesktopShellViewModel, LocalWorkspaceOpeningMessage>(this,
            static (root, message) => message.Reply(root.RetireForLocalOpenAsync(message.Operation)));
        messenger.Register<DesktopShellViewModel, LocalWorkspaceOpenedMessage>(this,
            static (root, message) => message.Reply(root.AdoptLocalWorkspaceAsync(message)));
        messenger.Register<DesktopShellViewModel, StatusChangedMessage>(this, static (root, message) =>
        {
            if (!root._disposed && (message.Generation is null || message.Generation == root._generation))
                root.SetStatus(message.Status, message.Guidance);
        });
        workspace.PropertyChanged += WorkspaceChanged;
        messenger.Register<DesktopShellViewModel, FocusRequestedMessage>(this, static (root, message) =>
        {
            if (root._disposed) return;
            if (message.Target is "DefinitionUrl" or "DefinitionPath" or "SelectDefinition" or "SelectEnvSchema"
                or "SelectComposeEnvSchema" or "ProfileDirectory")
                root.Navigation.Stage = DesktopWorkspaceStage.Open;
            else if (message.Target is "SelectImport" or "ExistingFilePath" or "SelectOutput" or
                "OutputDirectory" or "FileName" or "StayOpen" or "ForceClose")
                root.Navigation.Stage = DesktopWorkspaceStage.Review;
            else if (message.Target is "ConfigurationSearch" && root.Navigation.HasWorkspace)
            {
                root.Navigation.OpenDiscovery(withCommandPalette: true);
            }
            root.FocusTarget = message.Target;
            root.FocusRequestGeneration = checked(root.FocusRequestGeneration + 1);
        });
        messenger.Register<DesktopShellViewModel, FormFocusRequestedMessage>(this, static (root, _) =>
        {
            if (root._disposed) return;
            if (root._pendingEntryTask == DesktopEntryTask.Import)
            {
                root.ImportTaskExpanded = true;
                root._messenger.Send(new FocusRequestedMessage("SelectImport"));
            }
            else if (root._pendingEntryTask == DesktopEntryTask.SavedProfile)
            {
                root.Navigation.OpenCommand.Execute(null);
                root.ProfileTaskExpanded = true;
                root._messenger.Send(new FocusRequestedMessage("ProfileDirectory"));
            }
            root._pendingEntryTask = null;
        });
    }

    public DefinitionLoaderViewModel Loader { get; }
    public FormWorkspaceViewModel Workspace { get; }
    public DesktopNavigationViewModel Navigation { get; }
    public DocumentEditorViewModel DocumentEditor { get; }
    public DesktopInspectorViewModel Inspector { get; }
    public ArtifactPublisherViewModel Publisher { get; }
    public DesktopImportReviewViewModel ImportReview { get; }
    public ProfileManagerViewModel Profiles { get; }
    public string WorkspaceIdentity => Workspace.Profiles is { } profiles
        ? Workspace.Strings.Format("WorkspaceIdentityFormat", profiles.Target.Title, profiles.Target.Revision)
        : string.Empty;
    public string WorkspaceDigestPreview => Workspace.Profiles is { } profiles
        ? profiles.Target.Digest.Value[..12] : string.Empty;
    public string LocalWorkspaceDisclosure
    {
        get
        {
            if (Workspace.LocalWorkspace is not { } local) return string.Empty;
            var origin = local.Origin;
            string dialect = origin.Dialect == Configurator.Core.Dotenv.EnvironmentDestinationDialect.Compose ? "compose" : "docker-run";
            return Workspace.Strings.Read("EnvSchemaDisclosure") + " " +
                Workspace.Strings.Format("EnvSchemaOrigin", $"\u2066{dialect}\u2069", origin.UninitializedManualInputs) +
                (origin.Losses.Count == 0 ? "" : "\n" + string.Join(" · ", origin.Losses.Select(loss =>
                    $"\u2066{loss.Classification}: {loss.Code} ×{loss.Count}\u2069")));
        }
    }

    private bool CanCopyWorkspaceDigest() => !_disposed && !Workspace.IsLocalWorkspace;

    [RelayCommand(CanExecute = nameof(CanCopyWorkspaceDigest))]
    private async Task CopyWorkspaceDigestAsync()
    {
        if (!_disposed && _clipboard is not null && Workspace.Profiles is { } profiles)
            await _clipboard.CopyAsync(profiles.Target.Digest.Value);
    }
    public string WorkspaceContext => Workspace.Form is { } form
        ? form.Projection.ContextSummary?.Summary ?? Workspace.Strings.Read(form.Profile is null
            ? "WorkspaceFreshContext" : "WorkspaceProfileContext")
        : string.Empty;
    public int AppearanceIndex
    {
        get => _theme?.AppearanceIndex ?? 0;
        set { if (!_disposed && _theme is not null) _theme.AppearanceIndex = value; }
    }
    public int AccentIndex
    {
        get => _theme?.AccentIndex ?? 0;
        set { if (!_disposed && _theme is not null) _theme.AccentIndex = value; }
    }

    public WorkspaceNamingMode DefaultNamingMode
    {
        get => _defaultNamingMode;
        set
        {
            if (_disposed || !Enum.IsDefined(value) || value == _defaultNamingMode) return;
            _defaultNamingMode = value;
            Workspace.DefaultNamingMode = value;
            OnPropertyChanged(nameof(DefaultNamingMode));
            OnPropertyChanged(nameof(DefaultNamingModeIndex));
        }
    }
    public int DefaultNamingModeIndex
    {
        get => (int)_defaultNamingMode;
        set
        {
            if (value is >= 0 and <= 1) DefaultNamingMode = (WorkspaceNamingMode)value;
        }
    }

    [RelayCommand]
    public void OpenShortcutsHelp()
    {
        if (_disposed) return;
        Navigation.Stage = DesktopWorkspaceStage.Settings;
        Navigation.SelectedSettingsSection = Navigation.SettingsSections
            .FirstOrDefault(section => section.Id == DesktopSettingsSectionId.KeyboardAndDialogs);
        ShortcutsDialogOpen = true;
    }

    [RelayCommand]
    public void CloseShortcutsHelp() => ShortcutsDialogOpen = false;

    /// <summary>Physical settlement, including consumer-owned cleanup; cancellation alone never completes this task.</summary>
    public Task ActiveCompletion => Task.WhenAll(_admissions.Select(operation => operation.Completion)
        .Append(_activeOperation?.Completion ?? Task.CompletedTask));
    public bool HasPendingAdmission => _admissions.Count > 0;
    internal Func<CancellationToken, Task<bool>>? ConfirmWorkspaceDiscard { get; set; }
    public bool IsCloseAuthorized { get; private set; }
    public string CloseMessage => Workspace.Strings.Read(CloseDecisionRequired ? "CloseUnknown" : "ClosePending");
    public bool CanForceClose => !_disposed && CloseDecisionRequired;
    public bool CanStayOpen => !_disposed && IsClosing;
    public string StatusHelp => Workspace.Strings.Read("Status" + _guidance);
    public string StatusDisplay => ResolveStatusDisplay(Status, Workspace.Strings);
    private void OnAppearanceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!_disposed) OnPropertyChanged(args.PropertyName);
    }

    private void SetStatus(string status, DesktopStatusGuidance guidance)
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

    private static string ResolveStatusDisplay(string? status, DesktopStrings strings)
    {
        if (string.IsNullOrWhiteSpace(status)) return string.Empty;

        string code = status.Trim();
        int colonIndex = code.IndexOf(':');
        string prefix = colonIndex >= 0 ? code[..colonIndex] : code;

        string? resourceKey = prefix switch
        {
            "definition-required" => "StatusCodeDefinitionRequired",
            "definition-loaded" => "StatusCodeDefinitionLoaded",
            "definition-invalid" => "StatusCodeDefinitionInvalid",
            "definition-revision-conflict" => "WorkspaceRevisionConflict",
            "definition-admission-limit" => "WorkspaceAdmissionLimit",
            "workspace-discard-denied" => "WorkspaceDiscardDenied",
            "workspace-discard-stale" => "WorkspaceDiscardStale",
            "definition-unreadable" => "StatusCodeDefinitionUnreadable",
            "path-empty" => "StatusCodePathEmpty",
            "load-cancelled" => "StatusCodeLoadCancelled",
            "inputs-changed" => "StatusCodeInputsChanged",
            "operation-cancelled" => "StatusCodeOperationCancelled",
            "close-failed" => "StatusCodeCloseFailed",
            "startup-failed" => "StatusCodeStartupFailed",
            "review-cancellation-requested" => "StatusCodeReviewCancellationRequested",
            "review-preparation-discarded" => "StatusCodeReviewPreparationDiscarded",
            "validation-ready" => "StatusCodeValidationReady",
            "validation-invalid" => "StatusCodeValidationInvalid",
            "artifact-ready" => "StatusCodePreparationReady",
            "artifact-incomplete" => "StatusCodePreparationIncomplete",
            "artifact-invalid" or "preparation-fault" => prefix == "preparation-fault"
                ? "StatusCodePreparationFault"
                : "StatusCodePreparationInvalid",
            "save-complete" => "StatusCodeSaveComplete",
            "save-failed" or "save-blocked" or "save-aborted" or "save-target-exists" or "save-denied" => "StatusCodeSaveFailed",
            "bundle-save-complete" => "StatusCodeBundleSaveComplete",
            "bundle-save-partial" => "StatusCodeBundleSavePartial",
            "bundle-save-blocked" => "StatusCodeBundleSaveBlocked",
            "bundle-invalid" => "StatusCodeBundleInvalid",
            "import-ready" => "StatusCodeImportReady",
            "import-comparison-ready" => "StatusCodeImportComparisonReady",
            "import-unreadable" or "import-read-failed" or "import-unsupported" or "import-invalid" or "import-conflict" => "StatusCodeImportFailed",
            "document-preview-ready" => "StatusCodeDocumentPreviewReady",
            "document-applied" => "StatusCodeDocumentApplied",
            "document-stale" => "StatusCodeDocumentStale",
            "document-invalid" or "document-rejected" or "document-parse-failed" => "StatusCodeDocumentError",
            "selection-unavailable" => "StatusCodeSelectionUnavailable",
            "selection-nonlocal" => "StatusCodeSelectionNonlocal",
            "remote-uri-invalid" or "remote-host-blocked" or "remote-payload-limit" or "remote-fetch-failed" or "remote-definition-invalid" => "StatusCodeRemoteError",
            "store-unavailable" or "store-project-not-found" or "store-revision-not-found" or "store-snapshot-mismatch" or "store-asset-corrupt" or "store-open-failed" => "StatusCodeStoreOpenFailed",
            _ when prefix.StartsWith("save-", StringComparison.Ordinal) => "StatusCodeSaveFailed",
            _ when prefix.StartsWith("bundle-save-", StringComparison.Ordinal) => "StatusCodeBundleSaveBlocked",
            _ when prefix.StartsWith("import-", StringComparison.Ordinal) => "StatusCodeImportFailed",
            _ when prefix.StartsWith("document-", StringComparison.Ordinal) => "StatusCodeDocumentError",
            _ when prefix.StartsWith("remote-", StringComparison.Ordinal) => "StatusCodeRemoteError",
            _ when prefix.StartsWith("store-", StringComparison.Ordinal) => "StatusCodeStoreOpenFailed",
            _ => null
        };

        return resourceKey is not null ? strings.Read(resourceKey) : string.Empty;
    }

    private void Begin(OperationRequestedMessage message)
    {
        if (_disposed || IsBusy || IsClosing || IsCloseAuthorized)
        {
            message.Reply(null);
            return;
        }
        long generation = _generation;
        DesktopOperation? operation = null;
        _activeOperation = new DesktopOperation(generation,
            () => !_disposed && generation == _generation,
            () =>
            {
                if (ReferenceEquals(objA: _activeOperation, objB: operation))
                {
                    _activeOperation = null;
                    SetOperationState(busy: false, null);
                }
            }, message.CancellationToken);
        operation = _activeOperation;
        SetOperationState(busy: true, message.Kind);
        message.Reply(_activeOperation);
    }

    private DesktopOperation? BeginAdmission(CancellationToken token)
    {
        if (_disposed || IsClosing || IsCloseAuthorized || token.IsCancellationRequested) return null;
        DesktopOperation? previous = _currentAdmission;
        DesktopOperation? operation = null;
        operation = new DesktopOperation(_generation,
            () => !_disposed && !IsClosing && ReferenceEquals(objA: _currentAdmission, objB: operation),
            () =>
            {
                _admissions.Remove(operation!);
                if (ReferenceEquals(objA: _currentAdmission, objB: operation)) _currentAdmission = null;
                OnPropertyChanged(nameof(HasPendingAdmission));
            }, token)
        {
            ExpectedForm = Workspace.Form,
            ExpectedRevision = Workspace.Form?.InputRevision ?? 0
        };
        _currentAdmission = operation;
        _admissions.Add(operation);
        OnPropertyChanged(nameof(HasPendingAdmission));
        previous?.Cancel();
        return operation;
    }

    private async Task<bool> RetireForLocalOpenAsync(DesktopOperation operation)
    {
        bool IsSourceCurrent() => ReferenceEquals(objA: Workspace.Form, objB: operation.ExpectedForm) &&
            (Workspace.Form?.InputRevision ?? 0) == operation.ExpectedRevision;
        if (!operation.IsCurrent || !IsSourceCurrent()) return false;
        if (Workspace.HasChanges &&
            (ConfirmWorkspaceDiscard is not { } confirm || !await confirm(operation.Token))) return false;
        return await operation.TryCommitAsync(() =>
        {
            if (!IsSourceCurrent()) return false;
            Invalidate();
            Workspace.Clear();
            Loader.ClearAdmittedDefinition();
            return true;
        });
    }

    private Task<bool> AdoptLocalWorkspaceAsync(LocalWorkspaceOpenedMessage request) =>
        request.Operation.TryCommitAsync(() =>
        {
            if (Workspace.Form is not null) return false;
            _openMode = DesktopEntryTask.Fresh;
            _pendingEntryTask = null;
            ProfileTaskExpanded = false;
            Workspace.Replace(request.Workspace);
            NotifyOpenMode();
            SetStatus("definition-loaded", DesktopStatusGuidance.General);
            _messenger.Send(new FormFocusRequestedMessage());
            return true;
        });

    private async Task<bool> ReplaceWorkspaceAsync(WorkspaceReplacementRequestedMessage request)
    {
        bool IsReplacementCurrent() => ReferenceEquals(objA: Workspace.Form, objB: request.ExpectedForm) &&
            (Workspace.Form?.InputRevision ?? 0) == request.ExpectedRevision &&
            (request.IsSourceCurrent?.Invoke() ?? true);

        if (!request.Operation.IsCurrent || !IsReplacementCurrent())
            return false;

        var definition = request.Release;
        if (!ReferenceEquals(objA: definition.Preparation, objB: request.Candidate.Definition)) return false;
        var key = (definition.FamilyId, definition.Revision);
        bool CheckIdentity()
        {
            if (_admittedDefinitions.TryGetValue(key, out var digest))
            {
                if (digest == definition.Digest) return true;
                SetStatus("definition-revision-conflict", DesktopStatusGuidance.DefinitionInvalid);
                return false;
            }
            if (_admittedDefinitions.Count < MaximumAdmittedDefinitions) return true;
            SetStatus("definition-admission-limit", DesktopStatusGuidance.General);
            return false;
        }

        if (!CheckIdentity()) return false;
        if (request.ExpectedForm?.HasWorkspaceChanges == true)
        {
            if (!request.Interactive || ConfirmWorkspaceDiscard is not { } confirm)
            {
                SetStatus("workspace-discard-denied", DesktopStatusGuidance.General);
                return false;
            }
            if (!await confirm(request.Operation.Token))
            {
                if (request.Operation.IsCurrent) SetStatus("workspace-discard-denied", DesktopStatusGuidance.General);
                return false;
            }
        }

        return await request.Operation.TryCommitAsync(() =>
        {
            if (!IsReplacementCurrent())
            {
                SetStatus("workspace-discard-stale", DesktopStatusGuidance.General);
                return false;
            }
            if (!CheckIdentity()) return false;

            _admittedDefinitions.TryAdd(key, definition.Digest);
            Invalidate();
            FocusTarget = null;
            FocusRequestGeneration = checked(FocusRequestGeneration + 1);
            Workspace.Replace(definition, request.Candidate);
            Loader.ObserveAdmittedDefinition(definition);
            SetStatus("definition-loaded", DesktopStatusGuidance.General);
            _messenger.Send(new FormFocusRequestedMessage());
            return true;
        });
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

    private void Invalidate(bool explicitlyCancelled = false)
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
        _currentAdmission?.Cancel(explicitlyRequested: true);
        Invalidate(explicitlyCancelled: true);
        SetStatus("operation-cancelled", DesktopStatusGuidance.Cancelled);
    }

    [RelayCommand]
    private void FocusDefinitionPath() => _messenger.Send(new FocusRequestedMessage("DefinitionPath"));

    [RelayCommand]
    private void StartFreshTask()
    {
        _openMode = DesktopEntryTask.Fresh;
        NotifyOpenMode();
        _pendingEntryTask = DesktopEntryTask.Fresh;
        ImportTaskExpanded = false;
        ProfileTaskExpanded = false;
        FocusDefinitionPath();
    }

    [RelayCommand]
    private void UseExistingTask()
    {
        _openMode = DesktopEntryTask.Import;
        NotifyOpenMode();
        _pendingEntryTask = DesktopEntryTask.Import;
        ProfileTaskExpanded = false;
        if (Workspace.Form is not null)
        {
            Navigation.Stage = DesktopWorkspaceStage.Review;
            ImportTaskExpanded = true;
            _pendingEntryTask = null;
            _messenger.Send(new FocusRequestedMessage("SelectImport"));
            return;
        }
        FocusDefinitionPath();
    }

    private bool CanOpenSavedProfileTask() => !_disposed && !Workspace.IsLocalWorkspace;

    [RelayCommand(CanExecute = nameof(CanOpenSavedProfileTask))]
    private void OpenSavedProfileTask()
    {
        if (!CanOpenSavedProfileTask()) return;
        Navigation.Stage = DesktopWorkspaceStage.Open;
        _openMode = DesktopEntryTask.SavedProfile;
        _pendingEntryTask = Workspace.Form is null ? DesktopEntryTask.SavedProfile : null;
        NotifyOpenMode();
        ImportTaskExpanded = false;
        ProfileTaskExpanded = Workspace.Form is not null;
        if (Workspace.Form is not null) _messenger.Send(new FocusRequestedMessage("ProfileDirectory"));
        else FocusDefinitionPath();
    }

    private void NotifyOpenMode()
    {
        OpenSavedProfileTaskCommand.NotifyCanExecuteChanged();
        CopyWorkspaceDigestCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsFreshEntry));
        OnPropertyChanged(nameof(IsExistingEntry));
        OnPropertyChanged(nameof(IsProfileEntry));
        OnPropertyChanged(nameof(NeedsEntryDefinition));
        OnPropertyChanged(nameof(ShowEntryDefinitionSources));
        OnPropertyChanged(nameof(ShowEntryProfile));
    }

    [RelayCommand]
    private async Task ReviewAndPrepareAsync()
    {
        if (_disposed) return;
        Navigation.Stage = DesktopWorkspaceStage.Review;
        await Publisher.PrepareSelectionAsync();
    }

    [RelayCommand]
    public void ToggleInspector()
    {
        if (_disposed || Workspace.Form is null) return;
        if (Navigation.IsEndDockOpen && Navigation.IsInspectorTabVisible)
        {
            Navigation.CloseDiagnostics();
        }
        else
        {
            Navigation.Stage = DesktopWorkspaceStage.Configure;
            Navigation.SelectInspectorTab();
        }
    }

    [RelayCommand]
    public void SelectInspectorTab()
    {
        if (_disposed || Workspace.Form is null) return;
        Navigation.Stage = DesktopWorkspaceStage.Configure;
        Navigation.SelectInspectorTab();
    }

    [RelayCommand]
    public void SelectDocumentTab()
    {
        if (_disposed || Workspace.Form is null) return;
        Navigation.Stage = DesktopWorkspaceStage.Configure;
        Navigation.SelectDocumentTab();
    }

    [RelayCommand]
    public void SelectDiffTab()
    {
        if (_disposed || Workspace.Form is null) return;
        Navigation.Stage = DesktopWorkspaceStage.Configure;
        Navigation.SelectDiffTab();
    }

    [RelayCommand]
    public void CloseEndDock()
    {
        if (_disposed) return;
        Navigation.CloseDiagnostics();
    }

    [RelayCommand]
    public void OpenCommandPalette()
    {
        if (_disposed || Workspace.Form is null) return;
        Navigation.OpenDiscovery(withCommandPalette: true);
        _messenger.Send(new FocusRequestedMessage("ConfigurationSearch"));
    }

    [RelayCommand]
    public void OpenDocumentMode()
    {
        if (_disposed || Workspace.Form is null) return;
        Navigation.Stage = DesktopWorkspaceStage.Configure;
        Navigation.IsDocumentOpen = !Navigation.IsDocumentOpen;
    }

    [RelayCommand]
    public void ExecuteWorkspaceCommand(WorkspaceCommandDescriptor? command)
    {
        if (_disposed || command is null || !command.IsEnabled) return;
        switch (command.Id)
        {
            case WorkspaceCommandId.Undo:
                if (Workspace.UndoCommand.CanExecute(null)) Workspace.UndoCommand.Execute(null);
                break;
            case WorkspaceCommandId.Redo:
                if (Workspace.RedoCommand.CanExecute(null)) Workspace.RedoCommand.Execute(null);
                break;
            case WorkspaceCommandId.SwitchToSectionBySection:
                Navigation.Stage = DesktopWorkspaceStage.Configure;
                Navigation.IsDocumentOpen = false;
                Navigation.LayoutMode = ConfigureLayoutMode.SectionBySection;
                break;
            case WorkspaceCommandId.SwitchToAllSections:
                if (Navigation.HasWorkspace)
                {
                    Navigation.Stage = DesktopWorkspaceStage.Configure;
                    Navigation.IsDocumentOpen = false;
                    Navigation.LayoutMode = ConfigureLayoutMode.AllSections;
                }
                break;
            case WorkspaceCommandId.SwitchToReview:
                if (Navigation.HasWorkspace) Navigation.Stage = DesktopWorkspaceStage.Review;
                break;
            case WorkspaceCommandId.SwitchToFiles:
                Navigation.Stage = DesktopWorkspaceStage.Open;
                break;
            case WorkspaceCommandId.ToggleNamingMode:
                if (Workspace.ToggleNamingModeCommand.CanExecute(null)) Workspace.ToggleNamingModeCommand.Execute(null);
                break;
            case WorkspaceCommandId.ToggleInspector:
                ToggleInspector();
                break;
            case WorkspaceCommandId.OpenDocumentEditor:
                OpenDocumentMode();
                break;
            case WorkspaceCommandId.OpenShortcutsHelp:
                OpenShortcutsHelp();
                break;
            case WorkspaceCommandId.JumpToNextError:
                if (Navigation.JumpNextErrorCommand.CanExecute(null))
                {
                    Navigation.Stage = DesktopWorkspaceStage.Configure;
                    Navigation.JumpNextErrorCommand.Execute(null);
                }
                break;
            case WorkspaceCommandId.JumpToNextRequired:
                if (Navigation.JumpNextRequiredCommand.CanExecute(null))
                {
                    Navigation.Stage = DesktopWorkspaceStage.Configure;
                    Navigation.JumpNextRequiredCommand.Execute(null);
                }
                break;
            case WorkspaceCommandId.JumpToNextUnvisited:
                if (Navigation.JumpNextUnvisitedCommand.CanExecute(null))
                {
                    Navigation.Stage = DesktopWorkspaceStage.Configure;
                    Navigation.JumpNextUnvisitedCommand.Execute(null);
                }
                break;
        }
        Navigation.IsCommandPaletteOpen = false;
        Navigation.CloseCommandPaletteCommand.Execute(null);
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
        foreach (DesktopOperation admission in _admissions.ToArray()) admission.Cancel();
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
                await Task.WhenAny(settlement, deadline, decision.Task);
                if (!ReferenceEquals(objA: _closeDecision, objB: decision)) return false;
                if (!settlement.IsCompleted && !decision.Task.IsCompleted)
                {
                    Publisher.MarkPublicationUnknown();
                    CloseDecisionRequired = true;
                    _messenger.Send(new FocusRequestedMessage("StayOpen"));
                    await Task.WhenAny(task1: settlement, task2: decision.Task);
                }
            }
            if (!ReferenceEquals(objA: _closeDecision, objB: decision)) return false;
            if (settlement.IsCompleted) await settlement;
            IsCloseAuthorized = !decision.Task.IsCompleted || await decision.Task;
            CloseDecisionRequired = false;
            return IsCloseAuthorized;
        }
        finally
        {
            await deadlineCancellation.CancelAsync();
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
        foreach (DesktopOperation admission in _admissions.ToArray()) admission.Cancel();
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
        if (_theme is not null) _theme.PropertyChanged -= OnAppearanceChanged;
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
