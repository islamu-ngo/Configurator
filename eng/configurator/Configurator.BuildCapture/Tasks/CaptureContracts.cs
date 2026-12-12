namespace Configurator.BuildCapture;

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

internal static class CaptureJson
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };
}

// Property order is part of the canonical byte stream used to seal and verify captures.
internal sealed record FileIdentity(string Path, long Length, string Sha256, string Kind);
internal sealed record BuildSetting(string Project, string Name, JsonElement Value);
internal sealed record CapturedParameter(string Name, string Type, JsonElement Value, FileIdentity[] Inputs);
internal sealed record CapturedTransformation(string Parameter, string Path, FileIdentity? Before, FileIdentity After);

internal sealed record CapturedTarget
{
    public required string Id { get; init; }
    public required string Project { get; init; }
    public required string Target { get; init; }
    public required string Outcome { get; init; }
    public required string? Reason { get; init; }
}

internal sealed record CapturedInvocation
{
    public required string Id { get; init; }
    public required string Project { get; init; }
    public required string Target { get; init; }
    public required string Task { get; init; }
    public required FileIdentity Assembly { get; init; }
    public required FileIdentity Recipe { get; init; }
    public required CapturedParameter[] Parameters { get; init; }
    public required string Receipt { get; init; }
    public required CapturedTransformation[] Transformations { get; init; }
    public required bool Succeeded { get; init; }
}

internal sealed record CapturedMove
{
    public required string Invocation { get; init; }
    public required FileIdentity Recipe { get; init; }
    public required string SourcePath { get; init; }
    public required string DestinationPath { get; init; }
    public required FileIdentity Source { get; init; }
    public required FileIdentity Destination { get; init; }
}

internal sealed record CapturedRetirement
{
    public required string Id { get; init; }
    public required string QueryGraph { get; init; }
    public required string GeneratorInvocation { get; init; }
    public required string Surface { get; init; }
    public required string OutputPath { get; init; }
    public required FileIdentity Source { get; init; }
    public required FileIdentity Recipe { get; init; }
}

internal sealed record GeneratorReceipt
{
    public required string Id { get; init; }
    public required string Invocation { get; init; }
    public required FileIdentity Recipe { get; init; }
    public required FileIdentity Executable { get; init; }
    public bool? Succeeded { get; init; }
}

internal sealed record ContractQueryReceipt
{
    public required string QueryGraph { get; init; }
    public required string GeneratorId { get; init; }
    public required string GeneratorInvocation { get; init; }
    public required string Surface { get; init; }
    public required string OutputPath { get; init; }
    public required string PhysicalOutput { get; init; }
    public required FileIdentity Recipe { get; init; }
    public required bool Succeeded { get; init; }
    public FileIdentity? Source { get; init; }
    public required string CaptureRoot { get; init; }
}

internal sealed record TaskParameterContract(string Name, string Type, bool Output);
internal sealed record TaskContract(string Name, string Type, string Assembly, TaskParameterContract[] Parameters);
internal sealed record JsonFactoryValue(string Name, string Type, bool Bound, JsonElement Value);
internal sealed record JsonFactoryTool(string PhysicalPath, FileIdentity Identity);
internal sealed record JsonFactoryPermit(string InputPath, FileIdentity Input, JsonFactoryTool[] Tools);

internal sealed record JsonFactoryBarrier
{
    public required string Id { get; init; }
    public required string Token { get; init; }
    public required string Context { get; init; }
    public required int Thread { get; init; }
    public required FileIdentity Input { get; init; }
    public required FileIdentity[] Tools { get; init; }
    public required CapturedParameter[] Parameters { get; init; }
}

internal sealed record JsonFactoryOutcome(string Id, string Token, bool Succeeded, CapturedParameter[] Outputs);

internal sealed record BuildInputs
{
    public required string SchemaVersion { get; init; }
    public required string SdkVersion { get; init; }
    public required string WorkloadVersion { get; init; }
    public required string Project { get; init; }
    public required string Target { get; init; }
    public required FileIdentity[] Inputs { get; init; }
    public required BuildSetting[] Settings { get; init; }
    public required FileIdentity[] Outputs { get; init; }
    public required FileIdentity[] ProductSourceProjection { get; init; }
    public required string ProductSourceInputsDigest { get; init; }
    public required string BuildRecipeDigest { get; init; }
    public required CapturedInvocation[] Invocations { get; init; }
    public required CapturedTarget[] Targets { get; init; }
    public required string[] RepositoryNamespace { get; init; }
    public required CapturedMove[] MovedInputs { get; init; }
    public required CapturedRetirement[] RetiredInputs { get; init; }
}

internal sealed record CheckExecution
{
    public required string SchemaVersion { get; init; }
    public required string SafeReportHash { get; init; }
    public required string Profile { get; init; }
    public required string Owner { get; init; }
    public required string Scope { get; init; }
    public required string TestCaptureDigest { get; init; }
    public required FileIdentity Executable { get; init; }
    public required FileIdentity[] Dependencies { get; init; }
    public required int CommandExitCode { get; init; }
    public required long Passed { get; init; }
    public required long Failed { get; init; }
    public required long Skipped { get; init; }
    public required string Outcome { get; init; }
    public required string RunnerRid { get; init; }
}

internal sealed record SessionConfiguration
{
    public required string Root { get; init; }
    public required string Project { get; init; }
    public required string Target { get; init; }
    public required string Sdk { get; init; }
    public required string[] Properties { get; init; }
    public required bool HasPackages { get; init; }
    public required string[] RepositoryNamespace { get; init; }
}

internal sealed record Observation
{
    public required string Operation { get; init; }
    public string Path { get; init; } = "";
    public string Kind { get; init; } = "";
    public string? Hash { get; init; }
    public long Length { get; init; }
    public string? Project { get; init; }
    public string? Name { get; init; }
    public JsonElement? Value { get; init; }
}
