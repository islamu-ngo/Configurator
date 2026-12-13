namespace Configurator.Cli.Parsing.Registration;

internal static class SchemaCommands
{
    internal static CliFamilyDescriptor Descriptor { get; } = CliCommandRegistry.Family(
        "schema",
        CliCommandRegistry.Operation<SchemaListSettings>("list", static (_, _, _) => Task.FromResult(CliDiscoveryHandlers.SchemaList())),
        CliCommandRegistry.Operation<SchemaExportSettings>("export", static (settings, execution, token) =>
            CliDiscoveryHandlers.SchemaExportAsync(new(SchemaKind: settings.Kind, Output: settings.Output, settings.DryRun),
                execution, execution.Ledger, token)));
}
