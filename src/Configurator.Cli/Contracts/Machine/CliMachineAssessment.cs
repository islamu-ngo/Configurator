using System.Text.Json.Serialization;

namespace Configurator.Cli.Contracts.Machine;

internal sealed record CliMachineAssessment
{
    public required string DefinitionDigest { get; init; }
    public required string ArtifactId { get; init; }
    public required string Compatibility { get; init; }
    public required string Coverage { get; init; }
    public required string Inventory { get; init; }
    public required string Autofill { get; init; }
    public required int RetainedCount { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Total { get; init; }
    [JsonIgnore]
    public IReadOnlyList<CliMachineFinding> Findings { get; init => field = Array.AsReadOnly(value.ToArray()); } = [];
}
