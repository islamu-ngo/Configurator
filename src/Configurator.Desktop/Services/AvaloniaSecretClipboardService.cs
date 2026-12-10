namespace Configurator.Desktop.Services;

using Avalonia.Input.Platform;

public sealed class AvaloniaSecretClipboardService(Func<IClipboard?> clipboard) : ISecretClipboardService
{
    public async Task<bool> CopyAsync(string value)
    {
        try
        {
            if (clipboard() is not { } target) return false;
            await target.SetTextAsync(value);
            return true;
        }
        catch (Exception)
        {
            // Containment reason: Return a failed copy to the command rather than surface clipboard-provider details during a secret copy.
            return false;
        }
    }
}
