namespace Configurator.Browser.Interop.Dom;

using Microsoft.JSInterop;

/// <summary>Gives the browser an opportunity to paint during cooperative workspace operations.</summary>
internal sealed class BrowserOperationYield(Task<IJSObjectReference> rendering)
{
    internal async ValueTask NextAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IJSObjectReference module = await rendering.ConfigureAwait(continueOnCapturedContext: true);
        cancellationToken.ThrowIfCancellationRequested();
        await module.InvokeVoidAsync("nextTask").ConfigureAwait(continueOnCapturedContext: true);
        cancellationToken.ThrowIfCancellationRequested();
    }
}
