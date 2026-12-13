using Spectre.Console.Cli;

namespace Configurator.Cli.Parsing.Settings;

internal sealed class DefinitionBuildSettings : DefinitionSourceSettings, ICliOutputSettings
{
    [CommandOption("--output <PATH>")]
    public string? Output { get; set; }
    [CommandOption("--id-map <PATH>")]
    public string? IdMap { get; set; }

    protected override string? ValidateValues() => base.ValidateValues() ?? ValidateOutput(Output);
}

