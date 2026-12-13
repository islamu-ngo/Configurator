namespace Configurator.Desktop.ViewModels.Shell;

using CommunityToolkit.Mvvm.Input;
using Configurator.Presentation;

/// <summary>Routes enabled palette choices through the same command gates as the workspace controls.</summary>
internal static class DesktopWorkspaceCommands
{
    internal static void Execute(DesktopShellCommands shell, WorkspaceCommandId id)
    {
        switch (id)
        {
            case WorkspaceCommandId.Undo: ExecuteIfEnabled(shell.Workspace.UndoCommand); break;
            case WorkspaceCommandId.Redo: ExecuteIfEnabled(shell.Workspace.RedoCommand); break;
            case WorkspaceCommandId.ToggleNamingMode: ExecuteIfEnabled(shell.Workspace.ToggleNamingModeCommand); break;
            case WorkspaceCommandId.ToggleInspector: shell.ToggleInspector(); break;
            case WorkspaceCommandId.OpenDocumentEditor: shell.OpenDocumentMode(); break;
            case WorkspaceCommandId.OpenShortcutsHelp: shell.OpenShortcutsHelp(); break;
            default: Navigate(shell.Navigation, id); break;
        }
    }

    private static void ExecuteIfEnabled(IRelayCommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
    }

    private static void Navigate(DesktopNavigationViewModel navigation, WorkspaceCommandId id)
    {
        switch (id)
        {
            case WorkspaceCommandId.SwitchToSectionBySection:
                SetLayout(navigation, ConfigureLayoutMode.SectionBySection);
                break;
            case WorkspaceCommandId.SwitchToAllSections:
                if (navigation.Layout.HasWorkspace) SetLayout(navigation, ConfigureLayoutMode.AllSections);
                break;
            case WorkspaceCommandId.SwitchToReview:
                if (navigation.Layout.HasWorkspace) navigation.Layout.Stage = DesktopWorkspaceStage.Review;
                break;
            case WorkspaceCommandId.SwitchToFiles:
                navigation.Layout.Stage = DesktopWorkspaceStage.Open;
                break;
            default:
                Jump(navigation, id);
                break;
        }
    }

    private static void SetLayout(DesktopNavigationViewModel navigation, ConfigureLayoutMode mode)
    {
        navigation.Layout.Stage = DesktopWorkspaceStage.Configure;
        navigation.Layout.IsDocumentOpen = false;
        navigation.Layout.LayoutMode = mode;
    }

    private static void Jump(DesktopNavigationViewModel navigation, WorkspaceCommandId id)
    {
        IRelayCommand? command = id switch
        {
            WorkspaceCommandId.JumpToNextError => navigation.JumpNextErrorCommand,
            WorkspaceCommandId.JumpToNextRequired => navigation.JumpNextRequiredCommand,
            WorkspaceCommandId.JumpToNextUnvisited => navigation.JumpNextUnvisitedCommand,
            _ => null
        };
        if (command?.CanExecute(null) != true) return;
        navigation.Layout.Stage = DesktopWorkspaceStage.Configure;
        command.Execute(null);
    }
}
