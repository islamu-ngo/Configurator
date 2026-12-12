namespace Configurator.Browser.Models;

/// <summary>Reports worker-confirmed complete app preload separately from installed offline capability and waiting updates.</summary>
internal sealed record BrowserOfflineState
{
    public required bool AppPrepared { get; init; }
    public required bool OfflineReady { get; init; }
    public required bool Online { get; init; }
    public bool UpdateWaiting { get; init; }
}
