namespace Configurator.Browser.Components.Editors;

using Configurator.Core.Definitions;
using Configurator.Presentation;

public partial class ConfigurationEditor
{
    private DefinitionOutputExportContext? _outputExportContext;
    private DefinitionTransitionTransferPlan? _transferReview;
    private ConfigurationNextActionsPanel? _nextActionsPanel;

    private sealed class TransitionReview(ConfigurationEditor editor)
    {

        public async Task<bool> ReviewTransitionAsync(string targetOption)
        {
            DefinitionFormModel? owner = editor.CurrentForm;
            if (owner is null || !editor._authority.Ready || !await editor.ResolvePendingAsync().ConfigureAwait(continueOnCapturedContext: true)
                || editor._disposed || !ReferenceEquals(objA: owner, objB: editor.CurrentForm)) return false;
            editor.RetireDeveloper();
            editor._lifetime.RetireView();
            DefinitionTransitionTransferPlan review = owner.ReviewOutputTransition(targetOption);
            if (review.Candidates.Count == 0)
            {
                owner.SelectOutput(targetOption);
                editor._selectedSection = null;
                editor._stages.SelectWorkflowStage(WorkspaceStage.Configure);
                editor._focus.RequestFocus(FocusTarget.Configure);
                return true;
            }
            ++editor._outputChoiceKey;
            editor._transferReview = review;
            editor._focus.RequestFocus(FocusTarget.TransferReview);
            return true;
        }

        public async Task ReviewInlineSuggestionAsync(DefinitionPath target)
        {
            DefinitionFormModel? owner = editor.CurrentForm;
            if (owner is null || !editor._authority.Ready || !await editor.ResolvePendingAsync().ConfigureAwait(continueOnCapturedContext: true)
                || editor._disposed || !ReferenceEquals(objA: owner, objB: editor.CurrentForm)) return;
            editor.RetireDeveloper();
            editor._lifetime.RetireView();
            editor._transferReview = owner.ReviewSuggestion(target);
            editor._focus.RequestFocus(FocusTarget.TransferReview);
        }

        public Task ApplyReviewedTransferAsync(ConfigurationNextActionsPanel.TransferSelection selection)
        {
            DefinitionFormModel? owner = editor.CurrentForm;
            if (editor._disposed || owner is null || !ReferenceEquals(objA: selection.Review, objB: editor._transferReview)) return Task.CompletedTask;
            DefinitionTransferResult result = owner.ApplyTransfer(selection.Review, selection.SelectedIds);
            if (editor._disposed || !ReferenceEquals(objA: owner, objB: editor.CurrentForm)) return Task.CompletedTask;
            if (result.Succeeded)
            {
                // The accepted revision remains authoritative even if a notification observer failed.
                if (owner.InputRevision != result.InputRevision) return Task.CompletedTask;
                if (result.ObserverFailed) editor._formChanges.InputChanged(owner, EventArgs.Empty);
                editor._transferReview = null;
                editor._selectedSection = null;
                editor._stages.SelectWorkflowStage(WorkspaceStage.Configure);
                editor._focus.RequestFocus(FocusTarget.Configure);
                editor._status = new(code: result.Code, resourceKey: selection.SelectedIds.Count == 0 ? "AnswersChangedStatus" : "TransferAppliedStatus");
            }
            else
            {
                editor._lifetime.RetireView();
                editor._status = new(code: result.Code, resourceKey: "TransferRejectedStatus");
                editor._focus.RequestFocus(CurrentStageFocus);
            }
            return Task.CompletedTask;
        }

        public void CancelTransferReview(DefinitionTransitionTransferPlan review)
        {
            if (!ReferenceEquals(objA: review, objB: editor._transferReview)) return;
            editor._lifetime.RetireView();
            editor._focus.RequestFocus(CurrentStageFocus);
        }

        private FocusTarget CurrentStageFocus => editor._activeWorkflowStage switch
        {
            WorkspaceStage.Files => FocusTarget.Files,
            WorkspaceStage.Review => FocusTarget.Review,
            _ => FocusTarget.Configure
        };
    }
}
