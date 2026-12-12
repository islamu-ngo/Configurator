using Configurator.Artifacts;

namespace Configurator.Cli;

internal sealed record CliPublicationOutcome(ProtectedArtifactCommitResult? Result, bool Unknown = false,
    bool DeliveredToStandardOutput = false);
