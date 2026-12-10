using Configurator.Core.Definitions;
using Spectre.Console.Cli;

namespace Configurator.Cli.Commands;

/// <summary>
/// Options for <c>definition answer-schema</c>. Only a public definition is read; there is deliberately no answer,
/// input or workspace option, so private values cannot reach the generated editor schema.
/// </summary>
internal sealed class DefinitionAnswerSchemaSettings : DefinitionSettings, IEnvSchemaLocalSettings
{
    [CommandOption("--source-format <FORMAT>")] public string? SourceFormat { get; set; }
    [CommandOption("--environment-dialect <DIALECT>")] public string? EnvironmentDialect { get; set; }
    [CommandOption("--output <PATH>")]
    public string? Output { get; set; }

    [CommandOption("--dry-run")]
    public bool DryRun { get; set; }

    [CommandOption("--tag <SLUG>")]
    public string? Tag { get; set; }

    protected override string? ValidateValues() => base.ValidateValues()
        ?? (Tag is not null && !DefinitionTags.IsSlug(Tag) ? "tag-invalid" : ValidateOutput(Output, !DryRun));

    public override CliCommand Bind(string family, string operation, CliMode invocationMode) =>
        base.Bind(family: family, operation: operation, invocationMode) with { Output = Output, DryRun = DryRun, Tag = Tag };
}
