namespace Configurator.Cli;

internal sealed record CliRegisteredCommandMetadata(
    string Name,
    IReadOnlyList<CliRegisteredOperationMetadata> Operations,
    IReadOnlyList<string> Options);

