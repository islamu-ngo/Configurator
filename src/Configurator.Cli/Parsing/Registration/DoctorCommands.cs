namespace Configurator.Cli.Parsing.Registration;

internal static class DoctorCommands
{
    internal static CliFamilyDescriptor Descriptor { get; } = CliCommandRegistry.Root(
        CliCommandRegistry.Operation<DoctorSettings>("doctor", static (settings, execution, _) =>
            Task.FromResult(CliDiscoveryHandlers.Doctor(requiresProtectedWrite: settings.Require is { Length: > 0 }, protectedWriteAvailable: execution.ProtectedWriteAvailable()))));
}
