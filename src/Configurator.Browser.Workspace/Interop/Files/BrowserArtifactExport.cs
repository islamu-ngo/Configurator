namespace Configurator.Browser.Interop.Files;

using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

/// <summary>Owns current private export bytes and revokes browser capabilities on invalidation.</summary>
internal sealed class BrowserArtifactExport(IJSRuntime javascript, Func<bool>? stillCurrent = null) : IAsyncDisposable
{
    /// <summary>Copies a non-secret public token (such as a schema wire key) through the same bounded clipboard bridge and zeroes transient bytes.</summary>
    public static async ValueTask CopyPublicTextAsync(IJSRuntime javascript, string value)
    {
        ArgumentNullException.ThrowIfNull(javascript);
        if (string.IsNullOrEmpty(value)) return;
        var export = new BrowserArtifactExport(javascript);
        await using var lifetime = export.ConfigureAwait(continueOnCapturedContext: true);
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        try
        {
            export.SetOutput(bytes);
            await export.CopyAsync().ConfigureAwait(continueOnCapturedContext: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
    private byte[] _bytes = [];
    private Func<bool>? _stillCurrent = stillCurrent;
    private CancellationToken _authority;
    private long _generation;
    private long _openedGeneration = -1;
    private readonly string _id = Guid.NewGuid().ToString("N");
    private IJSObjectReference? _module;
    private Task<IJSObjectReference?>? _moduleLoading;
    private readonly List<Task<bool>> _exposures = [];
    private bool _disposed;

    public bool HasOutput => _bytes.Length > 0 && !_disposed && !_authority.IsCancellationRequested && (_stillCurrent?.Invoke() ?? true);

    public void SetOutput(ReadOnlyMemory<byte> bytes, CancellationToken authority = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ++_generation;
        CryptographicOperations.ZeroMemory(_bytes);
        _authority = authority;
        _bytes = authority.IsCancellationRequested ? [] : bytes.ToArray();
    }

    public Task<bool> CopyAsync() => ExposeAsync("copy", default);
    public Task<bool> DownloadAsync(string fileName, string mediaType) =>
        ExposeAsync("download", default, fileName, mediaType);
    internal Task<bool> DownloadAuthorizedAsync(string fileName, string mediaType, CancellationToken authority) =>
        ExposeAsync("download", authority, fileName, mediaType);
    public Task<bool> RevealAsync(ElementReference element) => ExposeAsync("reveal", default, element);

    private Task<bool> ExposeAsync(string action, CancellationToken authority, params object[] arguments)
    {
        if (!HasOutput || authority.IsCancellationRequested) return Task.FromResult(result: false);
        _exposures.RemoveAll(task => task.IsCompleted);
        Task<bool> exposure = ExposeCoreAsync(action, arguments, authority);
        _exposures.Add(exposure);
        return exposure;
    }

    private async Task<IJSObjectReference?> LoadModuleAsync()
    {
        IJSObjectReference imported = await javascript.InvokeAsync<IJSObjectReference>("import", "./js/browser-artifacts.js").ConfigureAwait(continueOnCapturedContext: true);
        if (_disposed) { await imported.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true); return null; }
        _module = imported;
        await imported.InvokeVoidAsync("register", _id).ConfigureAwait(continueOnCapturedContext: true);
        return imported;
    }

    private async Task<bool> ExposeCoreAsync(string action, object[] arguments, CancellationToken authority)
    {
        long generation = _generation;
        try
        {
            IJSObjectReference? module = await (_moduleLoading ??= LoadModuleAsync()).ConfigureAwait(continueOnCapturedContext: true);
            if (_disposed || module is null || generation != _generation || !HasOutput || authority.IsCancellationRequested) return false;
            // JS rejects a late opening after its generation has been revoked.
            if (_openedGeneration != generation)
            {
                await module.InvokeVoidAsync("open", _id, generation, _bytes).ConfigureAwait(continueOnCapturedContext: true);
                if (!CanExpose(generation, authority)) return false;
                _openedGeneration = generation;
            }
            if (!CanExpose(generation, authority)) return false;
            bool exposed = await module.InvokeAsync<bool>(action, new object[] { _id, generation }.Concat(arguments).ToArray()).ConfigureAwait(continueOnCapturedContext: true);
            return CanExpose(generation, authority) && exposed;
        }
        catch (JSException) { return false; }
    }

    private bool CanExpose(long generation, CancellationToken authority) =>
        HasOutput && generation == _generation && !authority.IsCancellationRequested;

    public async ValueTask InvalidateAsync()
    {
        ++_generation;
        CryptographicOperations.ZeroMemory(_bytes);
        _bytes = [];
        _authority = default;
        if (_module is not null)
            try { await _module.InvokeVoidAsync("invalidate", _id, _generation).ConfigureAwait(continueOnCapturedContext: true); }
            catch (JSException) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _stillCurrent = null;
        try { await InvalidateAsync().ConfigureAwait(continueOnCapturedContext: true); }
        finally
        {
            if (_module is not null)
            {
                try
                {
                    await Task.WhenAll(_exposures.ToArray()).ConfigureAwait(continueOnCapturedContext: true);
                    try { await _module.InvokeVoidAsync("release", _id).ConfigureAwait(continueOnCapturedContext: true); }
                    catch (JSException) { }
                }
                finally
                {
                    try { await _module.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true); }
                    catch (JSException) { }
                }
            }
            _exposures.Clear();
            _module = null;
            _moduleLoading = null;
        }
    }
}
