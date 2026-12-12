namespace Configurator.Browser.Components.Configuration;

using Configurator.Browser.Services.Docking;
using Configurator.Core.Definitions;
using Configurator.Presentation;

public partial class ConfigurationEditor
{
    private sealed class StageNavigation(ConfigurationEditor editor)
    {

        public async Task ExecuteStatusRecoveryAsync()
        {
            if (editor._disposed || !editor._ready || editor.CurrentForm is null || editor._status.Recovery is not { } recovery) return;
            await RecoverAsync(recovery.Target).ConfigureAwait(continueOnCapturedContext: true);
        }

        private async Task RecoverAsync(StatusRecoveryTarget recovery)
        {
            switch (recovery)
            {
                case StatusRecoveryTarget.Correction:
                    await RecoverCorrectionAsync().ConfigureAwait(continueOnCapturedContext: true);
                    break;
                case StatusRecoveryTarget.Consent:
                    await editor._utilities.OpenWorkspaceUtilityAsync(WorkspaceUtilityKind.TrustPrivacy, FocusTarget.Consent).ConfigureAwait(continueOnCapturedContext: true);
                    break;
                case StatusRecoveryTarget.Import:
                    await editor._utilities.OpenWorkspaceUtilityAsync(WorkspaceUtilityKind.Import, FocusTarget.Import).ConfigureAwait(continueOnCapturedContext: true);
                    break;
                case StatusRecoveryTarget.Profile:
                    await editor._utilities.OpenWorkspaceUtilityAsync(WorkspaceUtilityKind.Profiles, FocusTarget.Profile).ConfigureAwait(continueOnCapturedContext: true);
                    break;
                case StatusRecoveryTarget.RetryAggregateExport:
                    await editor._exports.ExportAllAsync(editor._lastAggregateExportWasArchive).ConfigureAwait(continueOnCapturedContext: true);
                    break;
                case StatusRecoveryTarget.Files:
                    FocusStage(WorkspaceStage.Files, FocusTarget.Files);
                    break;
                case StatusRecoveryTarget.Context:
                    FocusStage(WorkspaceStage.Configure, FocusTarget.Context);
                    break;
                case StatusRecoveryTarget.Review:
                    SelectWorkflowStage(WorkspaceStage.Review);
                    break;
            }
        }

        private void FocusStage(WorkspaceStage stage, FocusTarget target)
        {
            if (editor._activeWorkflowStage != stage) SelectWorkflowStage(stage);
            editor._focus.RequestFocus(target);
        }

        private async Task RecoverCorrectionAsync()
        {
            RevealCorrections();
            if (editor.CurrentForm!.ResolveNextActionableTarget(editor._selectedSection) is { } target)
            {
                await JumpToActionableTargetAsync(target).ConfigureAwait(continueOnCapturedContext: true);
                return;
            }
            SelectWorkflowStage(WorkspaceStage.Configure);
            editor._focus.RequestFocus(FocusTarget.Configure);
        }

        public async Task RequestWorkflowStageAsync(WorkspaceStage stage)
        {
            if (!await editor.ResolvePendingAsync().ConfigureAwait(continueOnCapturedContext: true)) return;
            if (editor._utilities.IsDocumentUtilityOpen)
                editor._utilities.RetireAndCloseDocumentUtility();
            if (editor._activeWorkflowStage == stage) return;
            SelectWorkflowStage(stage);
        }

        public async Task FocusNextRequiredWorkAsync()
        {
            if (editor._disposed || editor.CurrentForm is null) return;
            DefinitionFormModel form = editor.CurrentForm;
            if (!await editor.ResolvePendingAsync().ConfigureAwait(continueOnCapturedContext: true) || editor._disposed || !ReferenceEquals(objA: form, objB: editor.CurrentForm)) return;
            RevealCorrections();
            if (form.ResolveNextActionableTarget(editor._selectedSection) is { } target)
            {
                await JumpToActionableTargetAsync(target).ConfigureAwait(continueOnCapturedContext: true);
                return;
            }
            SelectWorkflowStage(WorkspaceStage.Review);
        }

        private Task SelectSectionAsync(string section)
        {
            editor._selectedSection = section;
            editor._focusField = null;
            editor.CurrentForm?.RecordSectionOpened(section);
            if (editor._activeWorkflowStage == WorkspaceStage.Configure && editor.LayoutMode == ConfigureLayoutMode.AllSections)
                return editor._configurePanel?.JumpToCompactSectionAsync(section) ?? Task.CompletedTask;
            SelectWorkflowStage(WorkspaceStage.Configure);
            return Task.CompletedTask;
        }

        public Task HandleConfigureSectionSelectedAsync(string section)
        {
            if (editor._renderedConfigureForm is not null && editor.IsCurrentView(editor._renderedConfigureForm, editor._renderedConfigureView))
                return SelectSectionAsync(section);
            return Task.CompletedTask;
        }

        public void HandleCompactShowMatchesOnlyChanged(bool value)
        {
            if (editor._renderedConfigureForm is not null && editor.IsCurrentView(editor._renderedConfigureForm, editor._renderedConfigureView))
                editor._compactShowMatchesOnly = value;
        }

        public void HandleConfigureReviewRequested()
        {
            if (editor._renderedConfigureForm is not null && editor.IsCurrentView(editor._renderedConfigureForm, editor._renderedConfigureView))
                SelectWorkflowStage(WorkspaceStage.Review);
        }

        public void SelectWorkflowStage(WorkspaceStage stage)
        {
            if (editor._utilities.IsDocumentUtilityOpen && editor._activeWorkflowStage != stage)
                editor._utilities.RetireAndCloseDocumentUtility();
            bool leavingFiles = editor._activeWorkflowStage == WorkspaceStage.Files && stage != WorkspaceStage.Files;
            editor._lifetime.RetireView();
            editor._lifetime.InvalidateMounts();
            // Retire in-flight work without discarding a completed comparison owned by the form.
            if (editor._importPending)
            {
                editor._lifetime.InvalidateImport();
                editor._status = new(code: "import-cancelled", resourceKey: "ImportCancelledStatus");
            }
            else ++editor._generation;
            editor._activeWorkflowStage = stage;
            if (stage != WorkspaceStage.Configure) editor._configurePanel = null;
            if (stage != WorkspaceStage.Review) editor._reviewPanel = null;
            if (stage != WorkspaceStage.Files) editor._filesPanel = null;
            if (stage == WorkspaceStage.Review) editor._validation = editor.CurrentForm!.Validate();
            editor._focus.RequestFocus(stage switch { WorkspaceStage.Review => FocusTarget.Review, WorkspaceStage.Files => FocusTarget.Files, _ => FocusTarget.Configure });
            if (leavingFiles) RetireFileViews();
        }

        private void RetireFileViews()
        {
            Task[] retirements = editor._prepared.Select(artifact =>
            {
                artifact.Revealed = false;
                artifact.View = null;
                return artifact.Export.InvalidateAsync().AsTask();
            }).Concat(editor._bundleExport is null ? [] : new[] { editor._bundleExport.InvalidateAsync().AsTask() }).ToArray();
            editor._outputRetirement = Task.WhenAll(editor._outputRetirement, editor._lifetime.ObserveRetirementAsync(retirements));
        }
        public async Task CorrectFieldAsync(DefinitionDiagnostic diagnostic)
        {
            if (editor._disposed || editor.CurrentForm is not { } form ||
                ConfigurationCorrectionNavigator.Resolve(form, diagnostic) is not { } target) return;
            if (editor._utilities.IsDocumentUtilityOpen)
                editor._utilities.RetireAndCloseDocumentUtility();
            switch (target)
            {
                case ConfigurationCorrectionTarget.Output:
                    SelectWorkflowStage(WorkspaceStage.Configure);
                    editor._focus.RequestFocus(FocusTarget.Output);
                    break;
                case ConfigurationCorrectionTarget.Context:
                    SelectWorkflowStage(WorkspaceStage.Configure);
                    editor._focus.RequestFocus(FocusTarget.Context);
                    break;
                case ConfigurationCorrectionTarget.Root root:
                    await FocusRootCorrectionAsync(root.Location).ConfigureAwait(continueOnCapturedContext: true);
                    break;
                case ConfigurationCorrectionTarget.Field field:
                    await FocusFieldCorrectionAsync(field.Id, field.Path).ConfigureAwait(continueOnCapturedContext: true);
                    break;
            }
        }

        private async Task FocusFieldCorrectionAsync(string fieldId, IReadOnlyList<string> path)
        {
            bool focused = editor.CurrentForm!.FocusEditor(path, preserveDiscovery: true);
            bool denied = !editor.CurrentForm.CanEdit(path);
            if (!focused && !denied) return;
            if (editor.CurrentForm.ConfigureLayoutMode == ConfigureLayoutMode.AllSections)
            {
                editor._compactShowMatchesOnly = false;
                if (editor._activeWorkflowStage != WorkspaceStage.Configure)
                    SelectWorkflowStage(WorkspaceStage.Configure);
                editor._selectedSection = editor.EditorSections().FirstOrDefault(section => section.Fields.Contains(fieldId))?.Id ?? editor._selectedSection;
            }
            else
            {
                SelectWorkflowStage(WorkspaceStage.Configure);
                editor._selectedSection = editor.EditorSections().Single(section => section.Fields.Contains(fieldId)).Id;
            }
            editor._focusField = denied ? null : fieldId;
            editor._focusPath = denied ? [] : path;
            editor._focus.Clear();
            ++editor._focusGeneration;
            if (denied) await editor._utilities.OpenWorkspaceUtilityAsync(WorkspaceUtilityKind.TrustPrivacy, FocusTarget.Consent).ConfigureAwait(continueOnCapturedContext: true);
        }
        private async Task FocusRootCorrectionAsync(DefinitionPath location)
        {
            bool canEdit = editor.CurrentForm!.GetFieldValidation(location).CanEdit;
            if (canEdit) editor.CurrentForm.FocusEditor(location, preserveDiscovery: true);
            if (editor._activeWorkflowStage != WorkspaceStage.Configure)
                SelectWorkflowStage(WorkspaceStage.Configure);
            editor._compactShowMatchesOnly = false;
            editor._focusField = canEdit ? "" : null;
            editor._focusPath = canEdit ? location.Segments : [];
            editor._focus.Clear();
            ++editor._focusGeneration;
            if (!canEdit) await editor._utilities.OpenWorkspaceUtilityAsync(WorkspaceUtilityKind.TrustPrivacy, FocusTarget.Consent).ConfigureAwait(continueOnCapturedContext: true);
        }
        public Task ChangeReviewFieldAsync(DefinitionDiagnostic diagnostic)
        {
            editor._returnToReview = true;
            return CorrectFieldAsync(diagnostic);
        }
        public void ReturnToReview()
        {
            editor._returnToReview = false;
            SelectWorkflowStage(WorkspaceStage.Review);
        }
        public Task<bool> ReviewImportConsentAsync() =>
            editor._utilities.OpenWorkspaceUtilityAsync(WorkspaceUtilityKind.TrustPrivacy, FocusTarget.Consent);

        public Task JumpToNextErrorAsync() =>
            !editor._disposed && editor.CurrentForm is { } form &&
            ConfigurationCorrectionNavigator.NextError(form, editor._selectedSection) is { } target
                ? JumpToActionableTargetAsync(target) : Task.CompletedTask;

        public Task JumpToNextRequiredAsync() =>
            !editor._disposed && editor.CurrentForm is { } form &&
            ConfigurationCorrectionNavigator.NextRequired(form, editor._selectedSection, editor._validation) is { } target
                ? JumpToActionableTargetAsync(target) : Task.CompletedTask;

        public Task JumpToNextUnvisitedAsync()
        {
            if (editor._disposed || editor.CurrentForm is null) return Task.CompletedTask;
            if (editor.CurrentForm.Projection.Navigation.NextUnvisitedSectionId is { } sectionId)
            {
                editor._compactShowMatchesOnly = false;
                return SelectSectionAsync(sectionId);
            }
            return Task.CompletedTask;
        }

        /// <summary>An explicit check or submission shows the summary and every inline correction, including untouched disclosed fields.</summary>
        public void RevealCorrections()
        {
            editor._errorSummaryRequested = true;
            editor.CurrentForm?.CheckConfiguration();
        }

        public Task JumpToActionableTargetAsync(WorkspaceActionableTarget target)
        {
            if (editor._disposed || editor.CurrentForm is null) return Task.CompletedTask;
            return CorrectFieldAsync(target.Diagnostic);
        }
    }
}
