namespace Configurator.Cli;

internal sealed record CliPublicationResult(IReadOnlyList<CliPublicationOutcome> Outcomes,
    bool CleanupFailed = false, bool Cancelled = false);

