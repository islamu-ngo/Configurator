using System.Text.Json;

namespace Configurator.Cli.Contracts.Machine;

internal sealed record CliMachineSchema
{
    public required string Kind { get; init; }
    public required string Id { get; init; }
    public required string Digest { get; init; }
    public required string Profile { get; init; }
    public required string AuthoringContractVersion { get; init; }
    public required string RuntimeSchemaVersion { get; init; }
    public required string AnswerContractVersion { get; init; }
    public required IReadOnlyList<string> Capabilities { get; init => field = Array.AsReadOnly(value.ToArray()); }
    public required JsonElement Document { get; init => field = value.Clone(); }
}
