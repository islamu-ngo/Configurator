namespace Configurator.Browser.Components.Configuration;

using Configurator.Browser.Resources;
using Configurator.Browser.Services;
using Configurator.Browser.Services.Docking;
using Configurator.Presentation;

public partial class ConfigurationEditor
{
    private ConfigurationImportDockPanel? _importDockPanel;
    private ConfigurationTrustPrivacyPanel? _trustPrivacyPanel;

    private sealed class UtilityPanels(ConfigurationEditor editor) : IDisposable
    {
        private const string UtilityFocusScope = "workspace-utility";
        private const int DesktopUtilityRailLabeledWidthPx = 80;
        private const int DesktopUtilityRailCompactWidthPx = 44;

        public int ActiveDesktopUtilityRailWidthPx =>
            string.Equals(a: editor.Appearance.Current.ToolbarLabels, b: "icons-only", StringComparison.Ordinal)
                ? DesktopUtilityRailCompactWidthPx
                : DesktopUtilityRailLabeledWidthPx;

        private WorkspaceUtilityDockCoordinator? _utilityDock;
        private bool _utilityFocusSaved;
        private string? _registeredUtilityLocale;
        private bool? _registeredImportAvailable;
        private bool _utilityDockRenderPending;

        public WorkspaceUtilityKind? ActiveUtility => _utilityDock?.ActiveUtility;
        public bool IsDocumentUtilityOpen => ActiveUtility == WorkspaceUtilityKind.DocumentJson;
        public bool IsInspectorUtilityOpen => ActiveUtility == WorkspaceUtilityKind.Inspector;
        private bool IsAnyUtilityOpen => _utilityDock?.IsAnyOpen == true;

        public bool HasDesktopUtilityRail =>
            !editor._disposed
            && editor._ready
            && editor.CurrentForm is not null
            && editor._navigation?.IsSettingsOpen != true
            && (editor.DockLayoutState.ViewportWidth == 0 || editor.DockLayoutState.ViewportWidth > 960);

        public string? CurrentSectionTitle
        {
            get
            {
                if (editor.CurrentForm is null) return null;
                IReadOnlyList<DefinitionFormSection> sections = editor.EditorSections();
                string? selectedId = editor.SelectedSection(sections);
                return selectedId is not null && editor._editorSections.TryGetValue(selectedId, out DefinitionFormSection? section)
                    ? section.Title
                    : null;
            }
        }

        public string? CurrentSectionDescription
        {
            get
            {
                if (editor.CurrentForm is null) return null;
                IReadOnlyList<DefinitionFormSection> sections = editor.EditorSections();
                string? selectedId = editor.SelectedSection(sections);
                return selectedId is not null && editor._editorSections.TryGetValue(selectedId, out DefinitionFormSection? section)
                    ? section.Description
                    : null;
            }
        }

        public void InitializeUtilityDockCoordinator()
        {
            Dispose();
            _utilityDock = new WorkspaceUtilityDockCoordinator(
                editor.DockLayoutState,
                editor.ResolvePendingAsync,
                editor.RetireDeveloper,
                _ => EnsureWorkspaceUtilityPanelsRegistered());
            _utilityDock.Changed += OnUtilityDockChanged;
        }

        public void Dispose()
        {
            if (_utilityDock is null) return;
            _utilityDock.Changed -= OnUtilityDockChanged;
            _utilityDock.Dispose();
            _utilityDock = null;
        }

        private void OnUtilityDockChanged()
        {
            if (editor._disposed) return;
            if (!IsAnyUtilityOpen)
                _utilityFocusSaved = false;
            if (_utilityDockRenderPending) return;
            _utilityDockRenderPending = true;
            _ = editor.InvokeAsync(() =>
            {
                _utilityDockRenderPending = false;
                if (!editor._disposed) editor.StateHasChanged();
            });
        }

        public void EnsureWorkspaceUtilityPanelsRegistered()
        {
            if (editor.CurrentForm is null) return;
            string locale = editor.CurrentForm.Locale;
            bool importAvailable = editor.ImportArtifacts.Length > 0;
            if (string.Equals(a: _registeredUtilityLocale, b: locale, StringComparison.Ordinal)
                && _registeredImportAvailable == importAvailable)
            {
                return;
            }

            _registeredUtilityLocale = locale;
            _registeredImportAvailable = importAvailable;

            editor.DockLayoutState.RegisterOrUpdate(
                BrowserDockPanels.CreateWorkspaceUtility(WorkspaceUtilityKind.Inspector, locale),
                editor.RenderInspectorDockPanel());
            editor.DockLayoutState.RegisterOrUpdate(
                BrowserDockPanels.CreateWorkspaceUtility(WorkspaceUtilityKind.DocumentJson, locale),
                editor.RenderDocumentJsonDockPanel());
            if (importAvailable)
            {
                editor.DockLayoutState.RegisterOrUpdate(
                    BrowserDockPanels.CreateWorkspaceUtility(WorkspaceUtilityKind.Import, locale),
                    editor.RenderImportDockPanel());
            }
            else
            {
                editor.DockLayoutState.Unregister(BrowserDockPanels.ImportId);
            }

            editor.DockLayoutState.RegisterOrUpdate(
                BrowserDockPanels.CreateWorkspaceUtility(WorkspaceUtilityKind.Profiles, locale),
                editor.RenderProfilesDockPanel());
            editor.DockLayoutState.RegisterOrUpdate(
                BrowserDockPanels.CreateWorkspaceUtility(WorkspaceUtilityKind.TrustPrivacy, locale),
                editor.RenderTrustPrivacyDockPanel());
        }

        public void UnregisterWorkspaceUtilityPanels()
        {
            foreach (WorkspaceUtilityDescriptor descriptor in WorkspaceUtilities.All)
                editor.DockLayoutState.Unregister(descriptor.PanelId);
            _registeredUtilityLocale = null;
            _registeredImportAvailable = null;
            _utilityFocusSaved = false;
            editor._importDockPanel = null;
            editor._trustPrivacyPanel = null;
        }

        public async Task<bool> OpenWorkspaceUtilityAsync(
            WorkspaceUtilityKind kind,
            FocusTarget? focusTarget = null,
            bool saveFocus = true)
        {
            if (_utilityDock is null || !CanOpenUtility(kind) || editor.CurrentForm is null) return false;

            DefinitionFormModel form = editor.CurrentForm;
            if (saveFocus && !await SaveUtilityFocusAsync(form).ConfigureAwait(continueOnCapturedContext: true)) return false;

            bool opened = await _utilityDock.OpenAsync(kind, DockLayoutChangeReason.UserAction).ConfigureAwait(continueOnCapturedContext: true);
            if (!opened || !OwnsUtility(form))
            {
                if (!IsAnyUtilityOpen)
                    _utilityFocusSaved = false;
                return false;
            }

            FocusUtility(kind, focusTarget);
            editor.StateHasChanged();
            return true;
        }
        private bool CanOpenUtility(WorkspaceUtilityKind kind) => !editor._disposed && editor._ready
            && (kind != WorkspaceUtilityKind.Import || editor.ImportArtifacts.Length > 0);


        private bool OwnsUtility(DefinitionFormModel form) => !editor._disposed && editor._ready && ReferenceEquals(objA: form, objB: editor.CurrentForm);

        private async Task<bool> SaveUtilityFocusAsync(DefinitionFormModel form)
        {
            if (_utilityFocusSaved || IsAnyUtilityOpen) return true;
            _utilityFocusSaved = true;
            await editor.AccessibilityFocus.SaveFocusAsync(UtilityFocusScope).ConfigureAwait(continueOnCapturedContext: true);
            if (OwnsUtility(form)) return true;
            _utilityFocusSaved = false;
            return false;
        }

        private void FocusUtility(WorkspaceUtilityKind kind, FocusTarget? focusTarget)
        {
            FocusTarget? target = focusTarget ?? kind switch
            {
                WorkspaceUtilityKind.TrustPrivacy => FocusTarget.Consent,
                WorkspaceUtilityKind.Import => FocusTarget.Import,
                WorkspaceUtilityKind.Profiles => FocusTarget.Profile,
                WorkspaceUtilityKind.DocumentJson => FocusTarget.Document,
                _ => null
            };
            if (target is { } resolvedTarget)
                editor._focus.RequestFocus(resolvedTarget);
        }

        public async Task ToggleWorkspaceUtilityAsync(WorkspaceUtilityKind kind)
        {
            if (editor._disposed || !editor._ready || editor.CurrentForm is null || _utilityDock is null) return;
            if (_utilityDock.IsOpen(kind))
            {
                await CloseWorkspaceUtilityAsync(restoreFocus: true).ConfigureAwait(continueOnCapturedContext: true);
                return;
            }

            await OpenWorkspaceUtilityAsync(kind).ConfigureAwait(continueOnCapturedContext: true);
        }

        public async Task<bool> CloseWorkspaceUtilityAsync(bool restoreFocus = true)
        {
            if (editor._disposed || _utilityDock is null) return false;

            WorkspaceUtilityKind? closing = ActiveUtility;
            bool closed = await _utilityDock.CloseAsync(DockLayoutChangeReason.UserAction).ConfigureAwait(continueOnCapturedContext: true);
            if (!closed || editor._disposed) return false;

            if (restoreFocus)
            {
                _utilityFocusSaved = false;
                string fallbackSelector = closing is { } kind
                    ? $"[data-utility-rail-action='{WorkspaceUtilities.Get(kind).ActionToken}']"
                    : "header.workspace-header [data-action='toggle-advanced-options']";
                await editor.AccessibilityFocus.RestoreFocusAsync(fallbackSelector, preventScroll: true, UtilityFocusScope).ConfigureAwait(continueOnCapturedContext: true);
            }

            return true;
        }

        public Task HandleDockTabRequestedAsync(DockPanelId panelId)
        {
            if (editor._disposed || editor.CurrentForm is null) return Task.CompletedTask;
            return WorkspaceUtilities.TryGetByPanelId(panelId, out WorkspaceUtilityDescriptor? descriptor) && descriptor is not null
                ? OpenWorkspaceUtilityAsync(descriptor.Kind)
                : Task.CompletedTask;
        }

        public void RetireAndCloseDocumentUtility()
        {
            editor.RetireDeveloper();
            if (editor.DockLayoutState.GetPanel(BrowserDockPanels.DocumentJsonId) is { State.IsOpen: true })
                editor.DockLayoutState.Close(BrowserDockPanels.DocumentJsonId, DockLayoutChangeReason.UserAction);
        }

        public List<BrowserWorkspaceCommand> BuildBrowserWorkspaceCommands(DefinitionFormModel form, long lease)
        {
            var commands = new List<BrowserWorkspaceCommand>(3);
            string locale = form.Locale;

            if (editor.ImportArtifacts.Length > 0)
            {
                commands.Add(new BrowserWorkspaceCommand
                {
                    Id = "browser.open-import",
                    Title = BrowserStrings.Get(key: "CommandOpenImportTitle", locale: locale),
                    ShortcutHint = null,
                    IsEnabled = true,
                    ExecuteAsync = () => ExecuteBrowserWorkspaceCommandAsync(form, lease, WorkspaceUtilityKind.Import)
                });
            }

            commands.Add(new BrowserWorkspaceCommand
            {
                Id = "browser.open-profiles",
                Title = BrowserStrings.Get(key: "CommandOpenProfilesTitle", locale: locale),
                ShortcutHint = null,
                IsEnabled = true,
                ExecuteAsync = () => ExecuteBrowserWorkspaceCommandAsync(form, lease, WorkspaceUtilityKind.Profiles)
            });

            commands.Add(new BrowserWorkspaceCommand
            {
                Id = "browser.open-trust-privacy",
                Title = BrowserStrings.Get(key: "CommandOpenTrustPrivacyTitle", locale: locale),
                ShortcutHint = null,
                IsEnabled = true,
                ExecuteAsync = () => ExecuteBrowserWorkspaceCommandAsync(form, lease, WorkspaceUtilityKind.TrustPrivacy)
            });

            return commands;
        }

        private async Task ExecuteBrowserWorkspaceCommandAsync(DefinitionFormModel form, long lease, WorkspaceUtilityKind kind)
        {
            if (editor._disposed || !editor._ready || !ReferenceEquals(objA: form, objB: editor.CurrentForm) || editor._search is null || lease != editor._search.Generation)
                return;
            editor._search.CompleteNavigation(editor, lease);
            await OpenWorkspaceUtilityAsync(kind).ConfigureAwait(continueOnCapturedContext: true);
        }
    }
}
