namespace Configurator.Cli.Contracts.Machine;

internal sealed record CliMachineInvocation(string CommandFamily, string Operation, string Mode);
