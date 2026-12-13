namespace Configurator.Cli.Parsing.Registration;

internal static class DiscoveryCommands
{
    internal static CliFamilyDescriptor Descriptor { get; } = CliCommandRegistry.Root(
        CliCommandRegistry.Operation<InfoSettings>("info", static (_, execution, _) =>
            Task.FromResult(CliDiscoveryHandlers.Info(execution.ProtectedWriteAvailable()))));
}
