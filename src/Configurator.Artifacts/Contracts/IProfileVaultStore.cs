namespace Configurator.Artifacts.Profiles;

public interface IProfileVaultStore
{
    ValueTask<IReadOnlyList<ProfileRevisionDescriptor>> ListAsync(CancellationToken cancellationToken = default);
    ValueTask<byte[]> ReadAsync(ProfileRevisionDescriptor revision, CancellationToken cancellationToken = default);
    Task<ProtectedArtifactBundleResult> SaveAsync(Guid profileId, Guid snapshotId, ProfileFileKind kind,
        ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default);
}

public enum ProfileFileKind { Encrypted, Comparison }

/// <summary>Value-free storage refusal; native paths and original exception details are not retained.</summary>
public sealed class ProfileVaultStoreException : Exception
{
    public ProfileVaultStoreException() : this(ProtectedArtifactStatus.InvalidRequest) { }
    private ProfileVaultStoreException(string message) : this(message, null) { }
    private ProfileVaultStoreException(string message, Exception? innerException) : base(message, innerException) { }

    public ProfileVaultStoreException(ProtectedArtifactStatus status) : this(status.ToString())
    {
        if (!Enum.IsDefined(status) || status == ProtectedArtifactStatus.Written)
            throw new ArgumentOutOfRangeException(nameof(status));
        Status = status;
    }

    public ProtectedArtifactStatus Status { get; }
    public override string ToString() => $"{nameof(ProfileVaultStoreException)}:{Status}";
}
