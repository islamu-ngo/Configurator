namespace Configurator.Presentation;

internal sealed class OperationLifetime : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _source = new();
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task _cancellation = Task.CompletedTask;
    private bool _retired;

    internal OperationLifetime(Guid operationId, OperationGeneration generation)
    {
        OperationId = operationId;
        Generation = generation;
        Token = _source.Token;
        Observe(_completion.Task);
    }

    internal Guid OperationId { get; }
    internal OperationGeneration Generation { get; }
    internal CancellationToken Token { get; }
    internal Task Completion => _completion.Task;

    internal Task RequestCancellationAsync()
    {
        lock (_gate)
        {
            if (!_retired && !_source.IsCancellationRequested)
            {
                _cancellation = _source.CancelAsync();
                Observe(_cancellation);
            }
            return _cancellation;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task cancellation;
        lock (_gate)
        {
            if (_retired) return;
            _retired = true;
            cancellation = _cancellation;
        }
        try
        {
            await cancellation.ConfigureAwait(continueOnCapturedContext: false);
            _source.Dispose();
            _completion.TrySetResult();
        }
        catch (Exception exception)
        {
            // Containment reason: Dispose the cancellation source and fault the shared retirement task so other waiters observe the same failure.
            _source.Dispose();
            _completion.TrySetException(exception);
            throw;
        }
    }

    internal static async Task DisposeDiscardedOutcomeAsync(Task<PresentationOutcome> pending)
    {
        try { (await pending.ConfigureAwait(continueOnCapturedContext: true)).Dispose(); }
        catch (Exception exception) when ((pending.IsFaulted || pending.IsCanceled) && Configurator.Core.ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: Consume the retired worker's cancellation or fault after its caller has stopped waiting, then retire its lifetime.
            // The cancelled caller no longer owns a result; observing the worker still retires its resources.
        }
    }

    internal static void Observe(Task task) => _ = task.ContinueWith(completed => _ = completed.Exception,
        CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
        TaskScheduler.Default);
}
