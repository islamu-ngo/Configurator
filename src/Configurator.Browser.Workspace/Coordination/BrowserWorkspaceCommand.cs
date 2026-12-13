namespace Configurator.Browser.Coordination;

/// <summary>
/// Browser-layer quick action surfaced inside <c>Ctrl+K</c> discovery without polluting
/// shared <c>Configurator.Presentation.WorkspaceCommandId</c> contracts.
/// </summary>
public sealed record BrowserWorkspaceCommand
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string? ShortcutHint { get; init; }
    public required bool IsEnabled { get; init; }
    public required Func<Task> ExecuteAsync { get; init; }
}
