namespace Configurator.Browser.Components.Editors;

using System.Globalization;
using Configurator.Presentation;
using Microsoft.JSInterop;

public partial class ConfigurationEditor
{
    private sealed class WorkspaceStartup(ConfigurationEditor editor)
    {
        private bool _startupScheduled;

        public void QueueStartup(string? initialLocale, string? initialEntry, bool begin)
        {
            editor._formChanges.ResetDiscovery();
            editor._formChanges.RefreshConsentAction();
            editor._status = new(code: "workspace-starting", resourceKey: "Preparing");
            var localization = editor.Definition.Preparation.Localization;
            string locale = initialLocale ?? localization.DefaultLocale;
            if (!localization.Locales.Contains(locale, StringComparer.Ordinal))
                throw new InvalidOperationException("locale-unsupported");
            editor._startup = new()
            {
                Definition = editor.Definition,
                Locale = locale,
                Direction = localization.Direction(locale),
                Entry = initialEntry,
                View = editor._viewGeneration,
                Generation = editor._authority.Generation,
                Begin = begin,
                Cancellation = editor._mountCancellation.Token
            };
            _startupScheduled = false;
        }

        public bool IsCurrentStartup(StartupRequest startup) => !editor._disposed
            && ReferenceEquals(objA: startup, objB: editor._startup) && ReferenceEquals(objA: startup.Definition, objB: editor._pinned)
            && ReferenceEquals(objA: startup.Definition, objB: editor.Definition) && startup.View == editor._viewGeneration
            && startup.Generation == editor._authority.Generation && !startup.Cancellation.IsCancellationRequested;

        private void InitializeForm(StartupRequest startup)
        {
            DefinitionFormModel form = editor._formLifetime.Open(startup.Definition.Preparation, locale: startup.Locale,
                entry: startup.Entry, editor.Appearance.Current, editor._formChanges.ImportComparisonChanged);
            editor._errorSummaryRequested = false;
            editor._authority = new BrowserWorkspaceAuthority { Generation = editor._authority.Generation };
            editor._hadPreparedOutput = false;
            editor._formChanges.IndexSections();
            editor._requiredCount = form.Projection.Progress.Required;
            form.InputChanged += editor._formChanges.InputChanged;
            form.ViewChanged += editor._formChanges.ViewChanged;
            editor._importPurpose = "fill";
            ImportPanelBindings.RefreshImportArtifacts(editor);
            ImportPanelBindings.SelectCurrentImportArtifact(editor);
            VaultPanelBindings.RetireProfileVault(editor);
            editor._vaultController = VaultPanelBindings.CreateProfileVaultController(editor, form);
            editor._formChanges.RegisterSearch();
            editor._formChanges.RefreshConsentAction();
            editor._startup = null;
        }
        public async Task BeginAsync()
        {
            if (editor._disposed || editor.CurrentForm is null) return;
            editor._authority.Ready = false;
            editor._preparing = true;
            editor._preparationFailed = false;
            editor._lifetime.Invalidate();
            DefinitionFormModel form = editor.CurrentForm;
            editor._lifetime.RegisterNavigation(form);
            long generation = editor._authority.Generation;
            long view = editor._viewGeneration;
            CancellationToken cancellation = editor._mountCancellation.Token;
            await editor.Offline.InitializeAsync().ConfigureAwait(continueOnCapturedContext: true);
            if (!CanBegin(form, view: view, generation: generation, cancellation)) return;
            editor._utilities.EnsureWorkspaceUtilityPanelsRegistered();
            ValueTask<bool> beginning = editor.Offline.BeginWorkspaceAsync();
            long lease = editor.Offline.WorkspaceGeneration;
            bool ready = await beginning.ConfigureAwait(continueOnCapturedContext: true);
            if (!CanBegin(form, view: view, generation: generation, cancellation)
                || lease != editor.Offline.WorkspaceGeneration)
            {
                await editor.Offline.EndWorkspaceAsync(lease).ConfigureAwait(continueOnCapturedContext: true);
                return;
            }
            FinishBegin(form, lease, ready);
        }

        private bool CanBegin(DefinitionFormModel form, long view, long generation, CancellationToken cancellation) =>
            editor.IsCurrentView(form, view) && generation == editor._authority.Generation && !cancellation.IsCancellationRequested;

        private void FinishBegin(DefinitionFormModel form, long lease, bool ready)
        {
            editor._preparing = false;
            editor._authority.Ready = ready;
            editor._preparationFailed = !ready;
            if (editor._authority.Ready)
            {
                editor._offlineLease = lease;
                if (editor._initialMode == "import" && editor.ImportArtifacts.Length > 0)
                {
                    editor.DockLayoutState.OpenExclusive(BrowserDockPanels.ImportId, DockLayoutChangeReason.UserAction);
                    editor._focus.RequestFocus(FocusTarget.Import);
                }
                else if (editor._initialMode == "profile")
                {
                    editor.DockLayoutState.OpenExclusive(BrowserDockPanels.ProfilesId, DockLayoutChangeReason.UserAction);
                    editor._focus.RequestFocus(FocusTarget.Profile);
                }
                editor._status = ConfigurationEditorStatus.Ready(form.SessionPrivacy);
            }
            else
            {
                bool offlineIncomplete = editor.Offline.IsOffline && !editor.Offline.OfflineReady;
                editor._status = ConfigurationEditorStatus.StartupFailed(offlineIncomplete);
            }
            editor._navigation?.RefreshWork(editor, editor._navigationLease);
            editor.StateHasChanged();
        }

        public async Task CancelStartupAsync()
        {
            if (editor._disposed || editor._authority.Ready) return;
            ++editor._authority.Generation;
            long lease = editor._offlineLease;
            editor._offlineLease = 0;
            editor._preparing = false;
            editor._preparationFailed = false;
            editor._lifetime.InvalidateMounts();
            if (editor.CurrentForm is null && editor._startup is { } pending)
                InitializeForm(pending);
            if (editor.CurrentForm is not null)
            {
                editor._status = new(code: "startup-cancelled", resourceKey: "StartupBeforeEntryBody");
                editor._focus.RequestFocus(FocusTarget.Start);
            }
            await editor.Offline.EndWorkspaceAsync().ConfigureAwait(continueOnCapturedContext: true);
            if (lease != 0) await editor.Offline.EndWorkspaceAsync(lease).ConfigureAwait(continueOnCapturedContext: true);
            editor.StateHasChanged();
        }

        public async Task PaintAsync()
        {
            if (editor._startup is not { } startup || _startupScheduled || !IsCurrentStartup(startup)) return;
            _startupScheduled = true;
            if (!await PaintStartupAsync(startup).ConfigureAwait(continueOnCapturedContext: true)) return;
            if (!IsCurrentStartup(startup)) return;
            InitializeForm(startup);
            if (!startup.Begin)
            {
                editor._focus.RequestFocus(FocusTarget.Start);
                editor.StateHasChanged();
                return;
            }
            DefinitionFormModel initialized = editor.CurrentForm!;
            Task beginning = BeginAsync();
            if (!beginning.IsCompleted && editor.IsCurrentView(initialized, startup.View)
                && !startup.Cancellation.IsCancellationRequested) editor.StateHasChanged();
            await beginning.ConfigureAwait(continueOnCapturedContext: true);
        }

        private async Task<bool> PaintStartupAsync(StartupRequest startup)
        {
            try
            {
                editor._comparisonRendering ??= editor.Javascript.InvokeAsync<IJSObjectReference>("import", "./js/configuration-rendering.js").AsTask();
                IJSObjectReference module = await editor._comparisonRendering.ConfigureAwait(continueOnCapturedContext: true);
                if (!IsCurrentStartup(startup)) return false;
                await module.InvokeVoidAsync("paintWorkspace", startup.Cancellation, editor._startupControl,
                    startup.View.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(continueOnCapturedContext: true);
                return true;
            }
            catch (OperationCanceledException) when (!IsCurrentStartup(startup))
            {
                if (editor._comparisonRendering?.IsCanceled == true) editor._comparisonRendering = null;
            }
            catch (JSException) when (!IsCurrentStartup(startup))
            {
                if (editor._comparisonRendering?.IsFaulted == true) editor._comparisonRendering = null;
            }
            catch (JSException)
            {
                if (editor._comparisonRendering?.IsFaulted == true) editor._comparisonRendering = null;
                InitializeForm(startup);
                editor._preparing = false;
                editor._preparationFailed = true;
                editor._status = ConfigurationEditorStatus.StartupFailed(offline: false);
                editor.StateHasChanged();
            }
            return false;
        }
    }
}
