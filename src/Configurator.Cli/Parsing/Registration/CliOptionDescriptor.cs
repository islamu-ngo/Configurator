namespace Configurator.Cli.Parsing.Registration;

internal sealed record CliOptionDescriptor(string Name, bool RequiresValue, bool Repeatable);

