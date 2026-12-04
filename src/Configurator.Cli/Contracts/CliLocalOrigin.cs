namespace Configurator.Cli;

using Configurator.Core.Definitions.Authoring;

/// <summary>Fixed local scope and counted parser transformations, never a release receipt.</summary>
public sealed record CliLocalOrigin(string Profile, string Dialect, IReadOnlyList<EnvSchemaLoss> Losses,
    int UninitializedManualInputs, IReadOnlyList<string> ArtifactIds, bool DraftRequested);
