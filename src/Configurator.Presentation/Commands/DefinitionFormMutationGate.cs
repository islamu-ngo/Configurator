namespace Configurator.Presentation.Commands;

/// <summary>Settles a nested edit once, detaches its notifications, then delivers them after releasing the gate.</summary>
internal sealed class DefinitionFormMutationGate(Action<string> capture, Action settle)
{
    private List<Action> _pending = [];
    private int _depth;

    internal object SyncRoot { get; } = new();
    internal bool InProgress => _depth != 0;

    internal void Notify(Action notification)
    {
        if (Monitor.IsEntered(SyncRoot)) _pending.Add(notification);
        else notification();
    }

    internal Scope Enter(string? undoLabel)
    {
        Monitor.Enter(SyncRoot);
        ++_depth;
        try
        {
            if (_depth == 1 && undoLabel is not null) capture(undoLabel);
            return new Scope(this);
        }
        catch
        {
            // Containment reason: A failed undo capture must release the monitor before its exception propagates.
            --_depth;
            Monitor.Exit(SyncRoot);
            throw;
        }
    }

    private void Exit()
    {
        List<Action> notifications;
        try
        {
            if (--_depth != 0) return;
            settle();
            notifications = _pending;
            _pending = [];
        }
        finally { Monitor.Exit(SyncRoot); }
        Deliver(notifications);
    }

    internal readonly struct Scope(DefinitionFormMutationGate gate) : IDisposable
    {
        public void Dispose() => gate.Exit();
    }

    private static void Deliver(List<Action> notifications)
    {
        List<Exception>? failures = null;
        foreach (Action notification in notifications)
        {
            try { notification(); }
            catch (Exception exception) when (Configurator.Core.ExceptionPolicy.IsRecoverable(exception))
            {
                // Containment reason: Deliver the rest of the mutation's notifications after a subscriber fails, then propagate the collected failures.
                (failures ??= []).Add(exception);
            }
        }
        if (failures is not null) throw new AggregateException(failures);
    }
}
