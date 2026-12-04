namespace Configurator.Cli.Commands;

internal static class ArtifactCommands
{
    internal static CliFamilyDescriptor Descriptor { get; } = CliCommandRegistry.Family(
        "artifact",
        CliCommandRegistry.Operation<LocalCreateSettings>("create"),
        CliCommandRegistry.Operation<LocalInputSettings>("validate"),
        CliCommandRegistry.Operation<ArtifactDiffSettings>("diff"),
        CliCommandRegistry.Operation<LocalInputSettings>("coverage"),
        CliCommandRegistry.Operation<ArtifactImportSettings>("import"),
        CliCommandRegistry.Operation<ArtifactInputSettings>("check-existing"),
        CliCommandRegistry.Operation<ArtifactCompareSettings>("compare"),
        CliCommandRegistry.Operation<ArtifactOutputSettings>("prefill"),
        CliCommandRegistry.Operation<LocalBundleCheckSettings>("bundle-check"),
        CliCommandRegistry.Operation<BundleOutputSettings>("bundle-create"));
}
