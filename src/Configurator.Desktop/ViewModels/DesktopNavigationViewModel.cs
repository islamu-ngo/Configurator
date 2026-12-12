namespace Configurator.Desktop.ViewModels;

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.Input;
using Configurator.Core.Definitions;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Presentation;

/// <summary>Selected diagnostics surface.</summary>
internal enum DesktopEndDockTab
{
    Inspector = 0,
    Document = 1,
    Diff = 2
}

/// <summary>Single actionable error/required entry displayed inside the inline Desktop ErrorSummary banner.</summary>
internal sealed record DesktopErrorSummaryItem(
    string Title,
    string Description,
    DefinitionDiagnostic Diagnostic,
    IRelayCommand NavigateCommand);

/// <summary>Owns view selection only. The workspace retains every answer, draft and editor lifetime.</summary>
internal sealed partial class DesktopNavigationViewModel : DesktopWorkspaceLayout, IDisposable
{
    public const int RootPageSize = 50;
    private DesktopSectionViewModel[] _sections = [];
    private DesktopSectionViewModel? _selectedSection;
    private readonly DesktopFieldPages _pages = new();
    private bool _refreshing;
    private int _pageIndex;
    private readonly DesktopSectionProjection _projection;
    private readonly DesktopWizard _wizard;
    private readonly DesktopDiscovery _discovery;

    internal bool IsDisposed => _disposed;
    internal DefinitionFormModel? ActiveForm => _form;
    internal void Changed(string name) => OnPropertyChanged(name);
    internal bool Change<T>(ref T field, T value, [CallerMemberName] string? propertyName = null) =>
        SetProperty(ref field, value, propertyName);

    public event Action<FieldViewModel>? AllSectionsScrollRequested;

    public DesktopNavigationViewModel(FormWorkspaceViewModel workspace)
        : base(workspace)
    {
        _projection = new DesktopSectionProjection(workspace, () => _form);
        _wizard = new DesktopWizard(this, workspace);
        _discovery = new DesktopDiscovery(this, workspace);
        workspace.PropertyChanged += WorkspaceChanged;
        workspace.EditorFocusRequested += Reveal;
        workspace.TransferReviewRequested += ShowTransferReview;
        workspace.ValidationCompleted += _wizard.OnWorkspaceValidationCompleted;
        Refresh();
    }

    public bool HasErrorSummary => _wizard.HasErrorSummary;
    public IReadOnlyList<DesktopErrorSummaryItem> ErrorSummaryItems => _wizard.ErrorSummaryItems;
    public string ErrorSummaryHeading => _wizard.ErrorSummaryHeading;
    public string CompactProgressText => ProgressSummary is { } summary
        ? $"{summary.ReadyRequired}/{summary.TotalRequired} {(_workspace.Strings.Read("Required"))} · {summary.MissingRequired + summary.InvalidCount}"
        : string.Empty;
    public IReadOnlyList<DesktopSectionViewModel> Sections => _sections;
    private int _sectionFilterIndex;
    public int SectionFilterIndex
    {
        get => _sectionFilterIndex;
        set
        {
            if (value is < 0 or > 2 || !SetProperty(ref _sectionFilterIndex, value)) return;
            NotifySectionFilter();
        }
    }

    public IReadOnlyList<DesktopSectionViewModel> FilteredSections => SectionFilterIndex == 0
        ? _sections
        : Array.AsReadOnly(_sections.Where(section =>
            ReferenceEquals(objA: section, objB: _selectedSection) || MatchesSectionFilter(section)).ToArray());

    public bool SelectedSectionOutsideFilter => _selectedSection is { } section && !MatchesSectionFilter(section);

    private bool MatchesSectionFilter(DesktopSectionViewModel section) => SectionFilterIndex switch
    {
        1 => section.Progress.Required > 0,
        2 => section.IsChanged,
        _ => true
    };

    private void NotifySectionFilter()
    {
        OnPropertyChanged(nameof(FilteredSections));
        OnPropertyChanged(nameof(SelectedSectionOutsideFilter));
    }
    public DesktopSectionViewModel? SelectedSection
    {
        get => _selectedSection;
        set
        {
            if (_disposed || value is null || !_sections.Contains(value) ||
                !SetProperty(ref _selectedSection, value)) return;
            _pageIndex = 0;
            if (_refreshing) return;
            _form?.RecordSectionOpened(value.Id);
            if (IsAllSectionsMode && value.Fields.Count > 0)
                AllSectionsScrollRequested?.Invoke(value.Fields[0]);
            OnPropertyChanged(nameof(HasSectionGroups));
            OnPropertyChanged(nameof(WizardNavigation));
            RefreshPage();
            NotifyWizardCommands();
        }
    }
    public bool HasSectionGroups => SelectedSection?.HasGroups == true;
    public ReadOnlyObservableCollection<FieldViewModel> VisibleFields => _pages.VisibleFields;
    public ReadOnlyObservableCollection<FieldViewModel> UngroupedFields => _pages.UngroupedFields;
    public ReadOnlyObservableCollection<FieldViewModel> AllSectionsFields => _pages.AllSectionsFields;
    public bool HasUngroupedFields => HasSectionGroups && UngroupedFields.Count > 0;
    public DefinitionFormProgress? Progress => _form?.Projection.Progress;
    public WorkspaceProgressSummary? ProgressSummary => _form?.Projection.ProgressSummary;
    public WorkspaceNavigationProjection? WizardNavigation => _form?.Projection.Navigation;
    public bool IsWizardMode => WizardNavigation?.IsWizardNavigation == true;
    public int PageNumber => _pageIndex + 1;
    public int PageCount => Math.Max(val1: 1, val2: ((SelectedSection?.Fields.Count ?? 0) + RootPageSize - 1) / RootPageSize);
    public bool HasPages => PageCount > 1;
    public bool CanPreviousPage => !_disposed && _pageIndex > 0;
    public bool CanNextPage => !_disposed && PageNumber < PageCount;

    public string SearchText { get => _discovery.SearchText; set => _discovery.SearchText = value; }
    public bool IncludeInactive { get => _discovery.IncludeInactive; set => _discovery.IncludeInactive = value; }
    public DefinitionDiscoveryFilter DiscoveryFilter { get => _discovery.DiscoveryFilter; set => _discovery.DiscoveryFilter = value; }
    public DefinitionDiscoveryMatch? SelectedDiscoveryResult
    {
        get => _discovery.SelectedDiscoveryResult;
        set => _discovery.SelectedDiscoveryResult = value;
    }
    public bool IsDiscoveryFilterAll => _discovery.IsDiscoveryFilterAll;
    public bool IsDiscoveryFilterInvalid => _discovery.IsDiscoveryFilterInvalid;
    public bool IsDiscoveryFilterMissing => _discovery.IsDiscoveryFilterMissing;
    public bool IsDiscoveryFilterModified => _discovery.IsDiscoveryFilterModified;
    public bool IsDiscoveryFilterDeferred => _discovery.IsDiscoveryFilterDeferred;
    public IReadOnlyList<WorkspaceCommandDescriptor> DiscoveryCommands => _discovery.DiscoveryCommands;
    public override bool HasDiscoveryCommands => _discovery.HasDiscoveryCommands;
    public IReadOnlyList<DefinitionDiscoveryMatch> DiscoveryResults => _discovery.DiscoveryResults;
    public int DiscoveryTotal => _discovery.DiscoveryTotal;
    public int DiscoveryPageNumber => _discovery.DiscoveryPageNumber;
    public int DiscoveryPageCount => _discovery.DiscoveryPageCount;
    public bool HasDiscoveryQuery => _discovery.HasDiscoveryQuery;
    public bool HasDiscoveryPages => _discovery.HasDiscoveryPages;
    public bool CanPreviousDiscoveryPage => _discovery.CanPreviousDiscoveryPage;
    public bool CanNextDiscoveryPage => _discovery.CanNextDiscoveryPage;
    public string DiscoveryGuidance => _discovery.DiscoveryGuidance;

    [RelayCommand] private void SetDiscoveryFilter(DefinitionDiscoveryFilter filter) => DiscoveryFilter = filter;
    public bool FocusInSectionBySection(DefinitionPath path) => _wizard.FocusInSectionBySection(path);
    public bool FocusCorrection(string fieldId, DefinitionCorrectionLocation location) => _wizard.FocusCorrection(fieldId, location);

    [RelayCommand(CanExecute = nameof(CanMoveBackWizardStep))]
    private void PreviousStep() => _wizard.SelectSectionById(WizardNavigation?.PreviousStepSectionId);
    [RelayCommand(CanExecute = nameof(CanAdvanceWizardStep))]
    private void NextStep() => _wizard.SelectSectionById(WizardNavigation?.NextStepSectionId);
    [RelayCommand(CanExecute = nameof(CanJumpNextError))]
    private void JumpNextError() => _wizard.FocusActionableTarget(errorsOnly: true);
    [RelayCommand(CanExecute = nameof(CanJumpNextRequired))]
    private void JumpNextRequired() => _wizard.FocusActionableTarget(errorsOnly: false);
    [RelayCommand(CanExecute = nameof(CanJumpNextUnvisited))]
    private void JumpNextUnvisited() => _wizard.JumpNextUnvisited();

    private bool CanMoveBackWizardStep() => !_disposed && WizardNavigation?.CanMoveBackWizardStep == true;
    private bool CanAdvanceWizardStep() => !_disposed && WizardNavigation?.CanAdvanceWizardStep == true;
    private bool CanJumpNextError() => !_disposed && (!string.IsNullOrEmpty(WizardNavigation?.NextErrorSectionId) || _form?.ResolveNextErrorTarget(SelectedSection?.Id) is not null);
    private bool CanJumpNextRequired() => !_disposed && (!string.IsNullOrEmpty(WizardNavigation?.NextRequiredSectionId) || _form?.ResolveNextActionableTarget(SelectedSection?.Id) is not null);
    private bool CanJumpNextUnvisited() => !_disposed && !string.IsNullOrEmpty(WizardNavigation?.NextUnvisitedSectionId);

    private void NotifyWizardCommands()
    {
        PreviousStepCommand.NotifyCanExecuteChanged();
        NextStepCommand.NotifyCanExecuteChanged();
        JumpNextErrorCommand.NotifyCanExecuteChanged();
        JumpNextRequiredCommand.NotifyCanExecuteChanged();
        JumpNextUnvisitedCommand.NotifyCanExecuteChanged();
    }
    [RelayCommand(CanExecute = nameof(CanPreviousPage))]
    private void PreviousPage() { _pageIndex--; RefreshPage(); }
    [RelayCommand(CanExecute = nameof(CanNextPage))]
    private void NextPage() { _pageIndex++; RefreshPage(); }
    [RelayCommand(CanExecute = nameof(CanPreviousDiscoveryPage))]
    private void PreviousDiscoveryPage() => _discovery.PreviousDiscoveryPage();
    [RelayCommand(CanExecute = nameof(CanNextDiscoveryPage))]
    private void NextDiscoveryPage() => _discovery.NextDiscoveryPage();

    private void WorkspaceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(FormWorkspaceViewModel.Form) or nameof(FormWorkspaceViewModel.Strings))
            Refresh();
    }

    private void Refresh()
    {
        if (_disposed || _refreshing) return;
        _refreshing = true;
        try
        {
            bool replaced = !ReferenceEquals(objA: _form, objB: _workspace.Form);
            _form = _workspace.Form;
            string? selectedId = replaced ? null : _selectedSection?.Id;
            DesktopSectionViewModel[] sections = _projection.Build(_form, replaced ? [] : _sections);
            bool sectionsChanged = !_sections.SequenceEqual(sections);
            if (sectionsChanged) _sections = sections;
            _selectedSection = _sections.FirstOrDefault(section => section.Id == selectedId) ??
                (_sections.Length == 0 ? null : _sections[0]);
            if (replaced) ResetForReplacement();
            _discovery.SynchronizeQuery();
            NotifyProjectionChanged(sectionsChanged);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void ResetForReplacement()
    {
        _pageIndex = 0;
        ResetLayout();
        _wizard.Reset();
        _discovery.Reset();
        OnPropertyChanged(nameof(IsCommandPaletteOpen));
        OnPropertyChanged(nameof(IsDiscoveryOpen));
        OnPropertyChanged(nameof(HasDiscoveryCommands));
        OnPropertyChanged(nameof(LayoutMode));
        NotifyEndDockChanged();
        OnPropertyChanged(nameof(IsSectionBySectionMode));
        OnPropertyChanged(nameof(IsAllSectionsMode));
        OnPropertyChanged(nameof(IsBoundedAllSections));
        Stage = _form is null ? DesktopWorkspaceStage.Open : DesktopWorkspaceStage.Configure;
        if (_form is not null && _selectedSection is not null)
            _form.RecordSectionOpened(_selectedSection.Id);
    }

    private void NotifyProjectionChanged(bool sectionsChanged)
    {
        if (sectionsChanged) OnPropertyChanged(nameof(Sections));
        NotifySectionFilter();
        RefreshSettingsSections();
        OnPropertyChanged(nameof(SelectedSection));
        OnPropertyChanged(nameof(HasSectionGroups));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(ProgressSummary));
        OnPropertyChanged(nameof(CompactProgressText));
        OnPropertyChanged(nameof(WizardNavigation));
        OnPropertyChanged(nameof(IsWizardMode));
        OnPropertyChanged(nameof(HasWorkspace));
        OnPropertyChanged(nameof(IsBoundedAllSections));
        OnPropertyChanged(nameof(IsSplitPaneOpen));
        OnPropertyChanged(nameof(IsOverlayPane));
        OnPropertyChanged(nameof(SplitPaneOpenLength));
        OnPropertyChanged(nameof(ShowRailToggle));
        NotifyEndDockChanged();
        RefreshPage();
        _pages.RefreshAllSections(_sections);
        _wizard.RefreshErrorSummary();
        _discovery.RefreshDiscovery();
        NotifyWizardCommands();
    }

    private void RefreshPage()
    {
        _pageIndex = Math.Clamp(value: _pageIndex, min: 0, max: PageCount - 1);
        _pages.SynchronizePage(SelectedSection, pageIndex: _pageIndex, pageSize: RootPageSize);
        foreach (string property in new[] { nameof(PageNumber), nameof(PageCount), nameof(HasPages),
            nameof(CanPreviousPage), nameof(CanNextPage), nameof(HasUngroupedFields) }) OnPropertyChanged(property);
        PreviousPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
    }

    private void ShowTransferReview()
    {
        IsDocumentOpen = false;
        LayoutMode = ConfigureLayoutMode.SectionBySection;
        Stage = DesktopWorkspaceStage.Configure;
    }

    internal void Reveal(FieldViewModel field)
    {
        FieldViewModel root = field.RootEditor;
        DesktopSectionViewModel? section = _sections.FirstOrDefault(item => item.Fields.Contains(root));
        if (section is null) return;
        Stage = DesktopWorkspaceStage.Configure;
        IsDocumentOpen = false;
        if (!MatchesSectionFilter(section))
            SectionFilterIndex = 0;
        SelectedSection = section;
        _pageIndex = section.Fields.ToList().IndexOf(root) / RootPageSize;
        RefreshPage();
        if (IsAllSectionsMode)
            AllSectionsScrollRequested?.Invoke(root);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _workspace.PropertyChanged -= WorkspaceChanged;
        _workspace.EditorFocusRequested -= Reveal;
        _workspace.TransferReviewRequested -= ShowTransferReview;
        _workspace.ValidationCompleted -= _wizard.OnWorkspaceValidationCompleted;
        _form = null;
        _sections = [];
        _pages.Clear();
        _wizard.Clear();
        _selectedSection = null;
        ClearSettings();
        _discovery.Clear();
    }
}
