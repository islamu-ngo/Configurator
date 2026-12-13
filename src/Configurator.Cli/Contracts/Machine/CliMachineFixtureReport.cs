using System.Text.Json.Serialization;

namespace Configurator.Cli.Contracts.Machine;

internal sealed record CliMachineFixtureCase
{
    public required string CaseId { get; init; }
    public required string Kind { get; init; }
    public required string Outcome { get; init; }
    public required bool ExpectedRefusal { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FailureCode { get; init; }
    public required IReadOnlyList<string> ObservedDiagnosticCodes { get; init => field = Array.AsReadOnly(value.ToArray()); }
    public required IReadOnlyList<string> ObservedArtifactIds { get; init => field = Array.AsReadOnly(value.ToArray()); }
}

internal sealed record CliMachineFixtureReport
{
    public required string DefinitionDigest { get; init; }
    public required string FixtureDigest { get; init; }
    public required string EngineVersion { get; init; }
    public required string Scope { get; init; }
    public required string ClaimBoundary { get; init; }
    public required bool Passed { get; init; }
    public required int TotalCases { get; init; }
    public required int PassedCases { get; init; }
    public required int FailedCases { get; init; }
    public required int ExpectedRefusalCases { get; init; }
    public required IReadOnlyList<CliMachineFixtureCase> Cases { get; init => field = Array.AsReadOnly(value.ToArray()); }
}
