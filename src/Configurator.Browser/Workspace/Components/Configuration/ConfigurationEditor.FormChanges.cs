namespace Configurator.Browser.Components.Configuration;

using Configurator.Browser.Services;
using Configurator.Browser.Services.Docking;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;

public partial class ConfigurationEditor
{
    private sealed class FormChanges(ConfigurationEditor editor)
    {
        private string? _sectionLocale;
        private DefinitionDiscoverySelection? _observedDiscoverySelection;

        public void OnNavigationStateChanged(object? sender, EventArgs args)
        {
            if (editor._disposed) return;
            _ = editor.InvokeAsync(() =>
            {
                if (editor._disposed) return;
                editor.StateHasChanged();
            });
        }

        public void AppearanceChanged(object? sender, EventArgs args)
        {
            if (editor._disposed) return;
            _ = editor.InvokeAsync(() =>
            {
                if (editor._disposed) return;
                if (editor.CurrentForm is not null)
                {
                    editor.CurrentForm.SetWorkspaceDensity(editor.Appearance.Current.ToWorkspaceDensity());
                    editor.CurrentForm.SetWorkspaceNamingMode(editor.Appearance.Current.ToWorkspaceNamingMode());
                }
                editor.StateHasChanged();
            });
        }

        public void ResetDiscovery() => _observedDiscoverySelection = null;

        private bool IsCurrentSearch(DefinitionFormModel form, long lease, long revision) =>
            !editor._disposed && ReferenceEquals(objA: form, objB: editor.CurrentForm) && lease == editor._search!.Generation && revision == form.InputRevision;

        public void RegisterSearch()
        {
            editor._search ??= editor.Services.GetService(typeof(WorkspaceSearchState)) as WorkspaceSearchState;
            if (editor._search is null) return;
            DefinitionFormModel form = editor.CurrentForm!;
            long lease = 0;
            editor._searchLease = lease = editor._search.Register(editor, () => form.DiscoveryQuery,
                query => form.SetDiscovery(query), builder =>
                {
                    long inputRevision = form.InputRevision;
                    builder.OpenComponent<ConfigurationDiscovery>(0);
                    builder.AddAttribute(1, nameof(ConfigurationDiscovery.Form), form);
                    builder.AddAttribute(2, nameof(ConfigurationDiscovery.Navigate),
                        EventCallback.Factory.Create<DefinitionDiagnostic>(editor, async diagnostic =>
                        {
                            if (!IsCurrentSearch(form, lease: lease, revision: inputRevision)) return;
                            if (!await editor.ResolvePendingAsync().ConfigureAwait(continueOnCapturedContext: true)
                                || !IsCurrentSearch(form, lease: lease, revision: inputRevision)) return;
                            editor._search.CompleteNavigation(editor, lease);
                            await editor._stages.CorrectFieldAsync(diagnostic).ConfigureAwait(continueOnCapturedContext: true);
                        }));
                    builder.AddAttribute(3, nameof(ConfigurationDiscovery.CommandSelected),
                        EventCallback.Factory.Create<WorkspaceCommandDescriptor>(editor, async command =>
                        {
                            if (editor._disposed || !ReferenceEquals(objA: form, objB: editor.CurrentForm) || lease != editor._search.Generation) return;
                            editor._search.CompleteNavigation(editor, lease);
                            await editor._commands.ExecuteCommandAsync(command).ConfigureAwait(continueOnCapturedContext: true);
                        }));
                    builder.AddAttribute(4, nameof(ConfigurationDiscovery.SurfaceCommands),
                        editor._utilities.BuildBrowserWorkspaceCommands(form, lease));
                    builder.CloseComponent();
                });
        }
        public void IndexSections()
        {
            _observedDiscoverySelection = editor.CurrentForm!.DiscoverySelection;
            _sectionLocale = editor.CurrentForm.Locale;
            editor._editorSections = editor.CurrentForm.DisplaySections.ToDictionary(section => section.Id, StringComparer.Ordinal);
        }
        public void ImportComparisonChanged(object? sender, EventArgs args)
        {
            if (editor._disposed || !editor._ready || !ReferenceEquals(objA: sender, objB: editor.CurrentForm)) return;
            if (editor.CurrentForm!.ImportComparison is null)
            {
                editor._navigation?.RefreshWork(editor, editor._navigationLease);
                return;
            }
            // Publishing private comparison state renews custody, never answer-editor state.
            DefinitionFormModel form = editor.CurrentForm;
            editor._lifetime.RegisterNavigation(form);
        }
        public async Task EnableSecretsAsync()
        {
            DefinitionFormModel form = editor.CurrentForm!;
            await ConsentAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
            if (!editor._disposed && ReferenceEquals(objA: form, objB: editor.CurrentForm) && form.SessionPrivacy == DefinitionSessionPrivacy.BrowserSecretsEnabled)
                editor._stages.SelectWorkflowStage(WorkspaceStage.Configure);
        }

        public void InputChanged(object? sender, EventArgs args)
        {
            if (editor._disposed || !ReferenceEquals(objA: sender, objB: editor.CurrentForm)) return;
            editor._lifetime.RetireView();
            bool keepSettledCompactMounts = editor._activeWorkflowStage == WorkspaceStage.Configure &&
                editor.LayoutMode == ConfigureLayoutMode.AllSections && !editor._utilities.IsDocumentUtilityOpen && editor._configurePanel?.IsCompactSettled == true;
            if (!keepSettledCompactMounts)
                editor._lifetime.InvalidateMounts();
            editor._focusField = null;
            editor._lifetime.Invalidate();
            UpdateImportPanel();
            int required = editor.CurrentForm!.Projection.Progress.Required;
            editor._status = ConfigurationEditorStatus.AnswersChanged(previousRequired: editor._requiredCount, required: required);
            editor._requiredCount = required;
            editor._search?.Refresh(editor, editor._searchLease);
            editor._commands.NotifyUndoAvailable(editor.CurrentForm);
            editor.StateHasChanged();
        }

        private void UpdateImportPanel()
        {
            bool hadImportPanel = editor.DockLayoutState.GetPanel(BrowserDockPanels.ImportId) is not null;
            editor._imports.RefreshImportArtifacts();
            if (editor._ready && hadImportPanel != (editor.ImportArtifacts.Length > 0))
                editor._utilities.EnsureWorkspaceUtilityPanelsRegistered();
            if (editor._importOutputSelection != editor._layout.OutputSelection || !editor.ImportArtifacts.Any(artifact => artifact.Id == editor._importArtifact))
                editor._imports.SelectCurrentImportArtifact();
        }

        public void ViewChanged(object? sender, EventArgs args)
        {
            if (editor._disposed || !ReferenceEquals(objA: sender, objB: editor.CurrentForm)) return;
            if (_sectionLocale != editor.CurrentForm!.Locale)
            {
                IndexSections();
                if (editor._ready) editor._utilities.EnsureWorkspaceUtilityPanelsRegistered();
                editor._navigation?.RefreshCulture(editor, editor._navigationLease);
            }
            editor._search?.Refresh(editor, editor._searchLease);
            // Discovery owns its input events and rerenders its own query results.
            if (!ReferenceEquals(objA: _observedDiscoverySelection, objB: editor.CurrentForm!.DiscoverySelection))
            {
                _observedDiscoverySelection = editor.CurrentForm.DiscoverySelection;
                if (editor.CurrentForm.ConfigureLayoutMode == ConfigureLayoutMode.AllSections && editor._compactShowMatchesOnly)
                    editor.StateHasChanged();
                return;
            }
            ApplyLayoutChange(editor.CurrentForm);
        }

        private void ApplyLayoutChange(DefinitionFormModel form)
        {
            bool layoutChanged = editor._observedLayoutMode != form.ConfigureLayoutMode;
            editor._observedLayoutMode = form.ConfigureLayoutMode;
            if (layoutChanged && form.ConfigureLayoutMode != ConfigureLayoutMode.AllSections)
                editor._compactShowMatchesOnly = false;
            editor._lifetime.RetireView();
            if (layoutChanged || form.ConfigureLayoutMode != ConfigureLayoutMode.AllSections)
                editor._lifetime.InvalidateMounts();
            editor._focusField = null;
            editor.StateHasChanged();
        }

        public void RefreshConsentAction()
        {
            DefinitionFormModel? form = editor.CurrentForm;
            string lifetime = editor._workspaceLifetime;
            editor._consentAction = EventCallback.Factory.Create(editor, async () =>
            {
                if (editor._disposed || form is null || !ReferenceEquals(objA: form, objB: editor.CurrentForm) ||
                    !string.Equals(a: lifetime, b: editor._workspaceLifetime, StringComparison.Ordinal) ||
                    editor._renderedConfigureForm is null || !editor.IsCurrentView(editor._renderedConfigureForm, editor._renderedConfigureView))
                    return;
                await editor._utilities.OpenWorkspaceUtilityAsync(WorkspaceUtilityKind.TrustPrivacy, FocusTarget.Consent).ConfigureAwait(continueOnCapturedContext: true);
            });
        }

        public Task HandleSuggestionReviewRequestedAsync(DefinitionPath path)
        {
            if (editor._disposed || editor.CurrentForm is null || editor._renderedConfigureForm is null || !editor.IsCurrentView(editor._renderedConfigureForm, editor._renderedConfigureView))
                return Task.CompletedTask;
            return editor._transfers.ReviewInlineSuggestionAsync(path);
        }
        public async Task ConsentAsync(ChangeEventArgs args)
        {
            bool enabled = args.Value is true;
            if (enabled != (editor.CurrentForm!.SessionPrivacy == DefinitionSessionPrivacy.BrowserSecretsEnabled))
                ++editor._profileConsentEpoch;
            if (!enabled)
            {
                editor.RetireDeveloper();
                editor.Snackbar.RemoveByKey("workspace-undo");
                editor.Snackbar.Clear();
            }
            DefinitionFormModel form = editor.CurrentForm!;
            long generation = editor._generation;
            form.SetSecretEntryEnabled(enabled);
            if (generation == editor._generation) editor._lifetime.Invalidate();
            Task retirement = editor._outputRetirement;
            editor._status = ConfigurationEditorStatus.ConsentChanged(enabled);
            await retirement.ConfigureAwait(continueOnCapturedContext: true);
        }
    }
}
