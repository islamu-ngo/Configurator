namespace Configurator.Browser.Tests;

/// <summary>
/// Keeps renderer and input owners alive until their deliberately overlapping operations settle.
/// Tests release their own gates and check results. Disposal drains unfinished work on early exits.
/// </summary>
internal sealed class PendingBrowserActions : IAsyncDisposable
{
    private readonly List<Task> _started = [];

    internal TTask Start<TTask>(Func<TTask> start) where TTask : Task
    {
        TTask task = start();
        _started.Add(task);
        return task;
    }

    public async ValueTask DisposeAsync()
    {
        Task[] pending = _started.Where(task => !task.IsCompleted).ToArray();
        if (pending.Length != 0)
            await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
    }
}
