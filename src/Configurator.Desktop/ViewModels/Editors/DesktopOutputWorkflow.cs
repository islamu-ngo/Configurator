namespace Configurator.Desktop.ViewModels.Editors;

using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Core.Definitions;
using Configurator.Desktop.Messages;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Items;
using Configurator.Presentation;

/// <summary>Projects output choices and limits transfer previews and commands to the active review.</summary>
internal abstract partial class DesktopOutputWorkflow : ObservableObject
{
    protected readonly IMessenger _messenger;
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;
    protected DefinitionFormModel? _form;
    private IReadOnlyList<ConfigurationContextChoice> _configurationChoices = [];
    protected bool _disposed;
    private ExperienceChoiceViewModel[] _outputTasks = [];
    private DefinitionTransitionTransferPlan? _transferReview;
    private DesktopTransferCandidateViewModel[] _transferCandidates = [];
    private string _transferStatus = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ValidateCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyTransferCommand))]
    [NotifyCanExecuteChangedFor(nameof(SwitchWithoutCopyCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelTransferCommand))]
    private bool _isBusy;

    protected DesktopOutputWorkflow(IMessenger messenger)
    {
        _messenger = messenger;
        ApplyTransferCommand = new RelayCommand(() => ApplyTransfer(null), static () => false);
        SwitchWithoutCopyCommand = new RelayCommand(() => ApplyTransfer(null, withoutCopy: true), static () => false);
        CancelTransferCommand = new RelayCommand(() => CancelTransfer(null), static () => false);
    }

    public abstract IRelayCommand ValidateCommand { get; }
    public abstract FieldViewModel? FirstVisible { get; }
    public DefinitionFormModel? Form => _form;
    public bool HasChanges => _form?.HasWorkspaceChanges == true;
    internal event Action? TransferReviewRequested;
    public IReadOnlyList<ExperienceChoiceViewModel> OutputTasks => _outputTasks;
    public bool HasOutputTasks => OutputTasks.Count > 1;
    public ExperienceChoiceViewModel? OutputTask
    {
        get
        {
            if (Form?.Definition.Presentation?.OutputSelector is not { } selector) return null;
            Form.Validate().TryGetEffectiveValue(selector.Location, out var selected);
            return selected.ValueKind == System.Text.Json.JsonValueKind.String
                ? OutputTasks.FirstOrDefault(task => task.Id == selected.GetString()) : null;
        }
        set
        {
            if (!_disposed && !IsBusy && value is not null && OutputTasks.Contains(value) && value != OutputTask)
                ReviewOutputTask(value.Id);
        }
    }
    public IReadOnlyList<DesktopNextActionViewModel> ProposedNextActions
    {
        get
        {
            if (Form is not { } form) return [];
            long revision = form.InputRevision;
            return form.OutputWorkflow.ProposedNextActions.Select(action =>
                new DesktopNextActionViewModel(Title: action.Title, Description: action.Description, new RelayCommand(() =>
                {
                    if (ReferenceEquals(objA: Form, objB: form) && form.InputRevision == revision &&
                        form.OutputWorkflow.ProposedNextActions.Any(current => current.TargetOption == action.TargetOption))
                        ReviewOutputTask(action.TargetOption);
                }))).ToArray();
        }
    }
    public bool HasNextActions => ProposedNextActions.Count > 0;
    public string OutputStatus => string.Join("\n", Form?.OutputWorkflow.Tasks.Select(task =>
        (OutputTasks.FirstOrDefault(choice => choice.Id == task.Option)?.Title ?? string.Empty) + ": " +
        PresentationStrings.OutputStatus(task, Form.Locale)) ?? []);
    public bool HasTransferReview => _transferReview is not null;
    public IReadOnlyList<DesktopTransferCandidateViewModel> TransferCandidates => _transferCandidates;
    public string TransferStatus => _transferStatus;
    public string TransferApplyLabel => PresentationStrings.Get(
        key: _transferReview?.TargetOption is null ? "TransferApply" : "TransferApplyAndSwitch", locale: Form?.Locale ?? "en");
    public bool CanSwitchWithoutCopy => _transferReview?.TargetOption is not null;
    public IRelayCommand ApplyTransferCommand { get; private set; }
    public IRelayCommand SwitchWithoutCopyCommand { get; private set; }
    public IRelayCommand CancelTransferCommand { get; private set; }

    private void ReviewOutputTask(string? option)
    {
        if (_disposed || IsBusy || Form is null || option is null) return;
        DefinitionTransitionTransferPlan review = Form.ReviewOutputTransition(option);
        BeginTransfer(review);
        if (TransferCandidates.Count == 0) ApplyTransfer(review, withoutCopy: true);
        OnPropertyChanged(nameof(OutputTask));
    }

    protected void ReviewSuggestion(DefinitionPath path)
    {
        if (_disposed || IsBusy || Form is null) return;
        BeginTransfer(Form.ReviewSuggestion(path));
    }

    private void BeginTransfer(DefinitionTransitionTransferPlan review)
    {
        _transferReview = review;
        _transferStatus = string.Empty;
        ApplyTransferCommand = new RelayCommand(() => ApplyTransfer(review), () => !IsBusy && OwnsTransfer(review));
        SwitchWithoutCopyCommand = new RelayCommand(() => ApplyTransfer(review, withoutCopy: true),
            () => !IsBusy && review.TargetOption is not null && OwnsTransfer(review));
        CancelTransferCommand = new RelayCommand(() => CancelTransfer(review), () => OwnsTransfer(review));
        _transferCandidates = review.Candidates.Select(candidate =>
            new DesktopTransferCandidateViewModel(candidate, preview: () => Preview(review, candidate),
                title: () => Title(review, candidate))).ToArray();
        NotifyTransfer();
        if (_transferCandidates.Length > 0 && OwnsTransfer(review))
        {
            TransferReviewRequested?.Invoke();
            _messenger.Send(new FocusRequestedMessage("TransferApply"));
        }
    }

    private string Preview(DefinitionTransitionTransferPlan review, DefinitionTransferCandidate candidate)
    {
        if (_transferReview != review || Form is not { } form) return string.Empty;
        if (candidate.RequiresMasking) return PresentationStrings.Get(key: "TransferMasked", locale: form.Locale);
        return form.ReadTransferPreview(review, candidate.Id)?.ToString()
            ?? PresentationStrings.Get(key: "TransferUnavailable", locale: form.Locale);
    }

    private string Title(DefinitionTransitionTransferPlan review, DefinitionTransferCandidate candidate)
    {
        if (_transferReview != review || Form is not { } form) return string.Empty;
        string? sourceTitle = candidate.Source is { } source ? form.GetEditorPresentation(source)?.DisplayLabel : null;
        string targetTitle = form.GetEditorPresentation(candidate.Target)?.DisplayLabel ?? candidate.TargetTitle;
        string overwrite = candidate.DestinationProvided
            ? " — " + PresentationStrings.Get(key: "TransferOverwrite", locale: form.Locale) : string.Empty;
        return (sourceTitle ?? candidate.SourceTitle) + " → " + targetTitle + overwrite;
    }

    private bool OwnsTransfer(DefinitionTransitionTransferPlan? review) =>
        !_disposed && Form is not null && review is not null && ReferenceEquals(objA: review, objB: _transferReview);

    private void ApplyTransfer(DefinitionTransitionTransferPlan? review, bool withoutCopy = false)
    {
        if (review is null || !OwnsTransfer(review) || IsBusy || Form is not { } owner) return;
        int[] selected = withoutCopy ? [] : TransferCandidates.Where(candidate => candidate.IsSelected).Select(candidate => candidate.Id).ToArray();
        _transferReview = null;
        _transferCandidates = [];
        DefinitionTransferResult result = owner.ApplyTransfer(review, selected);
        CompleteTransfer(owner, result);
    }

    private void CompleteTransfer(DefinitionFormModel owner, DefinitionTransferResult result)
    {
        // Applying can synchronously open another review. Never overwrite that review's status.
        if (_disposed || !ReferenceEquals(objA: owner, objB: Form) || HasTransferReview) return;
        _transferStatus = result.Succeeded ? string.Empty : PresentationStrings.Get(key: "TransferStale", locale: owner.Locale);
        NotifyTransfer();
        if (result.Succeeded && owner.InputRevision == result.InputRevision) FirstVisible?.RequestFocus();
    }

    private void CancelTransfer(DefinitionTransitionTransferPlan? review)
    {
        if (OwnsTransfer(review)) ClearTransfer();
    }

    protected void ClearTransfer()
    {
        _transferReview = null;
        _transferCandidates = [];
        _transferStatus = string.Empty;
        NotifyTransfer();
        OnPropertyChanged(nameof(OutputTask));
    }

    protected void RetireTransfer()
    {
        if (_transferReview is null) return;
        _transferReview = null;
        _transferCandidates = [];
        _transferStatus = PresentationStrings.Get(key: "TransferStale", locale: Form?.Locale ?? "en");
        NotifyTransfer();
    }

    private void NotifyTransfer()
    {
        OnPropertyChanged(nameof(ApplyTransferCommand));
        OnPropertyChanged(nameof(SwitchWithoutCopyCommand));
        OnPropertyChanged(nameof(CancelTransferCommand));
        ApplyTransferCommand.NotifyCanExecuteChanged();
        SwitchWithoutCopyCommand.NotifyCanExecuteChanged();
        CancelTransferCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(HasTransferReview));
        OnPropertyChanged(nameof(TransferCandidates));
        OnPropertyChanged(nameof(TransferApplyLabel));
        OnPropertyChanged(nameof(CanSwitchWithoutCopy));
        OnPropertyChanged(nameof(TransferStatus));
    }

    protected void WorkflowChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DefinitionFormModel.OutputWorkflow))
            RunOnUiContext(NotifyOutputWorkflow);
    }

    private void NotifyOutputWorkflow()
    {
        OnPropertyChanged(nameof(OutputTask));
        OnPropertyChanged(nameof(OutputStatus));
        OnPropertyChanged(nameof(ProposedNextActions));
        OnPropertyChanged(nameof(HasNextActions));
    }

    public IReadOnlyList<ConfigurationContextChoice> ConfigurationChoices => _configurationChoices;
    public bool HasConfigurationContext => Form?.ConfigurationContext is not null;
    public ConfigurationContextChoice? SelectedConfigurationContext
    {
        get => ConfigurationChoices.FirstOrDefault(choice =>
            choice.RecipeId == Form?.ConfigurationContext?.RecipeId && choice.ScopeId == Form?.ConfigurationContext?.ScopeId);
        set
        {
            if (_disposed || value is null || value == SelectedConfigurationContext) return;
            if (!ConfigurationChoices.Contains(value) || Form?.SelectConfigurationContext(recipeId: value.RecipeId, scopeId: value.ScopeId) != true)
                OnPropertyChanged(nameof(SelectedConfigurationContext));
        }
    }

    internal void RunOnUiContext(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (_disposed) return;
        if (_uiContext is null || ReferenceEquals(objA: SynchronizationContext.Current, objB: _uiContext))
            action();
        else
            _uiContext.Post(_ => { if (!_disposed) action(); }, null);
    }

    protected void ReplaceOutputTasks(DefinitionFormModel? form)
    {
        _outputTasks = form?.Definition.Presentation?.OutputSelector?.Options.Select(option =>
            new ExperienceChoiceViewModel(id: option.Value, title: option.Title)).ToArray() ?? [];
        OnPropertyChanged(nameof(OutputTasks));
        OnPropertyChanged(nameof(HasOutputTasks));
    }

    protected void RefreshOutputTasks()
    {
        if (Form?.Definition.Presentation?.OutputSelector is { } selector)
            for (int index = 0; index < selector.Options.Count; index++)
                _outputTasks[index].RefreshTitle(Form.LocalizedText(
                    DefinitionPath.Parse($"/presentation/outputSelector/options/{index}/title"), selector.Options[index].Title)
                    ?? selector.Options[index].Title);
        NotifyOutputWorkflow();
    }

    protected void RefreshConfigurationChoices()
    {
        ConfigurationContextChoice[] choices = Form?.ConfigurationRecipes.SelectMany((recipe, recipeIndex) =>
            recipe.Scopes.Select((scope, scopeIndex) => new ConfigurationContextChoice(RecipeId: recipe.Id, ScopeId: scope.Id,
                Title: Form.LocalizedText(DefinitionPath.Parse($"/deployment/recipes/{recipeIndex}/title"), recipe.Title) + " · " +
                Form.LocalizedText(DefinitionPath.Parse($"/deployment/recipes/{recipeIndex}/scopes/{scopeIndex}/title"), scope.Title))))
            .ToArray() ?? [];
        if (!_configurationChoices.SequenceEqual(choices))
        {
            _configurationChoices = Array.AsReadOnly(choices);
            OnPropertyChanged(nameof(ConfigurationChoices));
        }
        OnPropertyChanged(nameof(HasConfigurationContext));
        OnPropertyChanged(nameof(SelectedConfigurationContext));
    }
}
