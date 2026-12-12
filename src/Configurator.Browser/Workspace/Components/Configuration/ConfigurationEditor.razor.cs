namespace Configurator.Browser.Components.Configuration;

using System.Globalization;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Browser.Resources;
using Configurator.Browser.Services;
using Configurator.Browser.Services.Accessibility;
using Configurator.Browser.Services.Docking;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

public partial class ConfigurationEditor : IBrowserPendingChanges
{
    [Inject] private IJSRuntime Javascript { get; set; } = null!;
    [Inject] private MudBlazor.IDialogService Dialogs { get; set; } = null!;
    [Inject] private MudBlazor.ISnackbar Snackbar { get; set; } = null!;
    [Inject] private BrowserOfflinePolicy Offline { get; set; } = null!;
    [Inject] private BrowserDefinitionRegistry Registry { get; set; } = null!;
    [Inject] private IServiceProvider Services { get; set; } = null!;
    [Inject] private AppearanceThemeService Appearance { get; set; } = null!;
    [Inject] private DockLayoutState DockLayoutState { get; set; } = null!;
    [Inject] private AccessibilityFocusService AccessibilityFocus { get; set; } = null!;

    [Parameter, EditorRequired] public Definition Definition { get; set; } = null!;
    [Parameter] public string? InitialLocale { get; set; }
    [Parameter] public string? InitialEntry { get; set; }
    [Parameter] public string? InitialMode { get; set; }
    [Parameter] public RenderFragment? SourceDetails { get; set; }

    private readonly DeploymentSelection _deployment;
    private readonly FileImport _imports;
    private readonly ProfileVault _profiles;
    private readonly FilePublication _exports;
    private readonly UtilityPanels _utilities;
    private readonly TransitionReview _transfers;
    private readonly WorkspaceStartup _startupFlow;
    private readonly StageNavigation _stages;
    private readonly FormChanges _formChanges;
    private readonly WorkspaceCommands _commands;
    private readonly WorkspaceFocus _focus;
    private readonly WorkspaceLifetime _lifetime;
    private readonly EditorLayout _layout;

    private Task<IJSObjectReference>? _comparisonRendering;
    private Definition? _pinned;
    private readonly ConfigurationFormLifetime _formLifetime = new();
    private StartupRequest? _startup;
    private ElementReference _startupControl;
    private string _initialMode = "fresh";
    private readonly PresentationSession _session = new(new WeakReferenceMessenger());
    private readonly List<PreparedArtifact> _prepared = [];
    private BrowserArtifactBundleExport? _bundleExport;
    private readonly List<string> _diagnostics = [];
    private WorkspaceStage _activeWorkflowStage = WorkspaceStage.Configure;
    private long _viewGeneration;
    private int _requiredCount;
    private ElementReference _outputControl;
    private ConfigurationConfigurePanel? _configurePanel;
    private ConfigurationReviewPanel? _reviewPanel;
    private ConfigurationFilesPanel? _filesPanel;
    private ConfigurationDeveloper? _developerPanel;
    private bool _compactShowMatchesOnly;
    private bool _hadPreparedOutput;
    private ConfigureLayoutMode _observedLayoutMode = ConfigureLayoutMode.SectionBySection;
    private bool _contextOpen;
    private bool _advancedOptionsOpen;
    private WorkspaceHeader? _workspaceHeader;
    private EventCallback _consentAction;
    private EventCallback<DefinitionPath> _suggestionReviewCallback;
    private long _developerEpoch;
    private long _outputChoiceKey;
    private ConfigurationEditorStatus _status = ConfigurationEditorStatus.Ready(DefinitionSessionPrivacy.BrowserNoSecrets);
    private bool _lastAggregateExportWasArchive;

    private string _importArtifact = string.Empty;
    private string _importOutputSelection = "-1";
    private string _importPurpose = "fill";
    private bool _importPending;
    private bool _importConsentRequired;
    private const int MaximumImportBytes = 1024 * 1024;
    private IReadOnlyDictionary<string, DefinitionImportCapability> _importCapabilities =
        new Dictionary<string, DefinitionImportCapability>();
    private long _fileKey;
    private Action? _readCancellation;
    private byte[]? _readBuffer;
    private ArtifactDefinition[] ImportArtifacts { get; set; } = [];
    private DefinitionImportCapability? ImportCapability => _importCapabilities.GetValueOrDefault(_importArtifact);

    private string? _selectedSection;
    private string? _focusField;
    private IReadOnlyList<string> _focusPath = [];
    private long _focusGeneration;
    private bool _returnToReview;
    private ElementReference _workspaceCustodyAnchor;
    private string _workspaceLifetime = Guid.NewGuid().ToString("N");
    private long _generation;
    private CancellationTokenSource _mountCancellation = new();
    private Task _outputRetirement = Task.CompletedTask;
    private WorkspaceStartupGate? _startupGate;
    private bool _disposed;
    private bool _ready;
    private bool _errorSummaryRequested;
    private DefinitionPath? _inspectedPath;
    private Action<DefinitionPath> _fieldFocusCallback = null!;
    private Func<KeyboardEventArgs, Task> _keyDownCallback = null!;
    private bool _preparing;
    private bool _preparationFailed;
    private long _offlineLease;
    private DefinitionValidationResult? _validation;
    private BrowserNavigationState? _navigation;
    private long _navigationLease;
    private WorkspaceSearchState? _search;
    private long _searchLease;
    private Dictionary<string, DefinitionFormSection> _editorSections = new(StringComparer.Ordinal);

    private DefinitionFormModel? _renderedConfigureForm;
    private long _renderedConfigureView;

    public ConfigurationEditor()
    {
        _deployment = new(this);
        _imports = new(this);
        _profiles = new(this);
        _exports = new(this);
        _utilities = new(this);
        _transfers = new(this);
        _startupFlow = new(this);
        _stages = new(this);
        _formChanges = new(this);
        _commands = new(this);
        _focus = new(this);
        _lifetime = new(this);
        _layout = new(this);
    }

    private DefinitionFormModel? CurrentForm => _formLifetime.Current;
    private string DisplayDirection => Appearance.Current.Direction == "auto"
        ? CurrentForm?.Direction ?? _startup!.Direction : Appearance.Current.Direction;
    private ConfigureLayoutMode LayoutMode => CurrentForm?.ConfigureLayoutMode ?? ConfigureLayoutMode.SectionBySection;
    private WorkspaceDensity Density => CurrentForm?.WorkspaceDensity ?? Appearance.Current.ToWorkspaceDensity();
    private WorkspaceNamingMode NamingMode => CurrentForm?.WorkspaceNamingMode ?? Appearance.Current.ToWorkspaceNamingMode();
    private bool IsFilesSurfaceActive => _activeWorkflowStage == WorkspaceStage.Files;
    private WorkspaceStage ActiveHeaderStage => _activeWorkflowStage;
    private string? ScopeSummary => CurrentForm?.Projection.ContextSummary?.Summary
        ?? (CurrentForm?.ConfigurationContext is not { } context ? null : $"{context.RecipeId} · {context.ScopeId}");
    private WorkspaceStartupStage StartupStage => _ready && CurrentForm is not null ? WorkspaceStartupStage.Ready
        : CurrentForm is null || _preparing ? WorkspaceStartupStage.Preparing
        : _preparationFailed ? WorkspaceStartupStage.PreparationFailed
        : WorkspaceStartupStage.BeforeEntry;
    private DefinitionOutputSelector? OutputSelector => CurrentForm?.Definition.Presentation?.OutputSelector;

    protected override void OnInitialized()
    {
        Appearance.Changed += _formChanges.AppearanceChanged;
        _utilities.InitializeUtilityDockCoordinator();
        _navigation = Services.GetService(typeof(BrowserNavigationState)) as BrowserNavigationState;
        if (_navigation is not null)
            _navigation.Changed += _formChanges.OnNavigationStateChanged;
        _suggestionReviewCallback = EventCallback.Factory.Create<DefinitionPath>(this, _formChanges.HandleSuggestionReviewRequestedAsync);
        _fieldFocusCallback = _commands.OnFieldFocused;
        _keyDownCallback = _commands.HandleWorkspaceKeyAsync;
        _formChanges.RefreshConsentAction();
    }

    protected override void OnParametersSet() => _lifetime.ReplaceDefinition();

    protected override Task OnAfterRenderAsync(bool firstRender)
    {
        if (_disposed) return Task.CompletedTask;
        return CurrentForm is { } form ? _focus.ApplyAsync(form) : _startupFlow.PaintAsync();
    }

    public Task LoadAsync(Stream stream) => _imports.LoadAsync(stream);
    public Task BeginAsync() => _startupFlow.BeginAsync();
    public void Invalidate() => _lifetime.Invalidate();
    public Task DiscardAsync() => _lifetime.DiscardAsync();

    public async Task<bool> ResolvePendingAsync()
    {
        if (_disposed) return false;
        ConfigurationDeveloper? panel = _developerPanel;
        DefinitionFormModel? form = CurrentForm;
        if (panel is null || !ReferenceEquals(objA: panel.Form, objB: form) || !panel.IsDirty) return true;
        bool resolved = await panel.ResolvePendingAsync().ConfigureAwait(continueOnCapturedContext: true);
        return resolved && !_disposed && _ready && ReferenceEquals(objA: form, objB: CurrentForm)
            && ReferenceEquals(objA: panel, objB: _developerPanel);
    }

    private void RetireDeveloper()
    {
        ConfigurationDeveloper? panel = _developerPanel;
        _developerPanel = null;
        ++_developerEpoch;
        if (panel is not null)
            _outputRetirement = Task.WhenAll(_outputRetirement, _lifetime.ObserveRetirementAsync([panel.RetireAsync()]));
        _navigation?.RefreshWork(this, _navigationLease);
    }

    private string UiText(string key) => BrowserStrings.Get(key: key, locale: CurrentForm!.Locale);
    private string UiFormat(string key, params object?[] arguments) =>
        string.Format(CultureInfo.GetCultureInfo(CurrentForm!.Locale), UiText(key), arguments);

    private IReadOnlyList<DefinitionFormSection> EditorSections() => CurrentForm!.Projection.Sections;

    private string? SelectedSection(IReadOnlyList<DefinitionFormSection> sections) =>
        sections.Any(item => item.Id == _selectedSection) ? _selectedSection : sections.Count > 0 ? sections[0].Id : null;

    private bool IsCurrentView(DefinitionFormModel form, long generation) =>
        !_disposed && ReferenceEquals(objA: form, objB: CurrentForm) && generation == _viewGeneration;

    // Close the old mount before any replacement or workspace release can publish.
    private void RetireMount()
    {
        try { _mountCancellation.Cancel(); }
        finally { _mountCancellation.Dispose(); }
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        Appearance.Changed -= _formChanges.AppearanceChanged;
        _utilities.Dispose();
        if (_navigation is not null)
            _navigation.Changed -= _formChanges.OnNavigationStateChanged;
        _utilities.UnregisterWorkspaceUtilityPanels();
        DockLayoutState.ClearMinimumContentWidth(DockScope.Workspace);
        RetireDeveloper();
        _profiles.RetireProfileVault();
        long navigationLease = _navigationLease;
        Task retirement = _outputRetirement;
        _lifetime.RetireView();
        _disposed = true;
        RetireMount();
        _search?.Release(this, _searchLease);
        _ready = false;
        long lease = _offlineLease;
        _formLifetime.Dispose();
        _session.Dispose();
        GC.SuppressFinalize(this);
        return _lifetime.ReleaseWorkspaceAsync(retirement, lease: lease, navigationLease: navigationLease);
    }

    private enum FocusTarget { Configure, Review, Files, Consent, Import, Profile, Document, Start, Output, Context, DeveloperDestination, TransferReview }

    private sealed record StartupRequest
    {
        public required Definition Definition { get; init; }
        public required string Locale { get; init; }
        public required string Direction { get; init; }
        public required string? Entry { get; init; }
        public required long View { get; init; }
        public required long Generation { get; init; }
        public required bool Begin { get; init; }
        public required CancellationToken Cancellation { get; init; }
    }

    private sealed class PreparedArtifact : IAsyncDisposable
    {
        public PreparedArtifact(DefinitionPreparationMetadata metadata, PresentationWorkspace workspace, IJSRuntime javascript)
        {
            Metadata = metadata;
            Workspace = workspace;
            Export = new BrowserArtifactExport(javascript);
            Export.SetOutput(workspace.Output);
        }
        public DefinitionPreparationMetadata Metadata { get; }
        public PresentationWorkspace Workspace { get; }
        public BrowserArtifactExport Export { get; }
        public ConfigurationFiles? View;
        public bool Revealed { get; set; }
        public string? StatusKey { get; set; }
        public string? StatusCode { get; set; }
        public async ValueTask DisposeAsync()
        {
            try { Workspace.Dispose(); }
            finally { await Export.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true); }
        }
    }
}
