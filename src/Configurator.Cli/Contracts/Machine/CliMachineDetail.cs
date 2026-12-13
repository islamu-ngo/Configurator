using System.Text.Json.Serialization;

namespace Configurator.Cli.Contracts.Machine;

internal sealed record CliMachineDetail
{
    public required string Kind { get; init; }
    public required int Offset { get; init; }
    public required int Limit { get; init; }
    public required int RetainedCount { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Total { get; init; }
    public required string Digest { get; init; }
    public IReadOnlyList<CliMachineDiagnostic> Diagnostics { get; init => field = Array.AsReadOnly(value.ToArray()); } = [];
    public IReadOnlyList<CliMachineCoverageEntry> Coverage { get; init => field = Array.AsReadOnly(value.ToArray()); } = [];
    public IReadOnlyList<CliMachineFinding> Findings { get; init => field = Array.AsReadOnly(value.ToArray()); } = [];
    public int ReturnedCount => Diagnostics.Count + Coverage.Count + Findings.Count;
    public bool Terminal => Offset + ReturnedCount == RetainedCount;
    public int? NextOffset => Terminal ? null : Offset + ReturnedCount;
}
