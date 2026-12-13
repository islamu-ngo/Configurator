using System.Text.Json.Serialization;

namespace Configurator.Cli.Contracts.Machine;

internal sealed record CliMachineArtifact
{
    public required string Kind { get; init; }
    public required string MediaType { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Digest { get; init; }
    public required string Sensitivity { get; init; }
    public required string PathIntent { get; init; }
    public required string WriteStatus { get; init; }
    public required string Id { get; init; }
    public string Installation { get => field ?? InitialPublicationState; init; }
    public string Verification { get => field ?? InitialPublicationState; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Completeness { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DeferredFieldCount { get; init; }

    private string InitialPublicationState => PathIntent == "output"
        && Kind is not ("authoring-source" or "compiled-definition" or "logical-id-map") ? "not-attempted" : "not-applicable";
}
