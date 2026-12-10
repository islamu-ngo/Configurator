namespace Configurator.Presentation;

/// <summary>Collects notifications under the form's mutation gate for delivery after the gate releases.</summary>
internal sealed class DefinitionFormNotificationBatch
{
    private List<Action> _pending = [];

    internal void Enqueue(Action notification) => _pending.Add(notification);

    internal List<Action> TakePending()
    {
        List<Action> notifications = _pending;
        _pending = [];
        return notifications;
    }

    internal static void Deliver(List<Action> notifications)
    {
        List<Exception>? failures = null;
        foreach (Action notification in notifications)
        {
            try { notification(); }
            catch (Exception exception)
            {
                // Containment reason: Deliver the rest of the mutation's notifications after a subscriber fails, then propagate the collected failures.
                (failures ??= []).Add(exception);
            }
        }
        if (failures is not null) throw new AggregateException(failures);
    }
}
