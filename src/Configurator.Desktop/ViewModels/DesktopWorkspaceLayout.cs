namespace Configurator.Desktop.ViewModels;

using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Configurator.Presentation;

/// <summary>Coordinates workspace stages, responsive panes and their mutually exclusive diagnostics tabs.</summary>
internal abstract partial class DesktopWorkspaceLayout : ObservableObject
{
    public const double StartDockDefaultWidth = 310;
    public const double StartDockMinWidth = 240;
    public const double StartDockMaxWidth = 460;
    public const double EndDockDefaultWidth = 360;
    public const double EndDockMinWidth = 300;
    public const double EndDockMaxWidth = 620;
    public const double CenterCanvasMinWidth = 420;
    // Leave room for the stage menu, gutters, default section rail, and editor.
    private const double InlineStartRailMinimumWidth = 960;

    protected readonly FormWorkspaceViewModel _workspace;
    protected DefinitionFormModel? _form;
    private readonly DesktopSettingsNavigation _settings;
    private DesktopWorkspaceStage _stage;
    private ConfigureLayoutMode _layoutMode = ConfigureLayoutMode.SectionBySection;
    private double _viewportWidth = 1280;
    private bool _isWideViewport = true;
    private bool _isNarrowRailOpen;
    private double _startPaneWidth = StartDockDefaultWidth;
    private double _endPaneWidth = EndDockDefaultWidth;
    private DesktopEndDockTab? _activeEndDockTab;
    private bool _isDiscoveryOpen;
    private bool _isCommandPaletteOpen;
    protected bool _disposed;

    protected DesktopWorkspaceLayout(FormWorkspaceViewModel workspace)
    {
        _workspace = workspace;
        _settings = new DesktopSettingsNavigation(workspace, changing: OnPropertyChanging, changed: OnPropertyChanged);
    }

    public DesktopWorkspaceStage Stage
    {
        get => _stage;
        set
        {
            if (_disposed || value is DesktopWorkspaceStage.Configure or DesktopWorkspaceStage.Review && _form is null) return;
            if (!SetProperty(ref _stage, value)) return;
            if (value is DesktopWorkspaceStage.Open or DesktopWorkspaceStage.Review)
                _isNarrowRailOpen = false;
            OnPropertyChanged(nameof(IsOpen));
            OnPropertyChanged(nameof(IsConfigure));
            OnPropertyChanged(nameof(IsReview));
            OnPropertyChanged(nameof(IsSettings));
            OnPropertyChanged(nameof(IsSplitPaneOpen));
            OnPropertyChanged(nameof(IsOverlayPane));
            OnPropertyChanged(nameof(SplitPaneOpenLength));
            OnPropertyChanged(nameof(IsBoundedAllSections));
            OnPropertyChanged(nameof(ShowRailToggle));
            NotifyEndDockChanged();
        }
    }
    public bool IsWideViewport
    {
        get => _isWideViewport;
        set
        {
            if (_disposed || !SetProperty(ref _isWideViewport, value)) return;
            if (value) _isNarrowRailOpen = false;
            OnPropertyChanged(nameof(IsNarrowViewport));
            OnPropertyChanged(nameof(IsSplitPaneOpen));
            OnPropertyChanged(nameof(IsOverlayPane));
            OnPropertyChanged(nameof(SplitPaneOpenLength));
            OnPropertyChanged(nameof(ShowRailToggle));
            NotifyEndDockChanged();
        }
    }

    public void UpdateViewportWidth(double width)
    {
        if (_disposed || double.IsNaN(width) || width <= 0) return;
        _viewportWidth = width;
        IsWideViewport = width >= InlineStartRailMinimumWidth;
        NotifyEndDockChanged();
    }

    public bool IsNarrowViewport => !IsWideViewport;
    public bool IsNarrowRailOpen
    {
        get => _isNarrowRailOpen;
        set
        {
            if (_disposed || !SetProperty(ref _isNarrowRailOpen, value)) return;
            OnPropertyChanged(nameof(IsSplitPaneOpen));
            OnPropertyChanged(nameof(IsOverlayPane));
            OnPropertyChanged(nameof(SplitPaneOpenLength));
            NotifyEndDockChanged();
        }
    }
    public bool IsSplitPaneOpen => (IsConfigure || IsSettings) && (IsWideViewport || IsNarrowRailOpen);
    public bool IsWideRailOpen => IsWideViewport && (IsConfigure || IsSettings);
    public bool IsOverlayPane => !IsWideViewport || (!IsConfigure && !IsSettings);
    public double StartPaneWidth
    {
        get => _startPaneWidth;
        set
        {
            double clamped = Math.Clamp(value: value, min: StartDockMinWidth, max: StartDockMaxWidth);
            if (_disposed || Math.Abs(_startPaneWidth - clamped) < 0.1) return;
            _startPaneWidth = clamped;
            OnPropertyChanged(nameof(StartPaneWidth));
            OnPropertyChanged(nameof(SplitPaneOpenLength));
            NotifyEndDockChanged();
        }
    }
    public double SplitPaneOpenLength => IsSplitPaneOpen ? StartPaneWidth : 0;
    public bool ShowRailToggle => !IsWideViewport && (IsConfigure || IsSettings);

    public double EndPaneWidth
    {
        get => _endPaneWidth;
        set
        {
            double clamped = Math.Clamp(value: value, min: EndDockMinWidth, max: EndDockMaxWidth);
            if (_disposed || Math.Abs(_endPaneWidth - clamped) < 0.1) return;
            _endPaneWidth = clamped;
            OnPropertyChanged(nameof(EndPaneWidth));
            OnPropertyChanged(nameof(EndDockColumnWidth));
            NotifyEndDockChanged();
        }
    }

    public GridLength EndDockColumnWidth
    {
        get => IsInlineEndDockVisible ? new GridLength(_endPaneWidth, GridUnitType.Pixel) : GridLength.Auto;
        set
        {
            if (!_disposed && value.IsAbsolute)
                EndPaneWidth = value.Value;
        }
    }

    public DesktopEndDockTab? ActiveEndDockTab => _activeEndDockTab;

    public bool IsEndDockOpen => !_disposed && IsConfigure && _activeEndDockTab.HasValue;
    public bool IsOverlayEndDock =>
        !IsWideViewport ||
        (_viewportWidth - (IsSplitPaneOpen ? StartPaneWidth : 0) - EndPaneWidth < CenterCanvasMinWidth);
    public bool IsInlineEndDockVisible => IsEndDockOpen && !IsOverlayEndDock;
    public bool IsOverlayEndDockVisible => IsEndDockOpen && IsOverlayEndDock;
    public bool IsInspectorTabSelected => ActiveEndDockTab == DesktopEndDockTab.Inspector;
    public bool IsDocumentTabSelected => ActiveEndDockTab == DesktopEndDockTab.Document;
    public bool IsDiffTabSelected => ActiveEndDockTab == DesktopEndDockTab.Diff;
    public bool IsInspectorTabVisible => IsEndDockOpen && ActiveEndDockTab == DesktopEndDockTab.Inspector;
    public bool IsDocumentTabVisible => IsEndDockOpen && ActiveEndDockTab == DesktopEndDockTab.Document;
    public bool IsDiffTabVisible => IsEndDockOpen && ActiveEndDockTab == DesktopEndDockTab.Diff;
    public bool IsDocumentPaneVisible => IsDocumentTabVisible || IsDiffTabVisible;

    public void ResizeStartPane(double deltaPx, bool isRightToLeft = false)
    {
        double directional = isRightToLeft ? -deltaPx : deltaPx;
        StartPaneWidth += directional;
    }

    public void ResetStartPaneWidth() => StartPaneWidth = StartDockDefaultWidth;

    public void ResizeEndPane(double deltaPx, bool isRightToLeft = false)
    {
        double directional = isRightToLeft ? deltaPx : -deltaPx;
        EndPaneWidth += directional;
    }

    public void ResetEndPaneWidth() => EndPaneWidth = EndDockDefaultWidth;

    private void SelectDiagnostics(DesktopEndDockTab? tab)
    {
        if (_disposed || (tab.HasValue && _form is null) || _activeEndDockTab == tab) return;
        if (tab.HasValue) Stage = DesktopWorkspaceStage.Configure;
        _activeEndDockTab = tab;
        if (tab.HasValue)
        {
            IsDiscoveryOpen = false;
            IsCommandPaletteOpen = false;
        }
        NotifyEndDockChanged();
    }

    public void SelectInspectorTab() => SelectDiagnostics(DesktopEndDockTab.Inspector);
    public void SelectDocumentTab() => SelectDiagnostics(DesktopEndDockTab.Document);
    public void SelectDiffTab() => SelectDiagnostics(DesktopEndDockTab.Diff);
    public void CloseDiagnostics() => SelectDiagnostics(null);

    protected void NotifyEndDockChanged()
    {
        OnPropertyChanged(nameof(IsWideRailOpen));
        OnPropertyChanged(nameof(ActiveEndDockTab));
        OnPropertyChanged(nameof(IsEndDockOpen));
        OnPropertyChanged(nameof(IsOverlayEndDock));
        OnPropertyChanged(nameof(IsInlineEndDockVisible));
        OnPropertyChanged(nameof(IsOverlayEndDockVisible));
        OnPropertyChanged(nameof(EndDockColumnWidth));
        OnPropertyChanged(nameof(IsInspectorTabSelected));
        OnPropertyChanged(nameof(IsDocumentTabSelected));
        OnPropertyChanged(nameof(IsInspectorTabVisible));
        OnPropertyChanged(nameof(IsDocumentTabVisible));
        OnPropertyChanged(nameof(IsDiffTabVisible));
        OnPropertyChanged(nameof(IsDiffTabSelected));
        OnPropertyChanged(nameof(IsDocumentPaneVisible));
        OnPropertyChanged(nameof(IsDocumentOpen));
    }
    public bool IsDiscoveryOpen
    {
        get => _isDiscoveryOpen;
        internal set
        {
            if (_disposed || !SetProperty(ref _isDiscoveryOpen, value)) return;
            OnPropertyChanged(nameof(HasDiscoveryCommands));
        }
    }
    public bool IsOpen => Stage == DesktopWorkspaceStage.Open;
    public bool IsConfigure => Stage == DesktopWorkspaceStage.Configure;
    public bool IsReview => Stage == DesktopWorkspaceStage.Review;
    public bool IsSettings => Stage == DesktopWorkspaceStage.Settings;
    public bool HasWorkspace => _form is not null;
    public IReadOnlyList<DesktopSettingsSection> SettingsSections => _settings.SettingsSections;
    public DesktopSettingsSection? SelectedSettingsSection
    {
        get => _settings.SelectedSettingsSection;
        set { if (!_disposed) _settings.SelectedSettingsSection = value; }
    }
    public bool IsAppearanceSettings => _settings.IsAppearanceSettings;
    public bool IsLanguageSettings => _settings.IsLanguageSettings;
    public bool IsKeyboardSettings => _settings.IsKeyboardSettings;
    public bool IsPrivacySettings => _settings.IsPrivacySettings;
    public ConfigureLayoutMode LayoutMode
    {
        get => _layoutMode;
        set
        {
            if (_disposed || !Enum.IsDefined(value) || !SetProperty(ref _layoutMode, value)) return;
            OnPropertyChanged(nameof(IsSectionBySectionMode));
            OnPropertyChanged(nameof(IsAllSectionsMode));
            OnPropertyChanged(nameof(IsBoundedAllSections));
            _form?.SetConfigureLayoutMode(value);
        }
    }

    public bool IsDocumentOpen
    {
        get => _activeEndDockTab is DesktopEndDockTab.Document or DesktopEndDockTab.Diff;
        set
        {
            if (value) SelectDocumentTab();
            else if (IsDocumentOpen) CloseDiagnostics();
        }
    }


    public bool IsSectionBySectionMode => LayoutMode == ConfigureLayoutMode.SectionBySection;
    public bool IsAllSectionsMode => LayoutMode == ConfigureLayoutMode.AllSections;
    public bool IsBoundedAllSections => IsConfigure && LayoutMode == ConfigureLayoutMode.AllSections;
    public bool IsCommandPaletteOpen
    {
        get => _isCommandPaletteOpen;
        set
        {
            if (_disposed || !SetProperty(ref _isCommandPaletteOpen, value)) return;
            if (value) IsDiscoveryOpen = true;
            OnPropertyChanged(nameof(HasDiscoveryCommands));
        }
    }
    public abstract bool HasDiscoveryCommands { get; }
    [RelayCommand] private void Open() => Stage = DesktopWorkspaceStage.Open;
    [RelayCommand] private void Configure() => Stage = DesktopWorkspaceStage.Configure;
    [RelayCommand] private void Review() => Stage = DesktopWorkspaceStage.Review;
    [RelayCommand] private void Settings() => Stage = DesktopWorkspaceStage.Settings;
    [RelayCommand] private void ToggleNarrowRail() { if (!IsWideViewport) IsNarrowRailOpen = !IsNarrowRailOpen; }
    [RelayCommand] private void SelectSectionBySectionMode() { IsDocumentOpen = false; LayoutMode = ConfigureLayoutMode.SectionBySection; }
    [RelayCommand] private void SelectAllSectionsMode() { IsDocumentOpen = false; LayoutMode = ConfigureLayoutMode.AllSections; }
    [RelayCommand] private void SelectDocumentMode() => IsDocumentOpen = !IsDocumentOpen;
    [RelayCommand] private void CloseDocumentDrawer() => IsDocumentOpen = false;
    [RelayCommand] private void ToggleCommandPalette() => IsCommandPaletteOpen = !IsCommandPaletteOpen;
    [RelayCommand] private void CloseCommandPalette() { IsCommandPaletteOpen = false; IsDiscoveryOpen = false; }
    [RelayCommand]
    public void OpenDiscovery(bool withCommandPalette = true)
    {
        if (_disposed || _form is null) return;
        Stage = DesktopWorkspaceStage.Configure;
        IsDocumentOpen = false;
        if (withCommandPalette) IsCommandPaletteOpen = true;
        IsDiscoveryOpen = true;
    }
    protected void RefreshSettingsSections() => _settings.Refresh();
    protected void ClearSettings() => _settings.Clear();

    protected void ResetLayout()
    {
        _layoutMode = ConfigureLayoutMode.SectionBySection;
        _activeEndDockTab = null;
        _isCommandPaletteOpen = false;
        _isDiscoveryOpen = false;
    }
}
