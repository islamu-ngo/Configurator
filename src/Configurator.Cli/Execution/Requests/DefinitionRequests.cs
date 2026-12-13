namespace Configurator.Cli.Execution.Requests;

internal sealed record DefinitionInitRequest
{
    internal string? Root { get; init; }
    internal string? Output { get; init; }
    internal string? Format { get; init; }
    internal string? ProjectId { get; init; }
    internal string? ProjectName { get; init; }
    internal string? ApplicationVersion { get; init; }
    internal string? ForkFrom { get; init; }
    internal string? FromEnvExample { get; init; }
    internal string? FromSchema { get; init; }
    internal string? FromEnvSchema { get; init; }
    internal string? EnvironmentDialect { get; init; }
    internal string? OnUnsupported { get; init; }
    internal bool AcceptBoundedSemantics { get; init; }
}

internal record DefinitionSourceRequest
{
    internal string? Root { get; init; }
    internal string? Source { get; init; }
}

internal record DefinitionAnchorRequest : DefinitionSourceRequest
{
    internal string? Against { get; init; }
}

internal sealed record DefinitionBuildRequest : DefinitionAnchorRequest
{
    internal string? Output { get; init; }
    internal string? IdMap { get; init; }
}

internal sealed record DefinitionReviseRequest : DefinitionAnchorRequest
{
    internal string? Output { get; init; }
}

internal sealed record DefinitionLintRequest : DefinitionAnchorRequest
{
    internal bool Strict { get; init; }
    internal bool Quality { get; init; }
}

internal sealed record DefinitionFixtureRequest : DefinitionSourceRequest
{
    internal required string Fixtures { get; init; }
}

internal sealed record DefinitionPageRequest : DefinitionSourceRequest
{
    internal int Offset { get; init; }
    internal int Limit { get; init; }
    internal string? ExpectedDetailDigest { get; init; }
    internal string? Tag { get; init; }
}

internal sealed record AnswerSchemaRequest(string Definition, string? Output, bool DryRun, string? Tag);
