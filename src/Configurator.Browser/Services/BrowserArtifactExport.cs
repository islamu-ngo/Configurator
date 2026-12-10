namespace Configurator.Browser.Services;

using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

/// <summary>Owns current private export bytes and revokes browser capabilities on invalidation.</summary>
public sealed class BrowserArtifactExport(IJSRuntime javascript) : IAsyncDisposable
{
    /// <summary>Copies a non-secret public token (such as a schema wire key) through the same bounded clipboard bridge and zeroes transient bytes.</summary>
    public static async ValueTask CopyPublicTextAsync(IJSRuntime javascript, string value)
    {
        ArgumentNullException.ThrowIfNull(javascript);
        if (string.IsNullOrEmpty(value)) return;
        await using var export = new BrowserArtifactExport(javascript);
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        try
        {
            export.SetOutput(bytes);
            await export.CopyAsync();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
    private byte[] _bytes = [];
    private long _generation;
    private long _openedGeneration = -1;
    private readonly string _id = Guid.NewGuid().ToString("N");
    private IJSObjectReference? _module;
    private Task<IJSObjectReference?>? _moduleLoading;
    private readonly List<Task<bool>> _exposures = [];
    private bool _disposed;

    public bool HasOutput => _bytes.Length > 0 && !_disposed;

    public void SetOutput(ReadOnlyMemory<byte> bytes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ++_generation;
        CryptographicOperations.ZeroMemory(_bytes);
        _bytes = bytes.ToArray();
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
        IJSObjectReference imported = await javascript.InvokeAsync<IJSObjectReference>("import", "./js/browser-artifacts.js");
        if (_disposed) { await imported.DisposeAsync(); return null; }
        _module = imported;
        await imported.InvokeVoidAsync("register", _id);
        return imported;
    }

    private async Task<bool> ExposeCoreAsync(string action, object[] arguments, CancellationToken authority)
    {
        long generation = _generation;
        try
        {
            IJSObjectReference? module = await (_moduleLoading ??= LoadModuleAsync());
            if (_disposed || module is null || generation != _generation || !HasOutput || authority.IsCancellationRequested) return false;
            // JS rejects a late opening after its generation has been revoked.
            if (_openedGeneration != generation)
            {
                await module.InvokeVoidAsync("open", _id, generation, _bytes);
                _openedGeneration = generation;
            }
            if (_disposed || generation != _generation || authority.IsCancellationRequested) return false;
            bool exposed = await module.InvokeAsync<bool>(action, new object[] { _id, generation }.Concat(arguments).ToArray());
            return !_disposed && generation == _generation && !authority.IsCancellationRequested && exposed;
        }
        catch (JSException) { return false; }
    }

    public async ValueTask InvalidateAsync()
    {
        ++_generation;
        CryptographicOperations.ZeroMemory(_bytes);
        _bytes = [];
        if (_module is not null)
            try { await _module.InvokeVoidAsync("invalidate", _id, _generation); }
            catch (JSException) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        try { await InvalidateAsync(); }
        finally
        {
            if (_module is not null)
            {
                try
                {
                    await Task.WhenAll(_exposures.ToArray());
                    try { await _module.InvokeVoidAsync("release", _id); }
                    catch (JSException) { }
                }
                finally
                {
                    try { await _module.DisposeAsync(); }
                    catch (JSException) { }
                }
            }
            _exposures.Clear();
        }
    }
}
