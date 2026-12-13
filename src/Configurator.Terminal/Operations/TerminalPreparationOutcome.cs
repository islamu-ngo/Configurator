namespace Configurator.Terminal.Operations;

using Configurator.Presentation;

internal enum TerminalPreparationCode
{
    Ready,
    Invalid,
    Cancelled,
    Retired,
    Failed
}

internal sealed record TerminalPreparationOutcome
{
    internal required TerminalPreparationCode Code { get; init; }
    internal long InputRevision { get; init; }
    internal long Generation { get; init; }
    internal int ArtifactCount { get; init; }
    internal DefinitionOutputExportContext? ExportContext { get; init; }
    internal LocalPreparationReceipt? LocalReceipt { get; init; }
    internal CancellationToken CancellationToken { get; init; }
}
