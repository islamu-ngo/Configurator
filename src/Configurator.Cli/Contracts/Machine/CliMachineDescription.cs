using System.Text.Json.Serialization;

namespace Configurator.Cli.Contracts.Machine;

internal sealed record CliMachineFieldDescription
{
    public required string Id { get; init; }
    public required string SchemaPointer { get; init; }
    public required string Kind { get; init; }
    public required bool Nullable { get; init; }
    public required bool Required { get; init; }
    public required string Sensitivity { get; init; }
    public required string Detail { get; init; }
    public required bool PolicyDeclared { get; init; }
    public required bool ConditionalActivation { get; init; }
    public required bool ConditionalRequirement { get; init; }
    public required bool HasChoices { get; init; }
    public required string OutputReach { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Acquisition { get; init; }
}

internal sealed record CliMachineDefinitionDescription
{
    public required string FamilyId { get; init; }
    public required long Revision { get; init; }
    public required string DefinitionDigest { get; init; }
    public required string ApplicationId { get; init; }
    public required string Profile { get; init; }
    public required IReadOnlyList<string> RequiredCapabilities { get; init => field = Array.AsReadOnly(value.ToArray()); }
    public required IReadOnlyList<string> ArtifactIds { get; init => field = Array.AsReadOnly(value.ToArray()); }
    public required IReadOnlyList<string> Locales { get; init => field = Array.AsReadOnly(value.ToArray()); }
    public required IReadOnlyList<string> ApplicationVersions { get; init => field = Array.AsReadOnly(value.ToArray()); }
    public required IReadOnlyList<string> EntryPoints { get; init => field = Array.AsReadOnly(value.ToArray()); }
    public required int Offset { get; init; }
    public required int Limit { get; init; }
    public required int Total { get; init; }
    public required string Digest { get; init; }
    public required IReadOnlyList<CliMachineFieldDescription> Fields { get; init => field = Array.AsReadOnly(value.ToArray()); }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Tag { get; init; }

    public int RetainedCount => Total;
    public int ReturnedCount => Fields.Count;
    public bool Terminal => Offset + Fields.Count >= Total;
    public int? NextOffset => Terminal ? null : Offset + Fields.Count;
}
