namespace Configurator.Browser.Interop.Storage;

using Microsoft.JSInterop;

/// <summary>Owns the public PWA module, including a subscription that may settle after retirement.</summary>
internal sealed class BrowserOfflineStorage(IJSRuntime javascript) : IAsyncDisposable
{
    private IJSObjectReference? _module;
    private DotNetObjectReference<BrowserOfflineStorage>? _reference;
    private Task? _subscribing;
    private long? _subscription;
    private Action<bool>? _notify;
    private bool _disposed;

    public bool IsLoaded => _module is not null;

    public async ValueTask<BrowserOfflineState?> InitializeAsync()
    {
        if (_disposed) return null;
        try
        {
            _module ??= await javascript.InvokeAsync<IJSObjectReference>("import", "./pwa-lifecycle.js").ConfigureAwait(continueOnCapturedContext: true);
            return await InvokeAsync<BrowserOfflineState?>("initialize").ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (JSException) { return null; }
    }

    public Task SubscribeAsync(Action<bool> notify)
    {
        if (_disposed || _subscription is not null) return Task.CompletedTask;
        if (_subscribing is { IsCompleted: false }) return _subscribing;
        _notify = notify;
        return _subscribing = SubscribeAsync();
    }

    private async Task SubscribeAsync()
    {
        _reference ??= DotNetObjectReference.Create(this);
        try
        {
            _subscription = await _module!.InvokeAsync<long>("subscribeConnectivity", _reference).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (JSException) { }
    }

    [JSInvokable]
    public void ConnectivityChanged(bool online) => _notify?.Invoke(online);

    public ValueTask<BrowserOfflineState?> RetryAsync() => InvokeAsync<BrowserOfflineState?>("retryInitialize");

    public ValueTask<bool> BeginWorkspaceAsync(long generation) => InvokeAsync<bool>("beginWorkspace", generation);

    public async ValueTask EndWorkspaceAsync(long generation)
    {
        if (_module is null) return;
        try { await _module.InvokeVoidAsync("endWorkspace", generation).ConfigureAwait(continueOnCapturedContext: true); }
        catch (JSException) { }
    }

    public ValueTask<string?> RetainAsync(string digest, byte[] bytes) => InvokeAsync<string?>("retainDefinition", digest, bytes);
    public ValueTask<bool> DeleteAsync(string digest) => InvokeAsync<bool>("deleteDefinition", digest);
    public ValueTask<byte[]?> ReadAsync(string digest) => InvokeAsync<byte[]?>("readDefinition", digest);
    public ValueTask<string[]?> ReadDigestsAsync() => InvokeAsync<string[]?>("retainedDigests");

    private async ValueTask<T> InvokeAsync<T>(string identifier, params object?[] args)
    {
        if (_module is null || _disposed) return default!;
        try { return await _module.InvokeAsync<T>(identifier, args).ConfigureAwait(continueOnCapturedContext: true); }
        catch (JSException) { return default!; }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _notify = null;
        try
        {
            if (_subscribing is not null) await _subscribing.ConfigureAwait(continueOnCapturedContext: true);
            if (_module is null) return;
            if (_subscription is { } subscription)
            {
                try { await _module.InvokeVoidAsync("unsubscribeConnectivity", subscription).ConfigureAwait(continueOnCapturedContext: true); }
                catch (JSException) { }
            }
            await _module.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { _reference?.Dispose(); }
    }
}
