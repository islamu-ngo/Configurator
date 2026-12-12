namespace Configurator.Browser.Components.Configuration;

using System.Security.Cryptography;
using Configurator.Browser.Components.Common;
using Configurator.Browser.Services;
using Configurator.Browser.Services.Docking;
using Configurator.Core;
using Configurator.Presentation;
using Microsoft.JSInterop;

public partial class ConfigurationEditor
{
    private sealed class WorkspaceLifetime(ConfigurationEditor editor)
    {

        public void ReplaceDefinition()
        {
            if (editor._disposed || ReferenceEquals(objA: editor._pinned, objB: editor.Definition)) return;
            editor.RetireDeveloper();
            editor._profiles.RetireProfileVault();
            editor._utilities.UnregisterWorkspaceUtilityPanels();
            editor.DockLayoutState.ClearMinimumContentWidth(DockScope.Workspace);
            editor._developerArtifactId = null;
            RetireView();
            editor._configurePanel = null;
            editor._reviewPanel = null;
            editor._filesPanel = null;
            editor._compactShowMatchesOnly = false;
            editor._observedLayoutMode = ConfigureLayoutMode.SectionBySection;
            InvalidateMounts();
            Invalidate();
            editor._search?.Release(editor, editor._searchLease);
            editor._navigation?.Release(editor, editor._navigationLease);
            editor._formLifetime.Retire();
            editor._activeWorkflowStage = WorkspaceStage.Configure;
            editor._returnToReview = false;
            editor._selectedSection = null;
            editor._focusField = null;
            editor._pinned = editor.Definition;
            editor._contextOpen = false;
            editor._advancedOptionsOpen = false;
            editor._initialMode = editor.InitialMode is "import" or "profile" ? editor.InitialMode : "fresh";
            editor._importPurpose = "compare";
            editor._ready = false;
            editor._preparing = false;
            editor._preparationFailed = false;
            editor._startupFlow.QueueStartup(initialLocale: editor.InitialLocale, initialEntry: editor.InitialEntry, begin: true);
            editor._navigation ??= editor.Services.GetService(typeof(BrowserNavigationState)) as BrowserNavigationState;
            StartupRequest startup = editor._startup!;
            editor._navigationLease = editor._navigation?.Register(editor, Invalidate, DiscardAsync,
                () => (startup.Locale, startup.Direction), () => false,
                locale => editor.CurrentForm?.SelectLocale(locale), () => editor.Definition.Preparation.Locales) ?? 0;
        }

        private bool HasWork(DefinitionFormModel form) => !editor._disposed && editor._ready && ReferenceEquals(objA: form, objB: editor.CurrentForm) &&
            (form.HasWorkspaceChanges || form.RequiresBrowserProfileComposition || editor._prepared.Count > 0 || editor._importPending || form.ImportComparison is not null || HasUtilityWork(form));

        private bool HasUtilityWork(DefinitionFormModel form) =>
            editor._vaultController is { IsBusy: true } vault && ReferenceEquals(objA: vault.Form, objB: form)
            || editor._developerPanel is { } developer && ReferenceEquals(objA: developer.Form, objB: form) && developer.HasWork;

        public void RegisterNavigation(DefinitionFormModel form)
        {
            editor._navigationLease = editor._navigation?.Register(editor, Invalidate, DiscardAsync,
                () => (form.Locale, form.Direction), () => HasWork(form),
                locale => form.SelectLocale(locale), () => form.Definition.Locales) ?? 0;
        }

        public void InvalidateMounts()
        {
            editor.RetireMount();
            editor._mountCancellation = new CancellationTokenSource();
        }
        public void RetireView()
        {
            editor._transferReview = null;
            ++editor._viewGeneration;
            ++editor._focusGeneration;
            editor._focus.Clear();
            editor._focusField = null;
            editor._focusPath = [];
        }
        public void Invalidate() => _ = InvalidateOutputAsync();
        public Task InvalidateOutputAsync()
        {
            editor._outputExportContext = null;
            if (!editor._disposed) editor.CurrentForm?.InvalidateOutputExports();
            InvalidateImport();
            PreparedArtifact[] previous = editor._prepared.ToArray();
            editor._prepared.Clear();
            editor._diagnostics.Clear();
            editor._validation = null;
            editor._navigation?.RefreshWork(editor, editor._navigationLease);
            // Start every retirement before awaiting any JS cleanup. Each owner
            // revokes its workspace, bytes and generation synchronously.
            Task[] retirements = previous.Select(prepared => prepared.DisposeAsync().AsTask())
                .Concat(editor._bundleExport is null ? [] : new[] { editor._bundleExport.InvalidateAsync().AsTask() }).ToArray();
            return editor._outputRetirement = ObserveRetirementAsync(retirements);
        }
        public void InvalidateImport(bool releaseFileControl = true)
        {
            ++editor._generation;
            editor._readCancellation?.Invoke();
            editor._readCancellation = null;
            if (editor._readBuffer is not null) CryptographicOperations.ZeroMemory(editor._readBuffer);
            editor._readBuffer = null;
            editor._importPending = false;
            editor._importConsentRequired = false;
            editor.CurrentForm?.ClearImportComparison();
#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
            Configurator.Engineering.ImportComparisonOwnershipProbe.ObserveRetirement(editor);
#endif
            editor._navigation?.RefreshWork(editor, editor._navigationLease);
            if (releaseFileControl) ++editor._fileKey;
        }
        public async Task ObserveRetirementAsync(Task[] retirements)
        {
            try { await Task.WhenAll(retirements).ConfigureAwait(continueOnCapturedContext: true); }
            catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
            {
                // Containment reason: Report cleanup failures without values to the editor lifetime, never to the retired form.
                if (!editor._disposed) await editor.InvokeAsync(() =>
                {
                    if (editor._disposed) return;
                    editor._diagnostics.Add("output-cleanup-failed");
                    editor.StateHasChanged();
                }).ConfigureAwait(continueOnCapturedContext: true);
            }
        }
        public async Task ClearAsync()
        {
            if (editor._disposed || !editor._ready) return;
            DefinitionFormModel current = editor.CurrentForm!;
            long view = editor._viewGeneration;
            long operation = editor._generation;
            if (!await ConfirmClearAsync(current).ConfigureAwait(continueOnCapturedContext: true)) return;
            if (!editor.IsCurrentView(current, view) || operation != editor._generation) return;
            Task discarding = DiscardAsync();
            long clearedView = editor._viewGeneration;
            await discarding.ConfigureAwait(continueOnCapturedContext: true);
            if (editor._disposed || clearedView != editor._viewGeneration || editor._ready) return;
            ++editor._fileKey;
            editor._status = new(code: "workspace-cleared", resourceKey: "WorkspaceClearedStatus");
            if (editor.CurrentForm is not null) editor._focus.RequestFocus(FocusTarget.Start);
            editor.StateHasChanged();
        }

        private async Task<bool> ConfirmClearAsync(DefinitionFormModel form) => !HasWork(form)
            || await AppDiscardDialog.ConfirmAsync(editor.Dialogs, form.Locale, editor._mountCancellation.Token).ConfigureAwait(continueOnCapturedContext: true);

        public async Task DiscardAsync()
        {
            if (editor._disposed) return;
            editor.RetireDeveloper();
            editor._profiles.RetireProfileVault();
            editor._utilities.UnregisterWorkspaceUtilityPanels();
            editor.DockLayoutState.ClearMinimumContentWidth(DockScope.Workspace);
            RetireView();
            InvalidateMounts();
            long lease = editor._offlineLease;
            long navigationLease = editor._navigationLease;
            Task retirement = editor._outputRetirement;
            editor._ready = false;
            editor._preparing = false;
            editor._preparationFailed = false;
            editor._search?.Release(editor, editor._searchLease);
            editor._formLifetime.Retire();
            Task outputs = InvalidateOutputAsync();
            editor._contextOpen = false;
            editor._advancedOptionsOpen = false;
            editor._activeWorkflowStage = WorkspaceStage.Configure;
            editor._compactShowMatchesOnly = false;
            editor._hadPreparedOutput = false;
            editor._observedLayoutMode = ConfigureLayoutMode.SectionBySection;
            editor._configurePanel = null;
            editor._reviewPanel = null;
            editor._filesPanel = null;
            editor._startupFlow.QueueStartup(initialLocale: null, initialEntry: null, begin: false);
            editor._status = new(code: "workspace-cleared", resourceKey: "WorkspaceClearedStatus");
            editor.StateHasChanged();
            await Task.WhenAll(retirement, outputs).ConfigureAwait(continueOnCapturedContext: true);
            await editor.Offline.EndWorkspaceAsync(lease).ConfigureAwait(continueOnCapturedContext: true);
            editor._navigation?.Release(editor, navigationLease);
        }

        public async ValueTask ReleaseWorkspaceAsync(Task retirement, long lease, long navigationLease)
        {
            await Task.WhenAll(retirement, InvalidateOutputAsync()).ConfigureAwait(continueOnCapturedContext: true);
            await editor.Offline.EndWorkspaceAsync(lease).ConfigureAwait(continueOnCapturedContext: true);
            editor._navigation?.Release(editor, navigationLease);
            if (editor._comparisonRendering is not null)
            {
                IJSObjectReference module = await editor._comparisonRendering.ConfigureAwait(continueOnCapturedContext: true);
                await module.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
            }
            if (editor._bundleExport is not null) await editor._bundleExport.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
        }
    }
}
