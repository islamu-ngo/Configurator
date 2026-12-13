namespace Configurator.Cli.Contracts.Machine;


internal sealed record CliHelpView(string Scope, IReadOnlyList<string> CommandPath,
    IReadOnlyList<string> Commands, IReadOnlyList<CliHelpOption> Options);

