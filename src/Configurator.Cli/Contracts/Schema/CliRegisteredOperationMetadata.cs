namespace Configurator.Cli;


internal sealed record CliRegisteredOperationMetadata(
    string Name,
    IReadOnlyList<string> Options);

