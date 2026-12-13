namespace Configurator.Desktop.Contracts;

/// <summary>Explicit transfer of a secret to the native clipboard; callers retain their workspace on failure.</summary>
internal interface ISecretClipboardService
{
    Task<bool> CopyAsync(string value);
}
