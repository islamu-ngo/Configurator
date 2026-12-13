using System.Text.Json.Serialization;

namespace Configurator.Cli.Contracts.Machine;

internal sealed record CliMachineRevisionChange(
    string Impact,
    string Category,
    string SchemaPath,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Detail = null);

internal sealed record CliMachineRevisionDiff
{
    public required string BaselineFamilyId { get; init; }
    public required long BaselineRevision { get; init; }
    public required string BaselineDigest { get; init; }
    public required string CandidateFamilyId { get; init; }
    public required long CandidateRevision { get; init; }
    public required string CandidateDigest { get; init; }
    public required bool SameFamily { get; init; }
    public required bool CanonicalIdentical { get; init; }
    public required bool HasBehavioralChanges { get; init; }
    public required bool HasDisplayOnlyChanges { get; init; }
    public required int BehavioralCount { get; init; }
    public required int DisplayOnlyCount { get; init; }
    public required int TotalChanges { get; init; }
    public required bool Truncated { get; init; }
    public required IReadOnlyList<CliMachineRevisionChange> Changes { get; init => field = Array.AsReadOnly(value.ToArray()); }
}
