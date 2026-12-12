namespace Configurator.Core.Profiles;

using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;

/// <summary>Seals authenticated application data without exporting retained plaintext or generating host identities.</summary>
public static class ProfileRecipientLifecycle
{
    public static ValueTask<ProfileSealedSnapshot> SealAsync(UnlockedProfile profile, IProfileContainerCodec codec,
        IReadOnlyList<ReadOnlyMemory<byte>> portableRecipientMaterials, Guid? deviceBoundAcknowledgement = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        profile.EnsureAlive();
        if (profile.IsSourceSubset)
            throw new ProfileRecoveryException(ProfileRecoveryFailure.InvalidSnapshotIdentity);
        return SealOwnedAsync(profile, profile.SnapshotId, codec, portableRecipientMaterials,
            deviceBoundAcknowledgement, cancellationToken);
    }

    /// <summary>
    /// The host supplies a fresh nonempty snapshot ID. Existing files and recipients remain unchanged;
    /// the codec creates new encryption keys/nonces, while target credentials and payload custody are retained.
    /// </summary>
    public static ValueTask<ProfileSealedSnapshot> ResealAsync(UnlockedProfile profile, Guid newSnapshotId,
        IProfileContainerCodec codec, IReadOnlyList<ReadOnlyMemory<byte>> portableRecipientMaterials,
        Guid? deviceBoundAcknowledgement = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (newSnapshotId == Guid.Empty || newSnapshotId == profile.SnapshotId)
            throw new ProfileRecoveryException(ProfileRecoveryFailure.InvalidSnapshotIdentity);
        return SealOwnedAsync(profile, newSnapshotId, codec, portableRecipientMaterials,
            deviceBoundAcknowledgement, cancellationToken);
    }

    private static async ValueTask<ProfileSealedSnapshot> SealOwnedAsync(UnlockedProfile profile, Guid snapshotId,
        IProfileContainerCodec codec, IReadOnlyList<ReadOnlyMemory<byte>> portableRecipientMaterials,
        Guid? deviceBoundAcknowledgement, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(codec);
        ArgumentNullException.ThrowIfNull(portableRecipientMaterials);
        cancellationToken.ThrowIfCancellationRequested();
        profile.EnsureAlive();
        Guid? deviceId = codec.DeviceRecipientId;
        int portableCount = portableRecipientMaterials.Count;
        ProfileRecipientMaterials.Validate(profile.ProfileId, deviceId, portableCount, deviceBoundAcknowledgement);

        byte[] payload = profile.CopyPayload();
        var buffer = new ArrayBufferWriter<byte>(payload.Length);
        byte[]? rewritten = null;
        byte[]? encrypted = null;
        var ownedMaterials = new byte[portableCount][];
        try
        {
            ReadOnlyMemory<byte>[] materials = ProfileRecipientMaterials.Copy(portableRecipientMaterials, ownedMaterials);
            RewriteSnapshotId(payload, snapshotId, buffer);
            rewritten = buffer.WrittenSpan.ToArray();
            encrypted = await codec.SealAsync(rewritten, materials, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            var reference = new ProfileRecoveryReference(profileId: profile.ProfileId, snapshotId: snapshotId,
                ArtifactDigest.Compute(encrypted), deviceId, portableCount != 0);
            cancellationToken.ThrowIfCancellationRequested();
            profile.EnsureAlive();
            var result = new ProfileSealedSnapshot(reference, encrypted);
            encrypted = null;
            return result;
        }
        finally
        {
            if (encrypted is not null) CryptographicOperations.ZeroMemory(encrypted);
            if (rewritten is not null) CryptographicOperations.ZeroMemory(rewritten);
            buffer.Clear();
            CryptographicOperations.ZeroMemory(payload);
            ProfileRecipientMaterials.Clear(ownedMaterials);
        }
    }

    private static void RewriteSnapshotId(byte[] payload, Guid snapshotId, ArrayBufferWriter<byte> buffer)
    {
        using (JsonDocument document = JsonDocument.Parse(payload, ProfilePayloadCodec.DocumentOptions))
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                if (property.NameEquals("snapshotId")) writer.WriteString("snapshotId", snapshotId);
                else property.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
    }
}

/// <summary>Owns restricted encrypted output; each deliberate export receives an independent clearable copy.</summary>
public sealed class ProfileSealedSnapshot : IDisposable
{
    private readonly object _access = new();
    private byte[]? _container;

    internal ProfileSealedSnapshot(ProfileRecoveryReference reference, byte[] container)
    {
        Reference = reference;
        _container = container;
    }

    public ProfileRecoveryReference Reference { get; }

    public byte[] CopyContainer()
    {
        lock (_access)
        {
            byte[] source = Volatile.Read(ref _container) ??
                throw new ObjectDisposedException(nameof(ProfileSealedSnapshot));
            byte[] copy = source.ToArray();
            if (Volatile.Read(ref _container) is null)
            {
                CryptographicOperations.ZeroMemory(copy);
                throw new ObjectDisposedException(nameof(ProfileSealedSnapshot));
            }
            return copy;
        }
    }

    public void Dispose()
    {
        byte[]? bytes = Interlocked.Exchange(ref _container, null);
        if (bytes is not null)
            lock (_access) CryptographicOperations.ZeroMemory(bytes);
    }

    public override string ToString() => nameof(ProfileSealedSnapshot);
}
