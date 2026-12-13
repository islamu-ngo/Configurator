namespace Configurator.Desktop.Platform.Clipboard;

using Avalonia.Input.Platform;
using Configurator.Core;
using Configurator.Desktop.Contracts;

internal sealed class AvaloniaSecretClipboardService(Func<IClipboard?> clipboard) : ISecretClipboardService
{
    public async Task<bool> CopyAsync(string value)
    {
        try
        {
            if (clipboard() is not { } target) return false;
            await target.SetTextAsync(value).ConfigureAwait(continueOnCapturedContext: true);
            return true;
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: Return a failed copy to the command rather than surface clipboard-provider details during a secret copy.
            return false;
        }
    }
}
