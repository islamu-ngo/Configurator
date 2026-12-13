namespace Configurator.Desktop.ViewModels.Editors;

using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Core.Definitions;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Resources;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Presentation;

/// <summary>
/// Manages generation-fenced canonical JSON and dotenv document sessions with pre-apply diff preview.
/// </summary>
internal sealed partial class DocumentEditorViewModel : DocumentPreviewViewModel, IDisposable
{
    public DesktopNavigationViewModel Navigation => _navigation;
    private bool _hasUncommittedText;
    private readonly FormWorkspaceViewModel _workspace;
    private readonly DesktopNavigationViewModel _navigation;
    private readonly IMessenger _messenger;
    private DefinitionFormModel? _form;
    private DefinitionDocumentSession? _session;
    private long _currentGeneration;
    private bool _updatingText;
    private bool _disposed;

    [ObservableProperty]
    private DefinitionDocumentRepresentation _representation = DefinitionDocumentRepresentation.Canonical;
    [ObservableProperty]
    private DefinitionDocumentApplyMode _applyMode = DefinitionDocumentApplyMode.Merge;
    [ObservableProperty]
    private string? _selectedEnvironmentArtifactId;
    [ObservableProperty]
    private IReadOnlyList<string> _environmentArtifacts = [];
    [ObservableProperty]
    private string _documentText = string.Empty;
    public DocumentEditorViewModel(
        FormWorkspaceViewModel workspace,
        DesktopNavigationViewModel navigation,
        IMessenger messenger)
    {
        _workspace = workspace;
        _navigation = navigation;
        _messenger = messenger;
        PreviewChangesCommand = new RelayCommand(() => PreviewChanges(), () => CanPreview);
        ApplyPreviewCommand = new RelayCommand(() => ApplyPreview(), () => CanApply);
        _workspace.PropertyChanged += WorkspacePropertyChanged;
        _navigation.Layout.PropertyChanged += NavigationPropertyChanged;
        _messenger.Register<DocumentEditorViewModel, FormInputsChangedMessage>(this,
            static (editor, _) => editor.HandleExternalWorkspaceChange());
        _messenger.Register<DocumentEditorViewModel, WorkspaceInvalidatedMessage>(this,
            static (editor, message) => editor.HandleGenerationInvalidated(message.Generation));
        AttachForm(_workspace.Form);
    }

    public override DesktopStrings Strings => _workspace.Strings;

    public int RepresentationIndex
    {
        get => Representation == DefinitionDocumentRepresentation.Environment && HasEnvironmentArtifacts ? 1 : 0;
        set
        {
            DefinitionDocumentRepresentation next = value == 1 && HasEnvironmentArtifacts
                ? DefinitionDocumentRepresentation.Environment
                : DefinitionDocumentRepresentation.Canonical;
            Representation = next;
        }
    }

    public int ApplyModeIndex
    {
        get => ApplyMode == DefinitionDocumentApplyMode.ReplaceRepresentedScope ? 1 : 0;
        set
        {
            if (value is 0 or 1) ApplyMode = (DefinitionDocumentApplyMode)value;
        }
    }

    public bool HasEnvironmentArtifacts => EnvironmentArtifacts.Count > 0;
    public bool IsEnvironmentRepresentation => Representation == DefinitionDocumentRepresentation.Environment && HasEnvironmentArtifacts;
    public bool CanReload => !_disposed && _form is not null;
    public bool CanPreview => !_disposed && _form is not null && _session is not null;
    public bool CanApply => !_disposed && HasCandidate;
    public IRelayCommand PreviewChangesCommand { get; }
    public override IRelayCommand ApplyPreviewCommand { get; }

    [RelayCommand]
    public void ReloadFromWorkspace()
    {
        if (_disposed || _form is null) return;
        OpenSessionFromForm();
    }

    public bool PreviewChanges()
    {
        if (_disposed || _form is null || _session is null)
        {
            LastErrorCode = "document-stale";
            IsStale = true;
            return false;
        }

        // Clearing the old preview can synchronously notify workspace and text bindings.
        ClearPreview();
        IsStale = false;
        if (!Preview(_session, _form, _currentGeneration, DocumentText, ApplyMode)) return false;
        if (_navigation.Layout.IsDocumentTabVisible)
            _navigation.Layout.SelectDiffTab();
        return true;
    }

    public Task<bool> PreviewChangesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(PreviewChanges());
    }

    public bool ApplyPreview()
    {
        var result = Apply(_disposed ? null : _session, _form, _currentGeneration);
        if (result is null) return false;

        if (!result.Succeeded)
        {
            LastErrorCode = result.Code;
            IsStale = string.Equals(a: result.Code, b: "document-stale", StringComparison.Ordinal);
            return false;
        }

        OpenSessionFromForm();
        LastErrorCode = result.Code;
        _messenger.Send(new StatusChangedMessage(result.Code, _currentGeneration));
        return true;
    }

    partial void OnDocumentTextChanged(string value)
    {
        if (_updatingText || _disposed) return;
        _hasUncommittedText = true;
        _session?.InvalidateText();
        ClearPreview();
        IsStale = false;
        LastErrorCode = string.Empty;
    }

    partial void OnRepresentationChanged(DefinitionDocumentRepresentation value)
    {
        OnPropertyChanged(nameof(RepresentationIndex));
        OnPropertyChanged(nameof(IsEnvironmentRepresentation));
        if (!_disposed && _form is not null) OpenSessionFromForm();
    }

    partial void OnSelectedEnvironmentArtifactIdChanged(string? value)
    {
        if (!_disposed && _form is not null && Representation == DefinitionDocumentRepresentation.Environment)
            OpenSessionFromForm();
    }

    partial void OnApplyModeChanged(DefinitionDocumentApplyMode value)
    {
        OnPropertyChanged(nameof(ApplyModeIndex));
        ClearPreview();
    }

    private void HandleGenerationInvalidated(long generation)
    {
        _currentGeneration = generation;
        CheckGeneration(generation);
    }

    private void HandleExternalWorkspaceChange()
    {
        if (_disposed || _form is null) return;
        CheckRevision(_form);
    }

    private void AttachForm(DefinitionFormModel? next)
    {
        if (ReferenceEquals(objA: _form, objB: next)) return;
        if (_form is not null) _form.ViewChanged -= FormViewChanged;
        _form = next;
        ClearSession();

        if (_form is null)
        {
            EnvironmentArtifacts = [];
            SelectedEnvironmentArtifactId = null;
            _updatingText = true;
            try { DocumentText = string.Empty; }
            finally { _updatingText = false; }
            NotifyMetadataChanged();
            return;
        }

        _form.ViewChanged += FormViewChanged;
        RefreshEnvironmentArtifacts();
        OpenSessionFromForm();
        NotifyMetadataChanged();
    }

    private void RefreshEnvironmentArtifacts()
    {
        if (_form is null)
        {
            EnvironmentArtifacts = [];
            SelectedEnvironmentArtifactId = null;
            return;
        }
        string[] envIds = _form.Projection.EligibleArtifacts
            .Where(artifact => artifact.Format == DefinitionArtifactFormat.Dotenv)
            .Select(artifact => artifact.Id)
            .ToArray();
        EnvironmentArtifacts = Array.AsReadOnly(envIds);
        SelectedEnvironmentArtifactId = envIds.FirstOrDefault();
        if (Representation == DefinitionDocumentRepresentation.Environment && !HasEnvironmentArtifacts)
            Representation = DefinitionDocumentRepresentation.Canonical;
        OnPropertyChanged(nameof(HasEnvironmentArtifacts));
        OnPropertyChanged(nameof(IsEnvironmentRepresentation));
    }

    private void OpenSessionFromForm()
    {
        ClearSession();
        _hasUncommittedText = false;
        if (_form is null) return;
        try
        {
            DefinitionDocumentRepresentation mode = Representation == DefinitionDocumentRepresentation.Environment &&
                                                    SelectedEnvironmentArtifactId is not null
                ? DefinitionDocumentRepresentation.Environment
                : DefinitionDocumentRepresentation.Canonical;
            string? artifactId = mode == DefinitionDocumentRepresentation.Environment
                ? SelectedEnvironmentArtifactId
                : null;
            _session = _form.OpenDocument(mode, artifactId);
            byte[] source = _session.ReadSource();
            try
            {
                _updatingText = true;
                DocumentText = Encoding.UTF8.GetString(source);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(source);
                _updatingText = false;
            }
            LastErrorCode = string.Empty;
            IsStale = false;
        }
        catch (InvalidOperationException exception)
        {
            LastErrorCode = exception.Message;
            _updatingText = true;
            try { DocumentText = string.Empty; }
            finally { _updatingText = false; }
        }
        NotifyCommands();
    }

    private void ClearSession()
    {
        ClearPreview();
        _session?.Dispose();
        _session = null;
        Diagnostics = [];
        OnPropertyChanged(nameof(HasDiagnostics));
    }

    private void FormViewChanged(object? sender, EventArgs args) => RefreshEnvironmentArtifacts();

    private void WorkspacePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_disposed) return;
        if (args.PropertyName == nameof(FormWorkspaceViewModel.Form)) AttachForm(_workspace.Form);
        else if (args.PropertyName == nameof(FormWorkspaceViewModel.Strings)) NotifyMetadataChanged();
    }

    private void NavigationPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!_disposed && args.PropertyName == nameof(DesktopWorkspaceLayout.IsDocumentOpen) &&
            _navigation.Layout.IsDocumentOpen && _form is not null && !_hasUncommittedText)
            OpenSessionFromForm();
    }

    private void NotifyMetadataChanged()
    {
        OnPropertyChanged(nameof(Strings));
        OnPropertyChanged(nameof(ChangesCountSummary));
        NotifyCommands();
    }

    private void NotifyCommands()
    {
        ReloadFromWorkspaceCommand.NotifyCanExecuteChanged();
        PreviewChangesCommand.NotifyCanExecuteChanged();
        ApplyPreviewCommand.NotifyCanExecuteChanged();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _workspace.PropertyChanged -= WorkspacePropertyChanged;
        _navigation.Layout.PropertyChanged -= NavigationPropertyChanged;
        if (_form is not null) _form.ViewChanged -= FormViewChanged;
        _messenger.UnregisterAll(this);
        ClearSession();
        _updatingText = true;
        try { DocumentText = string.Empty; }
        finally { _updatingText = false; }
    }
}
