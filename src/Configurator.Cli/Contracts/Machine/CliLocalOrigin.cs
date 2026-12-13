namespace Configurator.Cli.Contracts.Machine;

using Configurator.Core.Definitions.Authoring;

/// <summary>Fixed local scope and counted parser transformations, never a release receipt.</summary>
internal sealed record CliLocalOrigin
{
    public required string Profile { get; init; }
    public required string Dialect { get; init; }
    public required IReadOnlyList<EnvSchemaLoss> Losses { get; init => field = Array.AsReadOnly(value.ToArray()); }
    public required int UninitializedManualInputs { get; init; }
    public required IReadOnlyList<string> ArtifactIds { get; init => field = Array.AsReadOnly(value.ToArray()); }
    public required bool DraftRequested { get; init; }
}
