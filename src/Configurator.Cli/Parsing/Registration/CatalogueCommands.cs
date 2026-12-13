using Configurator.Core.Definitions;

namespace Configurator.Cli.Parsing.Registration;

internal static class CatalogueCommands
{
    internal static CliFamilyDescriptor Descriptor { get; } = CliCommandRegistry.Family(
        "catalogue",
        CliCommandRegistry.Operation<CatalogueListSettings>("list", static (settings, execution, token) =>
            CliCatalogueEnvironmentHandlers.CatalogueAsync(new(settings.Definition!, null, settings.Output, settings.DryRun),
                execution, execution.Ledger, token)),
        CliCommandRegistry.Operation<CatalogueItemSettings>("describe", static (settings, execution, token) =>
            CliCatalogueEnvironmentHandlers.CatalogueAsync(new(settings.Definition!, DefinitionFieldId.Parse(settings.Key!),
                settings.Output, settings.DryRun), execution, execution.Ledger, token)));
}
