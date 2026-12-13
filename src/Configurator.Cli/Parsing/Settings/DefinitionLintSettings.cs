using Spectre.Console.Cli;

namespace Configurator.Cli.Parsing.Settings;

/// <summary>Options for <c>definition lint</c>; <c>--quality</c> adds authoring quality advisories and <c>--strict</c> fails with Data when diagnostics exist.</summary>
internal sealed class DefinitionLintSettings : DefinitionSourceSettings
{
    [CommandOption("--quality")]
    public bool Quality { get; set; }

    [CommandOption("--strict")]
    public bool Strict { get; set; }
}
