namespace Configurator.Browser.Services.Accessibility;

using Microsoft.JSInterop;

/// <summary>Manages programmatic focus transitions and modal focus restoration across Browser components.</summary>
internal sealed class AccessibilityFocusService(IJSRuntime jsRuntime) : IAsyncDisposable
{
    private IJSObjectReference? _module;
    private bool _disposed;

    public async Task FocusAsync(string cssSelector, bool preventScroll = false)
    {
        if (_disposed || string.IsNullOrWhiteSpace(cssSelector)) return;
        try
        {
            IJSObjectReference module = await GetModuleAsync().ConfigureAwait(continueOnCapturedContext: true);
            await module.InvokeVoidAsync("setFocus", cssSelector, preventScroll).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (JSException)
        {
            // Browser focus interop must not interrupt interactive navigation.
        }
    }

    public async Task FocusByIdAsync(string elementId, bool preventScroll = false)
    {
        if (_disposed || string.IsNullOrWhiteSpace(elementId)) return;
        try
        {
            IJSObjectReference module = await GetModuleAsync().ConfigureAwait(continueOnCapturedContext: true);
            await module.InvokeVoidAsync("setFocusById", elementId, preventScroll).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (JSException)
        {
        }
    }

    public Task FocusMainContentAsync() => FocusByIdAsync("main-content");

    public async Task FocusOnNavigateAsync()
    {
        if (_disposed) return;
        try
        {
            IJSObjectReference module = await GetModuleAsync().ConfigureAwait(continueOnCapturedContext: true);
            await module.InvokeVoidAsync("focusOnNavigate").ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (JSException)
        {
        }
    }

    public async Task SaveFocusAsync(string scope = "default")
    {
        if (_disposed) return;
        try
        {
            IJSObjectReference module = await GetModuleAsync().ConfigureAwait(continueOnCapturedContext: true);
            await module.InvokeVoidAsync("saveActiveElement", scope).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (JSException)
        {
        }
    }

    public async Task RestoreFocusAsync(string? fallbackSelector = null, bool preventScroll = false, string scope = "default")
    {
        if (_disposed) return;
        try
        {
            IJSObjectReference module = await GetModuleAsync().ConfigureAwait(continueOnCapturedContext: true);
            await module.InvokeVoidAsync("restoreFocus", fallbackSelector, preventScroll, scope).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (JSException)
        {
        }
    }

    public async Task<string> GetPreferredMotionAsync()
    {
        if (_disposed) return "no-preference";
        try
        {
            IJSObjectReference module = await GetModuleAsync().ConfigureAwait(continueOnCapturedContext: true);
            return await module.InvokeAsync<string>("getPreferredMotion").ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (JSException)
        {
            return "no-preference";
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        if (_module is not null)
        {
            try
            {
                await _module.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
            }
            catch (JSDisconnectedException)
            {
            }
        }
    }

    private async Task<IJSObjectReference> GetModuleAsync()
    {
        _module ??= await jsRuntime.InvokeAsync<IJSObjectReference>("import", "./js/accessibility.js").ConfigureAwait(continueOnCapturedContext: true);
        return _module;
    }
}
