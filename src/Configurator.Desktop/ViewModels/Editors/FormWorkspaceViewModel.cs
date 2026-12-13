namespace Configurator.Desktop.ViewModels.Editors;

using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Core.Definitions;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Resources;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Items;
using Configurator.Presentation;

/// <summary>Owns the editable Presentation form and projects its fields without storing duplicate answers.</summary>
internal sealed partial class FormWorkspaceViewModel : DesktopOutputWorkflow, IDisposable
{
    private readonly FormFieldFactory _factory;
    private IReadOnlyList<FieldViewModel> _fields = [];
    private IReadOnlyList<ExperienceChoiceViewModel> _experiences = [];
    private WorkspaceNamingMode _defaultNamingMode = WorkspaceNamingMode.Humanized;
    private string? _experienceLocale;

    public FormWorkspaceViewModel(
        IMessenger messenger,
        ISecretClipboardService? clipboard = null,
        ISecretGeneratorDialogService? secretGeneratorDialog = null)
        : base(messenger)
    {
        _factory = new FormFieldFactory(clipboard, secretGeneratorDialog);
        ValidateCommand = new RelayCommand(() => Validate(), () => CanValidate);
        UndoCommand = new RelayCommand(() => Undo(), () => CanUndo);
        RedoCommand = new RelayCommand(() => Redo(), () => CanRedo);
        ToggleNamingModeCommand = new RelayCommand(() => ToggleNamingMode(), () => !_disposed && Form is not null);
        messenger.Register<FormWorkspaceViewModel, WorkspaceInvalidatedMessage>(this,
            static (workspace, _) => workspace.RetireTransfer());
        messenger.Register<FormWorkspaceViewModel, OperationStateMessage>(this,
            static (workspace, message) => workspace.IsBusy = message.IsBusy);
        messenger.Register<FormWorkspaceViewModel, FormValidationRequestedMessage>(this,
            static (workspace, message) => message.Reply(workspace.Validate()));
        messenger.Register<FormWorkspaceViewModel, FormFocusRequestedMessage>(this,
            static (workspace, _) => workspace.FirstVisible?.RequestFocus());
    }

    internal event Action<FieldViewModel>? EditorFocusRequested;
    public event Action<bool>? ValidationCompleted;
    public IReadOnlyList<FieldViewModel> Fields => _fields;
    public IReadOnlyList<ExperienceChoiceViewModel> Experiences => _experiences;
    public IReadOnlyList<string> Locales => Form?.Definition.Locales ?? [];
    public Configurator.Desktop.Resources.DesktopStrings Strings => new(Form?.Locale);
    public string LocaleLabel => Strings.LocaleLabel;
    public string? SelectedLocale
    {
        get => Form?.Locale;
        set { if (!_disposed && value is not null) Form?.SelectLocale(value); }
    }
    public ExperienceChoiceViewModel? SelectedExperience
    {
        get => Experiences.FirstOrDefault(experience => experience.Id == Form?.SelectedExperienceId);
        set
        {
            if (!_disposed && value is not null) Form?.SelectExperience(value.Id);
        }
    }
    public bool OptionalEditorsExpanded
    {
        get => Form?.OptionalEditorsExpanded ?? false;
        set
        {
            if (!_disposed) Form?.SetAllSectionsExpanded(value);
        }
    }
    public FlowDirection FlowDirection => (Form is null ? Strings.Culture.TextInfo.IsRightToLeft : Form.Direction == "rtl")
        ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    public FieldViewModel? FirstError => Fields.FirstOrDefault(item => item.IsVisible && item.HasError);
    public override FieldViewModel? FirstVisible => Fields.FirstOrDefault(item => item.IsVisible && item.IsRequired)
        ?? Fields.FirstOrDefault(item => item.IsVisible);
    public bool CanValidate => !_disposed && !IsBusy && Form is not null;
    public override IRelayCommand ValidateCommand { get; }
    public WorkspaceNamingMode DefaultNamingMode
    {
        get => _defaultNamingMode;
        internal set
        {
            if (_disposed || !Enum.IsDefined(value) || value == _defaultNamingMode) return;
            _defaultNamingMode = value;
            if (Form is not null) Form.SetWorkspaceNamingMode(value);
            NotifyPresentationState();
        }
    }
    public WorkspaceNamingMode NamingMode => Form?.PresentationOptions.NamingMode ?? _defaultNamingMode;
    public bool IsTechnicalNaming => NamingMode == WorkspaceNamingMode.Technical;
    public bool CanUndo => !_disposed && !IsBusy && Form?.CanUndo == true;
    public bool CanRedo => !_disposed && !IsBusy && Form?.CanRedo == true;
    public string UndoLabel => Form?.LastUndoLabel is { Length: > 0 } label
        ? $"{Strings["UndoLabel"]}: {label}" : Strings["UndoLabel"];
    public string RedoLabel => Form?.LastRedoLabel is { Length: > 0 } label
        ? $"{Strings["RedoLabel"]}: {label}" : Strings["RedoLabel"];
    public IRelayCommand UndoCommand { get; }
    public IRelayCommand RedoCommand { get; }
    public IRelayCommand ToggleNamingModeCommand { get; }

    public bool Undo() => CanUndo && Form!.Undo();
    public bool Redo() => CanRedo && Form!.Redo();

    public void ToggleNamingMode()
    {
        if (_disposed || Form is null) return;
        WorkspaceNamingMode next = IsTechnicalNaming
            ? WorkspaceNamingMode.Humanized
            : WorkspaceNamingMode.Technical;
        Form.SetWorkspaceNamingMode(next);
        NotifyPresentationState();
    }

    internal DefinitionProfileActions? Profiles { get; private set; }
    internal LocalEnvWorkspace? LocalWorkspace { get; private set; }
    public bool IsLocalWorkspace => LocalWorkspace is not null;

    internal void Replace(LocalEnvWorkspace local) => ReplaceForm(local.Form, local);

    internal void Replace(Definition release, DefinitionFormModel form)
    {
        ReplaceForm(form, profiles: new DefinitionProfileActions(release, form));
    }

    internal void Clear() => ReplaceForm(null);

    private void ReplaceForm(DefinitionFormModel? form, LocalEnvWorkspace? local = null,
        DefinitionProfileActions? profiles = null)
    {
        RetireForm();
        Profiles = profiles;
        LocalWorkspace = local;
        _form = form;
        InitializeFields(form);
        // Notify ItemsSource lists and defer ViewChanged subscription until after Form replacement
        // so re-entrant section-opened notifications never fire Selected* while selectors still hold empty lists.
        OnPropertyChanged(nameof(Locales));
        OnPropertyChanged(nameof(Experiences));
        OnPropertyChanged(nameof(Form));
        OnPropertyChanged(nameof(IsLocalWorkspace));
        OnPropertyChanged(nameof(Fields));
        OnPropertyChanged(nameof(SelectedExperience));
        OnPropertyChanged(nameof(OptionalEditorsExpanded));
        OnPropertyChanged(nameof(SelectedLocale));
        OnPropertyChanged(nameof(FlowDirection));
        NotifyFieldState();
        NotifyPresentationState();
        if (form is not null)
        {
            form.InputChanged += InputChanged;
            form.ViewChanged += ViewChanged;
            form.PropertyChanged += WorkflowChanged;
        }
        ValidateCommand.NotifyCanExecuteChanged();
        ToggleNamingModeCommand.NotifyCanExecuteChanged();
        _messenger.Send(new FormWorkspaceChangedMessage(form, local));
    }

    private void RetireForm()
    {
        if (_form is not null)
        {
            _form.InputChanged -= InputChanged;
            _form.ViewChanged -= ViewChanged;
            _form.PropertyChanged -= WorkflowChanged;
        }
        ClearTransfer();
        _factory.Dispose();
        if (LocalWorkspace is { } previous) previous.Dispose();
        else _form?.Dispose();
    }

    private void InitializeFields(DefinitionFormModel? form)
    {
        if (form is not null)
        {
            form.SetWorkspaceNamingMode(_defaultNamingMode);
        }
        _experiences = form?.DisplayExperiences.Select(experience =>
            new ExperienceChoiceViewModel(id: experience.Id, title: experience.Title)).ToArray() ?? [];
        _experienceLocale = form?.Locale;
        ReplaceOutputTasks(form);
        if (form is not null)
        {
            _fields = _factory.Create(form);
            foreach (FieldViewModel field in _fields)
            {
                field.FocusRequested += RevealEditor;
                field.SuggestionReviewRequested = ReviewSuggestion;
            }
        }
        else _fields = [];
    }

    private void InputChanged(object? sender, EventArgs args)
    {
        RetireTransfer();
        _messenger.Send(new FormInputsChangedMessage());
        NotifyFieldState();
        NotifyPresentationState();
    }

    private void NotifyPresentationState()
    {
        OnPropertyChanged(nameof(HasChanges));
        OnPropertyChanged(nameof(NamingMode));
        OnPropertyChanged(nameof(IsTechnicalNaming));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(UndoLabel));
        OnPropertyChanged(nameof(RedoLabel));
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    private void NotifyFieldState()
    {
        RefreshOutputTasks();
        RefreshConfigurationChoices();
        OnPropertyChanged(nameof(Strings));
        OnPropertyChanged(nameof(LocaleLabel));
        OnPropertyChanged(nameof(FirstError));
        OnPropertyChanged(nameof(FirstVisible));
    }

    private void ViewChanged(object? sender, EventArgs args)
    {
        if (_experienceLocale != Form?.Locale)
        {
            _experienceLocale = Form?.Locale;
            foreach (DefinitionFormExperience experience in Form?.DisplayExperiences ?? [])
                _experiences.Single(choice => choice.Id == experience.Id).RefreshTitle(experience.Title);
            foreach (DesktopTransferCandidateViewModel candidate in TransferCandidates)
                candidate.RefreshLocalizedText();
            OnPropertyChanged(nameof(TransferApplyLabel));
        }
        OnPropertyChanged(nameof(SelectedLocale));
        OnPropertyChanged(nameof(FlowDirection));
        OnPropertyChanged(nameof(SelectedExperience));
        OnPropertyChanged(nameof(OptionalEditorsExpanded));
        NotifyFieldState();
        NotifyPresentationState();
    }

    public bool Validate()
    {
        if (_disposed || IsBusy) return false;
        if (Form is null)
        {
            _messenger.Send(new StatusChangedMessage("definition-required", Guidance: DesktopStatusGuidance.DefinitionRequired));
            return false;
        }
        try
        {
            foreach (FieldViewModel field in Fields) field.RequestValidationFeedback();
            DefinitionValidationResult result = Form.CheckConfiguration();
            bool ready = result.IsReady && !Form.HasInputErrors;
            NotifyFieldState();
            ValidationCompleted?.Invoke(ready);
            _messenger.Send(ValidationStatus(ready, result));
            if (!ready) FocusFirstError();
            return ready;
        }
        catch (DefinitionException exception)
        {
            NotifyFieldState();
            ValidationCompleted?.Invoke(obj: false);
            FocusFirstError();
            _messenger.Send(new StatusChangedMessage($"validation-invalid:{exception.Code}", Guidance: DesktopStatusGuidance.ValidationInvalid));
            return false;
        }
    }

    private StatusChangedMessage ValidationStatus(bool ready, DefinitionValidationResult result) =>
        new(ready ? "validation-ready" : "validation-invalid:" +
            string.Join(",", result.Diagnostics.Select(item => $"{item.FieldId}:{item.Code}")
                .Concat(Form!.Fields.Where(item => item.InputDiagnosticCode is not null || !item.TryValue(out _))
                    .Select(item => $"{item.Definition.Id}:input-invalid"))),
            Guidance: ready ? DesktopStatusGuidance.General : DesktopStatusGuidance.ValidationInvalid);

    private void FocusFirstError()
    {
        if (FirstError is not { } field) return;
        EditorFocusRequested?.Invoke(field);
        field.RequestFocus();
    }

    private void RevealEditor(FieldViewModel field) => EditorFocusRequested?.Invoke(field);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReplaceForm(null);
        _messenger.UnregisterAll(this);
    }

    public override string ToString() => nameof(FormWorkspaceViewModel);
}

/// <summary>Retains only a review choice; previews are read from the current shared form on demand.</summary>
internal sealed class DesktopTransferCandidateViewModel : ObservableObject
{
    private bool _isSelected;
    private readonly Func<string> _preview;
    private readonly Func<string> _title;

    internal DesktopTransferCandidateViewModel(DefinitionTransferCandidate candidate, Func<string> preview, Func<string> title)
    {
        Id = candidate.Id;
        _isSelected = candidate.SelectedByDefault;
        _preview = preview;
        _title = title;
    }

    public int Id { get; }
    public string Title => _title();
    public string Preview => _preview();
    internal void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Preview));
    }
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

internal sealed record DesktopNextActionViewModel(string Title, string? Description, IRelayCommand ReviewCommand);
