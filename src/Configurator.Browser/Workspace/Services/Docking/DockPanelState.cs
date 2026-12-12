namespace Configurator.Browser.Services.Docking;

public sealed record DockPanelState
{
    public required DockPanelId Id { get; init; }
    public required bool IsOpen { get; init; }
    public required DockMode Mode { get; init; }
    public required int Width { get; init; }
    public required int Order { get; init; }
    public required bool IsActive { get; init; }
}
