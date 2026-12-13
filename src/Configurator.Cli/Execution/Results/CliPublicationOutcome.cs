using Configurator.Artifacts;

namespace Configurator.Cli.Execution.Results;

internal sealed record CliPublicationOutcome(ProtectedArtifactCommitResult? Result, bool Unknown = false,
    bool DeliveredToStandardOutput = false);
