using Spectre.Console.Cli;

namespace Configurator.Cli.Commands;

internal sealed class BundleOutputSettings : BundleInputSettings, IEnvSchemaLocalSettings
{
    [CommandOption("--source-format <FORMAT>")] public string? SourceFormat { get; set; }
    [CommandOption("--environment-dialect <DIALECT>")] public string? EnvironmentDialect { get; set; }
    [CommandOption("--output <DIRECTORY>")]
    public string? Output { get; set; }

    [CommandOption("--dry-run")]
    public bool DryRun { get; set; }

    [CommandOption("--draft")]
    public bool Draft { get; set; }

    protected override string? ValidateValues() => base.ValidateValues() ?? ValidateOutput(Output, !DryRun);

    public override CliCommand Bind(string family, string operation, CliMode invocationMode) =>
        base.Bind(family: family, operation: operation, invocationMode) with { Output = Output, DryRun = DryRun, Draft = Draft };
}

