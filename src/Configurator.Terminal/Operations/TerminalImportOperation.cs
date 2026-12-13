namespace Configurator.Terminal.Operations;

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Configurator.Artifacts;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using global::Terminal.Gui.App;

internal enum TerminalImportMode { Import, Compare, AdoptComparison }

/// <summary>Owns physical input and cooperative comparison or adoption until cleanup on the current UI owner.</summary>
internal sealed class TerminalImportOperation : IDisposable
{
    private readonly object _gate = new();
    private readonly DefinitionFormModel _form;
    private readonly Func<string, CancellationToken, Task<ReadOnlyMemory<byte>>>? _read;
    private readonly Func<string, Stream> _openRead;
    private readonly Action<Action> _dispatch;
    private readonly Func<CancellationToken, ValueTask> _cooperativeYield;
    private Attempt? _active;
    private long _generation;
    private bool _disposed;
    private Task _completion = Task.CompletedTask;

    internal TerminalImportOperation(DefinitionFormModel form, Action<Action> dispatch,
        Func<string, CancellationToken, Task<ReadOnlyMemory<byte>>>? read = null,
        Func<string, Stream>? openRead = null,
        Func<CancellationToken, ValueTask>? cooperativeYield = null)
    {
        _form = form;
        _dispatch = dispatch;
        _read = read;
        _cooperativeYield = cooperativeYield ?? (_ => ValueTask.CompletedTask);
        _openRead = openRead ?? (path => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            4096, FileOptions.Asynchronous | FileOptions.SequentialScan));
    }

    internal bool StartAdoption(string artifactId)
    {
        lock (_gate)
        {
            if (_disposed || _active is not null) return false;
            var attempt = new Attempt(++_generation, artifactId, _form.InputRevision, _form.Definition, TerminalImportMode.AdoptComparison);
            _active = attempt;
            _completion = RunAsync(attempt, null);
            Observe(_completion);
            return true;
        }
    }

    internal event EventHandler<TerminalImportResult>? Settled;
    internal bool IsBusy { get { lock (_gate) return _active is not null; } }
    internal Task Completion { get { lock (_gate) return _completion; } }

    internal bool Start(string path, string artifactId, TerminalImportMode mode = TerminalImportMode.Import)
    {
        if (mode is not (TerminalImportMode.Import or TerminalImportMode.Compare)) return false;
        lock (_gate)
        {
            if (_disposed || _active is not null) return false;
            _form.ClearImportComparison();
            var attempt = new Attempt(++_generation, artifactId, _form.InputRevision, _form.Definition, mode);
            _active = attempt;
            _completion = RunAsync(attempt, path);
            Observe(_completion);
            return true;
        }
    }

    internal Task RequestCancellationAsync()
    {
        lock (_gate)
        {
            _generation++;
            _form.ClearImportComparison();
            if (_active is not { } attempt || attempt.Retiring) return Task.CompletedTask;
            if (!attempt.Source.IsCancellationRequested)
            {
                attempt.Cancellation = attempt.Source.CancelAsync();
                Observe(attempt.Cancellation);
            }
            if (!attempt.Applying) attempt.Dispatched.TrySetResult();
            return attempt.Cancellation;
        }
    }

    private async Task RunAsync(Attempt attempt, string? path)
    {
        var result = new TerminalImportResult(IsCurrent: true, Succeeded: false, "import-failed");
        try
        {
            if (attempt.Mode != TerminalImportMode.AdoptComparison)
                await ReadAsync(attempt, path!).ConfigureAwait(continueOnCapturedContext: false);
            lock (_gate)
            {
                if (!IsCurrent(attempt))
                {
                    result = result with { IsCurrent = false };
                    return;
                }
            }
            if (TryDispatch(() => Observe(ApplyAsync(attempt))))
                await attempt.Dispatched.Task.ConfigureAwait(continueOnCapturedContext: false);
            result = attempt.Result;
        }
        catch (OperationCanceledException) when (attempt.Token.IsCancellationRequested) { }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or DefinitionException)
        {
            // Containment reason: Return an operation-scoped import failure code without exposing the selected path or contents.
            lock (_gate)
                result = new(IsCurrent(attempt), Succeeded: false, exception is InvalidDataException ? "import-size-invalid"
                    : exception is UnauthorizedAccessException ? "import-access-denied" : "import-read-failed");
        }
        finally
        {
            await RetireAsync(attempt, result).ConfigureAwait(continueOnCapturedContext: false);
        }
    }

    private async Task ReadAsync(Attempt attempt, string path)
    {
        if (_read is null)
        {
            attempt.Input = await BoundedFileInput.ReadAsync(() => new ValueTask<Stream>(_openRead(path)),
                CompositionLimits.DefaultAggregateSourceBytes, attempt.Token).ConfigureAwait(continueOnCapturedContext: false);
            attempt.Bytes = attempt.Input.Bytes;
        }
        else
        {
            // Injected external readers may also block before their first asynchronous suspension.
            attempt.Bytes = await Task.Run(() => _read(path, attempt.Token), attempt.Token).ConfigureAwait(continueOnCapturedContext: false);
        }
        if (attempt.Bytes.Length is < 1 or > CompositionLimits.DefaultAggregateSourceBytes)
            throw new InvalidDataException();
    }

    private async Task RetireAsync(Attempt attempt, TerminalImportResult result)
    {
        Clear(attempt.Bytes);
        attempt.Input?.Dispose();
        attempt.Bytes = ReadOnlyMemory<byte>.Empty;
        Task cancellation;
        lock (_gate)
        {
            attempt.Retiring = true;
            cancellation = attempt.Cancellation;
        }
        try { await cancellation.ConfigureAwait(continueOnCapturedContext: false); }
        finally
        {
            attempt.Source.Dispose();
            lock (_gate)
                if (ReferenceEquals(objA: _active, objB: attempt)) _active = null;
            TerminalImportResult settled = result;
            TryDispatch(() =>
            {
                lock (_gate)
                {
                    if (_disposed) return;
                    if (attempt.Generation != _generation) settled = settled with { IsCurrent = false };
                }
                Settled?.Invoke(this, settled);
            });
        }
    }

    private async Task ApplyAsync(Attempt attempt)
    {
        Exception? failure = null;
        try
        {
            lock (_gate)
            {
                if (!IsCurrent(attempt)) return;
                attempt.Applying = true;
            }
            if (attempt.Mode != TerminalImportMode.AdoptComparison)
            {
                DefinitionImportComparisonResult compared = await _form.CompareAsync(attempt.ArtifactId,
                    _ => Task.FromResult(attempt.Bytes), _cooperativeYield, attempt.Token).ConfigureAwait(continueOnCapturedContext: true);
                bool comparisonOnly = attempt.Mode == TerminalImportMode.Compare;
                attempt.Result = new(IsCurrent: true, compared.Succeeded, compared.Code) { IsComparison = comparisonOnly };
                if (!compared.Succeeded || comparisonOnly) return;
            }
            DefinitionImportResult imported = await _form.AdoptImportComparisonAsync(_cooperativeYield, attempt.Token).ConfigureAwait(continueOnCapturedContext: true);
            attempt.Result = new(IsCurrent: true, imported.Succeeded, imported.Code);
        }
        catch (Exception exception)
        {
            // Containment reason: Pass the adoption failure to the dispatch waiter as well as rethrowing it from the apply task.
            failure = exception;
            throw;
        }
        finally
        {
            lock (_gate)
            {
                attempt.Applying = false;
                if (failure is null) attempt.Dispatched.TrySetResult();
                else attempt.Dispatched.TrySetException(failure);
            }
        }
    }

    private bool IsCurrent(Attempt attempt) => !_disposed && ReferenceEquals(objA: _active, objB: attempt)
        && attempt.Generation == _generation && !attempt.Token.IsCancellationRequested
        && attempt.InputRevision == _form.InputRevision && ReferenceEquals(objA: attempt.Definition, objB: _form.Definition);

    private bool TryDispatch(Action callback)
    {
        lock (_gate)
            if (_disposed) return false;
        try { _dispatch(callback); return true; }
        catch (Exception exception) when (exception is NotInitializedException or ObjectDisposedException)
        {
            // Containment reason: Refuse to queue an import callback when the terminal dispatcher is not live.
            return false;
        }
    }

    private static void Clear(ReadOnlyMemory<byte> bytes)
    {
        if (MemoryMarshal.TryGetArray(bytes, out ArraySegment<byte> storage))
            CryptographicOperations.ZeroMemory(storage.AsSpan());
    }

    private static void Observe(Task task) => _ = task.ContinueWith(completed => _ = completed.Exception,
        CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
        TaskScheduler.Default);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            RequestCancellationAsync();
            _disposed = true;
            Settled = null;
        }
    }

    private sealed class Attempt
    {
        internal Attempt(long generation, string artifactId, long revision, PreparationDefinition definition, TerminalImportMode mode)
        {
            Generation = generation;
            ArtifactId = artifactId;
            InputRevision = revision;
            Definition = definition;
            Mode = mode;
            Token = Source.Token;
        }
        internal long Generation { get; }
        internal string ArtifactId { get; }
        internal long InputRevision { get; }
        internal PreparationDefinition Definition { get; }
        internal TerminalImportMode Mode { get; }
        internal CancellationTokenSource Source { get; } = new();
        internal CancellationToken Token { get; }
        internal Task Cancellation { get; set; } = Task.CompletedTask;
        internal BoundedFileInput? Input { get; set; }
        internal bool Retiring { get; set; }
        internal bool Applying { get; set; }
        internal ReadOnlyMemory<byte> Bytes { get; set; }
        internal TaskCompletionSource Dispatched { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TerminalImportResult Result { get; set; } = new(IsCurrent: false, Succeeded: false, "import-stale");
    }
}
