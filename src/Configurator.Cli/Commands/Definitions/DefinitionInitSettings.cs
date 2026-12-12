using Spectre.Console.Cli;

namespace Configurator.Cli.Commands;

internal sealed class DefinitionInitSettings : CliCommandSettings
{
    [CommandOption("--root <DIRECTORY>")]
    public string? Root { get; set; }
    [CommandOption("--output <PATH>")]
    public string? Output { get; set; }
    [CommandOption("--format <FORMAT>")]
    public string? Format { get; set; }
    [CommandOption("--project-id <ID>")]
    public string? ProjectId { get; set; }
    [CommandOption("--name <NAME>")]
    public string? Name { get; set; }
    [CommandOption("--application-version <VERSION>")]
    public string? ApplicationVersion { get; set; }
    [CommandOption("--fork-from <PATH>")]
    public string? ForkFrom { get; set; }
    [CommandOption("--from-env-example <PATH>")]
    public string? FromEnvExample { get; set; }
    [CommandOption("--from-schema <PATH>")]
    public string? FromSchema { get; set; }
    [CommandOption("--from-env-schema <PATH>")]
    public string? FromEnvSchema { get; set; }
    [CommandOption("--environment-dialect <DIALECT>")]
    public string? EnvironmentDialect { get; set; }
    [CommandOption("--on-unsupported <POLICY>")]
    public string? OnUnsupported { get; set; }
    [CommandOption("--accept-bounded-semantics")]
    public bool AcceptBoundedSemantics { get; set; }

    protected override string? ValidateRequired() => base.ValidateRequired()
        ?? (ForkFrom is not null
            ? string.IsNullOrEmpty(Output) || FromSchema is not null || FromEnvExample is not null || FromEnvSchema is not null
                ? "definition-fork-options" : null
            : string.IsNullOrEmpty(ProjectId) || string.IsNullOrEmpty(Name) || string.IsNullOrEmpty(ApplicationVersion)
                ? "definition-project-metadata-required" : null);

    protected override string? ValidateValues() => base.ValidateValues() ?? ValidateOutput(Output)
        ?? ValidateScaffold() ?? ValidateEnvironment() ?? ValidateFormat() ?? ValidateForkFormat();

    private string? ValidateScaffold() =>
        (FromSchema is not null && FromEnvExample is not null
            || FromEnvSchema is not null && (FromSchema is not null || FromEnvExample is not null)
            ? "definition-scaffold-conflict" : null)
        ?? (AcceptBoundedSemantics && FromSchema is null ? "definition-schema-required" : null);

    private string? ValidateEnvironment()
    {
        if (FromEnvSchema is null)
            return EnvironmentDialect is not null || OnUnsupported is not null ? "definition-env-schema-required" : null;
        if (FromEnvSchema is "" or "-") return "definition-env-schema-local-path";
        if (EnvironmentDialect is not ("docker-run" or "compose")) return "definition-env-schema-dialect";
        return OnUnsupported is not (null or "fail" or "manual-secret") ? "definition-env-schema-policy" : null;
    }

    private string? ValidateFormat()
    {
        if (Format is null) return null;
        if (Format is not ("yaml" or "json")) return "definition-source-format";
        return Output is not null && IsYaml(Output) != (Format == "yaml") ? "definition-source-format" : null;
    }

    private string? ValidateForkFormat()
    {
        if (ForkFrom is null) return null;
        if (Output is not null && IsYaml(ForkFrom) != IsYaml(Output)) return "definition-source-format";
        return Format is not null && IsYaml(ForkFrom) != (Format == "yaml") ? "definition-source-format" : null;
    }

    private static bool IsYaml(string path) =>
        path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase);

    public override CliCommand Bind(string family, string operation, CliMode invocationMode) =>
        base.Bind(family: family, operation: operation, invocationMode) with
        {
            Root = Root,
            Output = Output,
            Format = Format,
            ProjectId = ProjectId,
            ProjectName = Name,
            ApplicationVersion = ApplicationVersion,
            ForkFrom = ForkFrom,
            FromEnvExample = FromEnvExample,
            FromSchema = FromSchema,
            FromEnvSchema = FromEnvSchema,
            EnvironmentDialect = EnvironmentDialect,
            OnUnsupported = OnUnsupported,
            AcceptBoundedSemantics = AcceptBoundedSemantics
        };
}
