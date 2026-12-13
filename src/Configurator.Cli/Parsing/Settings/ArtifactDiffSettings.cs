using Spectre.Console.Cli;

namespace Configurator.Cli.Parsing.Settings;

internal sealed class ArtifactDiffSettings : ArtifactInputSettings
{
    [CommandOption("--baseline <PATH>")]
    public string? Baseline { get; set; }

    protected override string? ValidateRequired() =>
        base.ValidateRequired() ?? (string.IsNullOrEmpty(Baseline) ? "baseline-required" : null);

    protected override string? ValidateValues() => base.ValidateValues() ?? ValidateStdin(Input, Baseline, Answers);
}

