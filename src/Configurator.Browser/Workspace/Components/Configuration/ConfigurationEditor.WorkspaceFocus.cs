namespace Configurator.Browser.Components.Configuration;

using Configurator.Browser.Services.Docking;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;

public partial class ConfigurationEditor
{
    private sealed class WorkspaceFocus(ConfigurationEditor editor)
    {
        private (DefinitionFormModel Form, long Generation, FocusTarget Target)? _pendingFocus;
        public void RequestFocus(FocusTarget target)
        {
            if (target is FocusTarget.Context or FocusTarget.Output)
                editor._advancedOptionsOpen = true;
            if (target == FocusTarget.Context) editor._contextOpen = true;
            _pendingFocus = (editor.CurrentForm!, editor._viewGeneration, target);
        }

        public void Clear() => _pendingFocus = null;

        public async Task ApplyAsync(DefinitionFormModel form)
        {
            if (!editor.IsCurrentView(form, editor._viewGeneration) || _pendingFocus is not { } request) return;
            Clear();
            if (!editor.IsCurrentView(request.Form, request.Generation)) return;
            if (editor._ready && await FocusPanelAsync(request.Target).ConfigureAwait(continueOnCapturedContext: true)) return;
            if (!editor.IsCurrentView(request.Form, request.Generation)) return;
            if (ResolveElement(request.Target) is not { } element || string.IsNullOrEmpty(element.Id)) return;
            bool preventScroll = request.Target is FocusTarget.Consent or FocusTarget.Import or FocusTarget.Start;
            await element.FocusAsync(preventScroll).ConfigureAwait(continueOnCapturedContext: true);
        }

        private async Task<bool> FocusPanelAsync(FocusTarget target)
        {
            if (target == FocusTarget.Profile)
                await editor.AccessibilityFocus.FocusByIdAsync(DockElementIds.PanelHeadingId(BrowserDockPanels.ProfilesId), preventScroll: true).ConfigureAwait(continueOnCapturedContext: true);
            else if (target == FocusTarget.Document && editor._utilities.IsDocumentUtilityOpen)
                await editor.AccessibilityFocus.FocusByIdAsync(DockElementIds.PanelHeadingId(BrowserDockPanels.DocumentJsonId), preventScroll: true).ConfigureAwait(continueOnCapturedContext: true);
            else return false;
            return true;
        }

        private ElementReference? ResolveElement(FocusTarget target)
        {
            if (!editor._ready) return target == FocusTarget.Start ? editor._startupGate?.StartButton : null;
            return target switch
            {
                FocusTarget.Configure when editor._activeWorkflowStage == WorkspaceStage.Configure => editor._configurePanel?.SectionHeading,
                FocusTarget.Review when editor._activeWorkflowStage == WorkspaceStage.Review => editor._reviewPanel?.Heading,
                FocusTarget.Files when editor.IsFilesSurfaceActive => editor._filesPanel?.Heading,
                _ => ResolveControl(target)
            };
        }

        private ElementReference? ResolveControl(FocusTarget target) => target switch
        {
            FocusTarget.TransferReview when editor._transferReview is not null => editor._nextActionsPanel?.ReviewHeading,
            FocusTarget.Consent => editor._trustPrivacyPanel?.ConsentCheckbox,
            FocusTarget.Import => editor._importDockPanel?.FileInputElement,
            FocusTarget.Output when editor.OutputSelector is not null => editor._outputControl,
            FocusTarget.Context when editor.CurrentForm!.ConfigurationContext is not null => editor._contextControl,
            FocusTarget.DeveloperDestination when editor._utilities.IsDocumentUtilityOpen && editor._deployment.DeveloperArtifacts.Length > 1 => editor._developerDestinationControl,
            _ => null
        };
    }
}
