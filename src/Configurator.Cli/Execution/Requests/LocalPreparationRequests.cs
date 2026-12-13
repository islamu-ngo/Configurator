using Configurator.Core.Dotenv;

namespace Configurator.Cli.Execution.Requests;

internal sealed record LocalSource(string? Path, EnvironmentDestinationDialect Dialect);
internal sealed record LocalPreparationRequest
{
    internal required LocalSource Source { get; init; }
    internal required string Input { get; init; }
    internal required string InputRevision { get; init; }
    internal required string[] Artifacts { get; init; }
    internal ArtifactDestination? Destination { get; init; }
    internal bool Bundle { get; init; }
    internal bool Draft { get; init; }
    internal bool DryRun => Destination?.DryRun == true;
    internal string? Output => Destination?.Output;
}
