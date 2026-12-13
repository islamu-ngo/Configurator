namespace Configurator.Cli.Parsing.Settings;

using Spectre.Console.Cli;

// Register only on the leaf operations which own local preparation, never on a family-wide base.
internal interface IEnvSchemaLocalSettings
{
    string? SourceFormat { get; }
    string? EnvironmentDialect { get; }
}

internal sealed class LocalCheckSettings : DefinitionSourceSettings, IEnvSchemaLocalSettings
{
    [CommandOption("--source-format <FORMAT>")] public string? SourceFormat { get; set; }
    [CommandOption("--environment-dialect <DIALECT>")] public string? EnvironmentDialect { get; set; }
}
internal sealed class LocalInputSettings : ArtifactInputSettings, IEnvSchemaLocalSettings
{
    [CommandOption("--source-format <FORMAT>")] public string? SourceFormat { get; set; }
    [CommandOption("--environment-dialect <DIALECT>")] public string? EnvironmentDialect { get; set; }
}
internal sealed class LocalCreateSettings : ArtifactOutputSettings, IEnvSchemaLocalSettings
{
    [CommandOption("--source-format <FORMAT>")] public string? SourceFormat { get; set; }
    [CommandOption("--environment-dialect <DIALECT>")] public string? EnvironmentDialect { get; set; }
}
internal sealed class LocalBundleCheckSettings : BundleInputSettings, IEnvSchemaLocalSettings
{
    [CommandOption("--source-format <FORMAT>")] public string? SourceFormat { get; set; }
    [CommandOption("--environment-dialect <DIALECT>")] public string? EnvironmentDialect { get; set; }
}
