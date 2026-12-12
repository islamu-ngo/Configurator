using Configurator.Core.Definitions;
using Spectre.Console.Cli;

namespace Configurator.Cli.Commands;

internal sealed class CatalogueItemSettings : CatalogueListSettings
{
    [CommandOption("--key <ID>")]
    public string? Key { get; set; }

    protected override string? ValidateRequired() =>
        base.ValidateRequired() ?? (string.IsNullOrEmpty(Key) ? "key-required" : null);

    protected override string? ValidateValues() => base.ValidateValues()
        ?? (Key is not null && !DefinitionFieldId.TryParse(Key, out _) ? "catalogue-key-invalid" : null);

    public override CliCommand Bind(string family, string operation, CliMode invocationMode) =>
        base.Bind(family: family, operation: operation, invocationMode) with
        {
            Key = DefinitionFieldId.TryParse(Key, out var key) ? key : null
        };
}

