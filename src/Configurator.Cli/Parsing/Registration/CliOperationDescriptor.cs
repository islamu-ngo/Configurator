using Spectre.Console.Cli;

namespace Configurator.Cli.Parsing.Registration;

internal sealed record CliOperationDescriptor
{
    internal required string Name { get; init; }
    internal required Type SettingsType { get; init; }
    internal required IReadOnlyList<CliOptionDescriptor> Options { get; init; }
    internal required Action<IConfigurator<CliCommandSettings>, string, CliCommandRuntime> RegisterBranch { get; init; }
    internal required Action<IConfigurator, string, CliCommandRuntime> RegisterRoot { get; init; }
}

