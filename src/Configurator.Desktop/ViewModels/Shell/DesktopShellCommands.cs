namespace Configurator.Desktop.ViewModels.Shell;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Messages;
using Configurator.Desktop.ViewModels.Editors;
using Configurator.Desktop.ViewModels.Items;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Presentation;

/// <summary>Exposes workspace entry, focus and editor commands independently of admission and shutdown.</summary>
internal abstract partial class DesktopShellCommands : ObservableObject
{
    private enum DesktopEntryTask { Fresh, Import, SavedProfile }

    protected readonly IMessenger _messenger;
    private readonly DesktopWorkspaceAppearance _appearance;
    protected bool _disposed;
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
    private readonly ISecretClipboardService? _clipboard;

    [ObservableProperty]
    private string? _focusTarget = "DefinitionPath";
    [ObservableProperty]
    private int _focusRequestGeneration = 1;
    [ObservableProperty]
    private bool _shortcutsDialogOpen;

    protected DesktopShellCommands(IMessenger messenger, DefinitionLoaderViewModel loader,
        FormWorkspaceViewModel workspace, ArtifactPublisherViewModel publisher,
        DesktopImportReviewViewModel importReview, IDesktopAppearance? theme = null,
        ISecretClipboardService? clipboard = null)
    {
        _messenger = messenger;
        _clipboard = clipboard;
        _appearance = new DesktopWorkspaceAppearance(workspace, theme, name => { if (!_disposed) OnPropertyChanged(name); });
        Loader = loader;
        Workspace = workspace;
        Navigation = new DesktopNavigationViewModel(workspace);
        Inspector = new DesktopInspectorViewModel(workspace, clipboard);
        DocumentEditor = new DocumentEditorViewModel(workspace, Navigation, messenger);
        Publisher = publisher;
        ImportReview = importReview;
        Profiles = new ProfileManagerViewModel(workspace, messenger, dialogs: loader.StorageDialogs);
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
            await _clipboard.CopyAsync(profiles.Target.Digest.Value).ConfigureAwait(continueOnCapturedContext: true);
    }
    public string WorkspaceContext => Workspace.Form is { } form
        ? form.Projection.ContextSummary?.Summary ?? Workspace.Strings.Read(form.Profile is null
            ? "WorkspaceFreshContext" : "WorkspaceProfileContext")
        : string.Empty;
    public int AppearanceIndex { get => _appearance.AppearanceIndex; set => _appearance.AppearanceIndex = value; }
    public int AccentIndex { get => _appearance.AccentIndex; set => _appearance.AccentIndex = value; }
    public WorkspaceNamingMode DefaultNamingMode
    {
        get => _appearance.DefaultNamingMode;
        set { if (!_disposed) _appearance.DefaultNamingMode = value; }
    }
    public int DefaultNamingModeIndex
    {
        get => _appearance.DefaultNamingModeIndex;
        set { if (!_disposed) _appearance.DefaultNamingModeIndex = value; }
    }

    [RelayCommand]
    public void OpenShortcutsHelp()
    {
        if (_disposed) return;
        Navigation.Layout.Stage = DesktopWorkspaceStage.Settings;
        Navigation.Layout.SettingsNavigation.SelectedSettingsSection = Navigation.Layout.SettingsNavigation.SettingsSections
            .FirstOrDefault(section => section.Id == DesktopSettingsSectionId.KeyboardAndDialogs);
        ShortcutsDialogOpen = true;
    }

    [RelayCommand]
    public void CloseShortcutsHelp() => ShortcutsDialogOpen = false;

    protected void DetachAppearance() => _appearance.Detach();

    protected void RegisterFocus(IMessenger messenger)
    {
        messenger.Register<DesktopShellCommands, FocusRequestedMessage>(this, static (root, message) =>
        {
            if (root._disposed) return;
            if (message.Target is "DefinitionUrl" or "DefinitionPath" or "SelectDefinition" or "SelectEnvSchema"
                or "SelectComposeEnvSchema" or "ProfileDirectory")
                root.Navigation.Layout.Stage = DesktopWorkspaceStage.Open;
            else if (message.Target is "SelectImport" or "ExistingFilePath" or "SelectOutput" or
                "OutputDirectory" or "FileName" or "StayOpen" or "ForceClose")
                root.Navigation.Layout.Stage = DesktopWorkspaceStage.Review;
            else if (message.Target is "ConfigurationSearch" && root.Navigation.Layout.HasWorkspace)
            {
                root.Navigation.Layout.OpenDiscovery(withCommandPalette: true);
            }
            root.FocusTarget = message.Target;
            root.FocusRequestGeneration = checked(root.FocusRequestGeneration + 1);
        });
        messenger.Register<DesktopShellCommands, FormFocusRequestedMessage>(this, static (root, _) =>
        {
            if (root._disposed) return;
            if (root._pendingEntryTask == DesktopEntryTask.Import)
            {
                root.ImportTaskExpanded = true;
                root._messenger.Send(new FocusRequestedMessage("SelectImport"));
            }
            else if (root._pendingEntryTask == DesktopEntryTask.SavedProfile)
            {
                root.Navigation.Layout.OpenCommand.Execute(null);
                root.ProfileTaskExpanded = true;
                root._messenger.Send(new FocusRequestedMessage("ProfileDirectory"));
            }
            root._pendingEntryTask = null;
        });
    }

    internal void ResetEntry()
    {
        _openMode = DesktopEntryTask.Fresh;
        _pendingEntryTask = null;
        ProfileTaskExpanded = false;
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
            Navigation.Layout.Stage = DesktopWorkspaceStage.Review;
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
        Navigation.Layout.Stage = DesktopWorkspaceStage.Open;
        _openMode = DesktopEntryTask.SavedProfile;
        _pendingEntryTask = Workspace.Form is null ? DesktopEntryTask.SavedProfile : null;
        NotifyOpenMode();
        ImportTaskExpanded = false;
        ProfileTaskExpanded = Workspace.Form is not null;
        if (Workspace.Form is not null) _messenger.Send(new FocusRequestedMessage("ProfileDirectory"));
        else FocusDefinitionPath();
    }

    internal void NotifyOpenMode()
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
        Navigation.Layout.Stage = DesktopWorkspaceStage.Review;
        await Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
    }

    [RelayCommand]
    public void ToggleInspector()
    {
        if (_disposed || Workspace.Form is null) return;
        if (Navigation.Layout.IsEndDockOpen && Navigation.Layout.IsInspectorTabVisible)
        {
            Navigation.Layout.CloseDiagnostics();
        }
        else
        {
            Navigation.Layout.Stage = DesktopWorkspaceStage.Configure;
            Navigation.Layout.SelectInspectorTab();
        }
    }

    [RelayCommand]
    public void SelectInspectorTab()
    {
        if (_disposed || Workspace.Form is null) return;
        Navigation.Layout.Stage = DesktopWorkspaceStage.Configure;
        Navigation.Layout.SelectInspectorTab();
    }

    [RelayCommand]
    public void SelectDocumentTab()
    {
        if (_disposed || Workspace.Form is null) return;
        Navigation.Layout.Stage = DesktopWorkspaceStage.Configure;
        Navigation.Layout.SelectDocumentTab();
    }

    [RelayCommand]
    public void SelectDiffTab()
    {
        if (_disposed || Workspace.Form is null) return;
        Navigation.Layout.Stage = DesktopWorkspaceStage.Configure;
        Navigation.Layout.SelectDiffTab();
    }

    [RelayCommand]
    public void CloseEndDock()
    {
        if (_disposed) return;
        Navigation.Layout.CloseDiagnostics();
    }

    [RelayCommand]
    public void OpenCommandPalette()
    {
        if (_disposed || Workspace.Form is null) return;
        Navigation.Layout.OpenDiscovery(withCommandPalette: true);
        _messenger.Send(new FocusRequestedMessage("ConfigurationSearch"));
    }

    [RelayCommand]
    public void OpenDocumentMode()
    {
        if (_disposed || Workspace.Form is null) return;
        Navigation.Layout.Stage = DesktopWorkspaceStage.Configure;
        Navigation.Layout.IsDocumentOpen = !Navigation.Layout.IsDocumentOpen;
    }

    [RelayCommand]
    public void ExecuteWorkspaceCommand(WorkspaceCommandDescriptor? command)
    {
        if (_disposed || command is null || !command.IsEnabled) return;
        DesktopWorkspaceCommands.Execute(this, command.Id);
        Navigation.Layout.IsCommandPaletteOpen = false;
        Navigation.Layout.CloseCommandPaletteCommand.Execute(null);
    }
}
