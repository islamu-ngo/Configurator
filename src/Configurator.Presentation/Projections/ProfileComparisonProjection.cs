namespace Configurator.Presentation;

using Configurator.Core;
using Configurator.Core.Profiles;

/// <summary>Value-free profile identity and advisory upgrade facts for ordinary presentation.</summary>
public sealed record ProfileComparisonProjection
{
    public required Guid ProfileId { get; init; }
    public required Guid SnapshotId { get; init; }
    public required ProfileProtectionMode Mode { get; init; }
    public required ArtifactDigest DefinitionDigest { get; init; }
    public required ProfileUpgradePlan Upgrade { get; init; }
    public required IReadOnlyList<BlindSecretSlot> Slots { get; init; }
}
