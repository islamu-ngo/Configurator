namespace Configurator.Cli.Execution.Results;

internal sealed record CliPublicationResult(IReadOnlyList<CliPublicationOutcome> Outcomes,
    bool CleanupFailed = false, bool Cancelled = false);

