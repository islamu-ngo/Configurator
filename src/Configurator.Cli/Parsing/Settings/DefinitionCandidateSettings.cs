using Spectre.Console.Cli;

namespace Configurator.Cli.Parsing.Settings;

internal sealed class DefinitionCandidateSettings : DefinitionSourceSettings, ICliOutputSettings
{
    [CommandOption("--output <PATH>")]
    public string? Output { get; set; }

    protected override string? ValidateValues() => base.ValidateValues() ?? ValidateOutput(Output);
}
