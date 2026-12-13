namespace Configurator.Artifacts;

public sealed record ProtectedArtifactBundleOutcome(string ArtifactId, ProtectedArtifactCommitResult? Result)
{
    /// <summary>A commit began but no confirmation survived. A settled null result without this flag was untouched.</summary>
    public bool IsUnknown { get => Result is null && field; init; }
}
