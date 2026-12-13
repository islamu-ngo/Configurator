using Spectre.Console.Cli;

namespace Configurator.Cli.Parsing.Settings;

internal sealed class SchemaExportSettings : CliCommandSettings, ICliDryRunSettings
{
    [CommandOption("--kind <KIND>")]
    public string Kind { get; set; } = "authoring";

    [CommandOption("--output <PATH>")]
    public string? Output { get; set; }

    [CommandOption("--dry-run")]
    public bool DryRun { get; set; }

    protected override string? ValidateValues() => base.ValidateValues()
        ?? (!CliDiscoveryHandlers.IsSupportedSchemaKind(Kind) ? "schema-kind-unknown" : null)
        ?? ValidateOutput(Output, required: false);
}
