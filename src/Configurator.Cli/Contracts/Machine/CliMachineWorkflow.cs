using System.Text.Json.Serialization;

namespace Configurator.Cli.Contracts.Machine;

/// <summary>A complete public structural inventory, exposed in bounded definition-bound pages.</summary>
internal sealed record CliMachineWorkflow
{
    public required int Offset { get; init; }
    public required int Limit { get; init; }
    public required int Total { get; init; }
    public required string Digest { get; init; }
    public required int OptionCount { get; init; }
    public required int NextActionCount { get; init; }
    public required int SuggestionCount { get; init; }
    public required IReadOnlyList<CliMachineWorkflowItem> Items { get; init => field = Array.AsReadOnly(value.ToArray()); }
    public int RetainedCount => Total;
    public int ReturnedCount => Items.Count;
    public bool Terminal => checked(Offset + ReturnedCount) == Total;
    public int? NextOffset => Terminal ? null : checked(Offset + ReturnedCount);
}

/// <summary>Static identifiers and schema locations only; authored prose and predicate values are excluded.</summary>
internal sealed record CliMachineWorkflowItem(string Kind, string Id, string SchemaPointer, bool Conditional)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OptionId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TargetOption { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SourcePointer { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TargetPointer { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Priority { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ArtifactCount { get; init; }
}
