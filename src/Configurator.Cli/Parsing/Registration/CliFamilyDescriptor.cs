namespace Configurator.Cli.Parsing.Registration;

internal sealed record CliFamilyDescriptor(string Name, IReadOnlyList<CliOperationDescriptor> Operations, bool IsRoot = false);
