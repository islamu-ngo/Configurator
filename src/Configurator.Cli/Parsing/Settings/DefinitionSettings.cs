using Spectre.Console.Cli;

namespace Configurator.Cli.Parsing.Settings;

internal class DefinitionSettings : CliCommandSettings, ICliDetailSettings
{
    [CommandOption("--definition <PATH>")]
    public string? Definition { get; set; }

    [CommandOption("--detail <KIND>")]
    public string? Detail { get; set; }
    [CommandOption("--offset <NUMBER>")]
    public int Offset { get; set; }
    [CommandOption("--limit <NUMBER>")]
    public int Limit { get; set; } = 16;
    [CommandOption("--expected-detail-digest <DIGEST>")]
    public string? ExpectedDetailDigest { get; set; }

    protected override string? ValidateRequired() =>
        base.ValidateRequired() ?? (string.IsNullOrEmpty(Definition) ? "definition-required" : null);

    protected override string? ValidateValues() => base.ValidateValues()
        ?? (Definition == "-" ? "definition-local-file-required" : null)
        ?? ValidateDetail(Detail, offset: Offset, limit: Limit, ExpectedDetailDigest);
}

