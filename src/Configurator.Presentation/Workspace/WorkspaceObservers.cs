namespace Configurator.Presentation;

internal static class WorkspaceObservers
{
    internal static void NotifyState(PresentationWorkspace workspace, WorkspaceNotifications notifications,
        Action<string> changing, Action<string> changed)
    {
        List<Action> callbacks = [];
        if (notifications.HasFlag(WorkspaceNotifications.Result)) callbacks.Add(() => changed(nameof(PresentationWorkspace.Result)));
        if (notifications.HasFlag(WorkspaceNotifications.Output)) callbacks.Add(() => changed(nameof(PresentationWorkspace.Output)));
        if (notifications.HasFlag(WorkspaceNotifications.IsBusy)) callbacks.Add(() => changed(nameof(PresentationWorkspace.IsBusy)));
        if (notifications.HasFlag(WorkspaceNotifications.IsTerminated)) callbacks.Add(() => changed(nameof(PresentationWorkspace.IsTerminated)));
        if (notifications.HasFlag(WorkspaceNotifications.IsActive))
        {
            callbacks.Add(() => changing(nameof(PresentationWorkspace.IsActive)));
            callbacks.Add(() => changed(nameof(PresentationWorkspace.IsActive)));
        }
        if ((notifications & (WorkspaceNotifications.IsBusy | WorkspaceNotifications.IsTerminated)) != 0)
        {
            callbacks.Add(workspace.ExecuteCommand.NotifyCanExecuteChanged);
            callbacks.Add(workspace.CancelCommand.NotifyCanExecuteChanged);
        }
        NotifyAll(callbacks);
    }

    internal static void NotifyAll(IEnumerable<Action> notifications)
    {
        List<Exception>? failures = null;
        foreach (Action notification in notifications)
        {
            try { notification(); }
            catch (Exception exception) when (Configurator.Core.ExceptionPolicy.IsRecoverable(exception))
            {
                // Containment reason: Let all workspace callbacks run before rethrowing their failures to the owner.
                (failures ??= []).Add(exception);
            }
        }
        if (failures is { Count: 1 }) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failures[0]);
        if (failures is not null) throw new AggregateException(failures);
    }
}
