using Spectre.Console.Cli;

namespace Configurator.Cli.Parsing.Settings;

internal class CatalogueListSettings : DefinitionSettings, ICliDryRunSettings
{
    [CommandOption("--output <PATH>")]
    public string? Output { get; set; }

    [CommandOption("--dry-run")]
    public bool DryRun { get; set; }

    protected override string? ValidateValues() => base.ValidateValues() ?? ValidateOutput(Output, !DryRun);
}
