namespace Configurator.Terminal.Views.Windows;

using Configurator.Presentation;
using Configurator.Terminal.Operations;
using Configurator.Terminal.Presenters;
using Configurator.Terminal.Views.Dialogs;
using global::Terminal.Gui.App;

/// <summary>Owns profile and transfer dialogs and retires them before the workbench loses custody.</summary>
internal sealed class TerminalWorkbenchTransitions(TerminalWindow window, TerminalArtifactOperation operation,
    TerminalEditorNavigation navigation, IApplication application, DefinitionProfileActions? profiles, Action<Action> dispatch)
{
    private Action? _retireTransferDialog;
    private Action? _retireProfileDialog;

    internal void RetireTransfer() => _retireTransferDialog?.Invoke();
    internal void RetireProfile() => _retireProfileDialog?.Invoke();

    internal void OpenProfiles()
    {
        if (profiles is null || !window.Publication.Available || !window.CommitField()) return;
        using var dialog = new TerminalProfileDialog(profiles.Target, operation.Form, application, dispatch: dispatch);
        _retireProfileDialog = dialog.Retire;
        try { application.Run(dialog); }
        finally { dialog.Retire(); _retireProfileDialog = null; }
        if (!window.Lifetime.IsInteractive) return;
        window.ShowField(preserveLocation: true);
        if (dialog.TargetOutputRequested) window.SetStage(TerminalWorkbenchStage.FilesAndSave);
        window.FocusInput();
    }

    internal void OpenOutputTasks()
    {
        if (operation.IsPublishing || window.Publication.IsPreparing || !window.CommitField()
            || operation.Form.Definition.Presentation?.OutputSelector is not { }) return;
        using var dialog = new TerminalOutputTasksDialog(operation.Form, application);
        application.Run(dialog);
        if (!window.Lifetime.IsInteractive) return;
        if (dialog.TargetOption is { } target) ReviewTransfer(operation.Form.ReviewOutputTransition(target));
    }

    internal void ReviewInlineTransfer()
    {
        if (operation.IsPublishing || window.Publication.IsPreparing || navigation.Current is null || !window.CommitField()) return;
        ReviewTransfer(operation.Form.ReviewSuggestion(TerminalFieldEditor.EditLocation(navigation.Current, navigation.ItemIndex)));
    }

    internal void ReviewTransfer(DefinitionTransitionTransferPlan review)
    {
        window.Import.CancelImport();
        using var dialog = new TerminalTransferReviewDialog(operation.Form, review, application);
        _retireTransferDialog = dialog.Retire;
        try { application.Run(dialog); }
        finally { _retireTransferDialog = null; }
        if (!window.Lifetime.IsInteractive) return;
        if (dialog.TransferResult?.Succeeded == true)
        {
            navigation.MoveToBoundary(TerminalFieldBoundary.First);
            window.ShowField(preserveLocation: false);
            window.FocusInput();
        }
        window.RefreshCommands();
    }
}
