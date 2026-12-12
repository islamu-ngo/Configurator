namespace Configurator.Browser.Profiles;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>A capture of the caller's workspace authority, never an independent mutable lease.</summary>
internal sealed record ProfileWorkerAuthority
{
    public required Guid WorkspaceId { get; init; }
    public required long Generation { get; init; }
    public required long AnswerRevision { get; init; }
    public required long ConsentEpoch { get; init; }
    public required bool ConsentGranted { get; init; }
}

/// <summary>Bounded profile commands; profile references alone confer no authority.</summary>
internal sealed record ProfileWorkerRequest(ProfileWorkerAuthority Authority, long RequestId, string Operation)
{
    public Guid ProfileReference { get; init; }
    public int RecipientIndex { get; init; }
    public Guid ProfileId { get; init; }
    public Guid SnapshotId { get; init; }
    public string? TrustedDigest { get; init; }
    public Guid? DeviceRecipientId { get; init; }
    public bool PortableRecoveryConfigured { get; init; }
    public string? ArtifactId { get; init; }
    public string[] ExcludedPaths { get; init; } = [];
    public string? Mode { get; init; }
    public string? DefinitionSource { get; init; }
    public string? EnvironmentContext { get; init; }
}

internal sealed record ProfileWorkerField(string Path, string Eligibility, string Comparison);

/// <summary>No retained secret, credential, plaintext payload or restricted artifact belongs in this reply.</summary>
internal sealed record ProfileWorkerReply(ProfileWorkerAuthority Authority, long RequestId, string Status)
{
    public Guid ProfileReference { get; init; }
    public Guid ProfileId { get; init; }
    public Guid SnapshotId { get; init; }
    public string? Mode { get; init; }
    public Guid FamilyId { get; init; }
    public long DefinitionRevision { get; init; }
    public string? DefinitionDigest { get; init; }
    public JsonElement? PublicValues { get; init; }
    public ProfileWorkerField[] Fields { get; init; } = [];
    public string[] RetainedPaths { get; init; } = [];
    public string[] Codes { get; init; } = [];
    public string? OutputKind { get; init; }
    public string? CiphertextDigest { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ProfileWorkerRequest))]
[JsonSerializable(typeof(ProfileWorkerReply))]
internal sealed partial class ProfileWorkerJsonContext : JsonSerializerContext;
