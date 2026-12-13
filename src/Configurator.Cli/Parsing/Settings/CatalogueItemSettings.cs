using Configurator.Core.Definitions;
using Spectre.Console.Cli;

namespace Configurator.Cli.Parsing.Settings;

internal sealed class CatalogueItemSettings : CatalogueListSettings
{
    [CommandOption("--key <ID>")]
    public string? Key { get; set; }

    protected override string? ValidateRequired() =>
        base.ValidateRequired() ?? (string.IsNullOrEmpty(Key) ? "key-required" : null);

    protected override string? ValidateValues() => base.ValidateValues()
        ?? (Key is not null && !DefinitionFieldId.TryParse(Key, out _) ? "catalogue-key-invalid" : null);
}

