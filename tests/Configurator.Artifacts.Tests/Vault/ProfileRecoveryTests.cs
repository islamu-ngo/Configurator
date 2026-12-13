namespace Configurator.Artifacts.Tests.Profiles;

using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Artifacts.Profiles;
using Configurator.Core;
using Configurator.Core.Profiles;

[NotInParallel]
[SupportedOSPlatform("linux")]
internal sealed partial class ProfileRecoveryTests
{
    private static readonly byte[] Recovery = Encoding.UTF8.GetBytes("synthetic-portable-recovery-material");
    private static readonly byte[] Replacement = Encoding.UTF8.GetBytes("synthetic-replacement-recovery-material");
    private static readonly Guid NewSnapshot = Guid.Parse("11111111-2222-3333-4444-555555555555");

    [Test]
    public async Task RosterBindsSelectedPortableMethodAndWillNotTrustSubstitutedBytes()
    {
        using var codec = new NativeProfileContainerCodec();
        using var profile = Profile();
        using var sealedProfile = await ProfileRecipientLifecycle.SealAsync(profile, codec, [Recovery, Replacement]).ConfigureAwait(continueOnCapturedContext: true);
        using var directory = new StoreDirectory();
        ProfileRevisionDescriptor revision = await Save(directory.Store, sealedProfile).ConfigureAwait(continueOnCapturedContext: true);
        var choices = await ProfileRecipientRoster.ReadAsync(directory.Store, revision).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(choices.Count).IsEqualTo(2);
        await Assert.That(choices[1].Method).IsEqualTo(ProfileRecipientMethod.PortablePassphrase);
        await Assert.That(choices[1].Ordinal).IsEqualTo(2);
        var verified = await ProfileRecoveryVerifier.VerifySelectedAsync(directory.Store, choices[1],
            sealedProfile.Reference, Replacement).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(verified.State).IsEqualTo(ProfileRecoveryState.VerifiedForSnapshot);
        var notOtherRecipient = await ProfileRecoveryVerifier.VerifySelectedAsync(directory.Store, choices[1],
            sealedProfile.Reference, Recovery).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(notOtherRecipient.Failure).IsEqualTo(ProfileRecoveryFailure.AuthenticationFailed);

        var substituted = new SubstitutingReadStore(directory.Store);
        var refused = await ProfileRecoveryVerifier.VerifySelectedAsync(substituted, choices[1],
            sealedProfile.Reference, Replacement).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(refused.Failure).IsEqualTo(ProfileRecoveryFailure.CiphertextMismatch);
        await Assert.That(refused.State).IsEqualTo(ProfileRecoveryState.ConfiguredUnverified);
    }

    private sealed class SubstitutingReadStore(IProfileVaultStore store) : IProfileVaultStore
    {
        public ValueTask<IReadOnlyList<ProfileRevisionDescriptor>> ListAsync(CancellationToken cancellationToken = default) =>
            store.ListAsync(cancellationToken);

        public async ValueTask<byte[]> ReadAsync(ProfileRevisionDescriptor revision, CancellationToken cancellationToken = default)
        {
            byte[] copy = await store.ReadAsync(revision, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            copy[^1] ^= 1;
            return copy;
        }

        public Task<ProtectedArtifactBundleResult> SaveAsync(Guid profileId, Guid snapshotId, ProfileFileKind kind,
            ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    [Test]
    public async Task ExactCopiedSnapshotRecoversWithoutTheNativeRecipientOrAnswerDisclosure()
    {
        using var native = new NativeStore();
        var keyring = new OsKeyringProvider(native);
        using var key = await keyring.CreateAsync(OsKeyringPurpose.NativeRecipient).ConfigureAwait(continueOnCapturedContext: true);
        using var codec = new NativeProfileContainerCodec(key.Lease!);
        using var profile = Profile();
        using var sealedProfile = await ProfileRecipientLifecycle.SealAsync(profile, codec, [Recovery]).ConfigureAwait(continueOnCapturedContext: true);
        using var original = new StoreDirectory();
        using var copied = new StoreDirectory();
        ProfileRevisionDescriptor revision = await Save(original.Store, sealedProfile).ConfigureAwait(continueOnCapturedContext: true);
        var choices = await ProfileRecipientRoster.ReadAsync(original.Store, revision).ConfigureAwait(continueOnCapturedContext: true);
        var device = choices.Single(choice => choice.Method == ProfileRecipientMethod.DeviceKey);
        var portable = choices.Single(choice => choice.Method == ProfileRecipientMethod.PortablePassphrase);
        await Assert.That(choices.Count).IsEqualTo(2);
        await Assert.That(device.Ordinal).IsEqualTo(1);
        await Assert.That(portable.Ordinal).IsEqualTo(1);
        int lookupsBefore = native.Lookups;
        ProfileRecoveryException? staleDevice = null;
        try
        {
            using var stale = await codec.OpenSelectedAsync(new SubstitutingReadStore(original.Store), device,
                ReadOnlyMemory<byte>.Empty, keyring).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (ProfileRecoveryException exception) { staleDevice = exception; }
        await Assert.That(staleDevice?.Failure).IsEqualTo(ProfileRecoveryFailure.CiphertextMismatch);
        await Assert.That(native.Lookups).IsEqualTo(lookupsBefore);
        using (UnlockedProfile opened = await codec.OpenSelectedAsync(original.Store, device,
            ReadOnlyMemory<byte>.Empty, keyring).ConfigureAwait(continueOnCapturedContext: true))
            await Assert.That(opened.SnapshotId).IsEqualTo(profile.SnapshotId);
        await Assert.That(native.Lookups).IsEqualTo(lookupsBefore + 1);
        byte[] bytes = await original.Store.ReadAsync(revision).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            await Assert.That((await copied.Store.SaveAsync(profileId: profile.ProfileId, snapshotId: profile.SnapshotId,
                ProfileFileKind.Encrypted, bytes).ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsTrue();
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
        native.LoseAll();
        using var fresh = new NativeProfileContainerCodec();
        var copiedRevision = (await copied.Store.ListAsync().ConfigureAwait(continueOnCapturedContext: true)).Single();
        var copiedPortable = (await ProfileRecipientRoster.ReadAsync(copied.Store, copiedRevision).ConfigureAwait(continueOnCapturedContext: true))
            .Single(choice => choice.Method == ProfileRecipientMethod.PortablePassphrase);
        OsKeyringException? unavailable = null;
        try { using var opened = await fresh.OpenNativeAsync(copied.Store, copiedRevision, 0, keyring).ConfigureAwait(continueOnCapturedContext: true); }
        catch (OsKeyringException exception) { unavailable = exception; }
        await Assert.That(unavailable?.Status).IsEqualTo(OsKeyringStatus.Missing);
        await Assert.That(native.Creations).IsEqualTo(1);

        lookupsBefore = native.Lookups;
        ProfileRecoveryResult result = await ProfileRecoveryVerifier.VerifySelectedAsync(copied.Store, copiedPortable,
            sealedProfile.Reference, Recovery).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(native.Lookups).IsEqualTo(lookupsBefore);
        await Assert.That(result.State).IsEqualTo(ProfileRecoveryState.VerifiedForSnapshot);
        await Assert.That(result.Failure).IsEqualTo(ProfileRecoveryFailure.None);
        await Assert.That(result.Reference).IsEqualTo(sealedProfile.Reference);
        await Assert.That(result.RecipientIndex).IsEqualTo(1);
        string facts = JsonSerializer.Serialize(result) + result + JsonSerializer.Serialize(sealedProfile);
        await Assert.That(facts.Contains("synthetic-private-answer", StringComparison.Ordinal)).IsFalse();
        await Assert.That(facts.Contains("synthetic-portable", StringComparison.Ordinal)).IsFalse();
        await Assert.That(facts.Contains(copied.Path, StringComparison.Ordinal)).IsFalse();
        await Assert.That(facts.Contains("ciphertext", StringComparison.OrdinalIgnoreCase)).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task WrongOrMissingPortableCredentialCannotVerifyAfterAllNativeKeysAreLost(bool missing)
    {
        using var native = new NativeStore();
        var keyring = new OsKeyringProvider(native);
        using var key = await keyring.CreateAsync(OsKeyringPurpose.NativeRecipient).ConfigureAwait(continueOnCapturedContext: true);
        using var codec = new NativeProfileContainerCodec(key.Lease!);
        using var profile = Profile();
        using var sealedProfile = await ProfileRecipientLifecycle.SealAsync(profile, codec, [Recovery]).ConfigureAwait(continueOnCapturedContext: true);
        using var directory = new StoreDirectory();
        var revision = await Save(directory.Store, sealedProfile).ConfigureAwait(continueOnCapturedContext: true);
        native.LoseAll();
        var result = await ProfileRecoveryVerifier.VerifyAsync(directory.Store, revision,
            sealedProfile.Reference, 1, missing ? ReadOnlyMemory<byte>.Empty : Replacement).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.State).IsEqualTo(ProfileRecoveryState.ConfiguredUnverified);
        await Assert.That(result.Failure).IsEqualTo(missing
            ? ProfileRecoveryFailure.MissingPassphrase : ProfileRecoveryFailure.AuthenticationFailed);
        await Assert.That(native.Creations).IsEqualTo(1);
    }

    [Test]
    public async Task NativeUnlockAndRecipientCountCannotVerifyAnUnusedPortableRecipient()
    {
        using var native = new NativeStore();
        var keyring = new OsKeyringProvider(native);
        using var key = await keyring.CreateAsync(OsKeyringPurpose.NativeRecipient).ConfigureAwait(continueOnCapturedContext: true);
        using var codec = new NativeProfileContainerCodec(key.Lease!);
        using var profile = Profile();
        using var sealedProfile = await ProfileRecipientLifecycle.SealAsync(profile, codec, [Recovery]).ConfigureAwait(continueOnCapturedContext: true);
        using var directory = new StoreDirectory();
        var revision = await Save(directory.Store, sealedProfile).ConfigureAwait(continueOnCapturedContext: true);
        using var opened = await codec.OpenNativeAsync(directory.Store, revision, 0, keyring).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(opened.ProfileId).IsEqualTo(profile.ProfileId);
        await Assert.That(sealedProfile.Reference.State).IsEqualTo(ProfileRecoveryState.ConfiguredUnverified);
        var nativeSelection = await ProfileRecoveryVerifier.VerifyAsync(directory.Store, revision,
            sealedProfile.Reference, 0, Recovery).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(nativeSelection.Failure).IsEqualTo(ProfileRecoveryFailure.NotPortableRecipient);
        var absentSelection = await ProfileRecoveryVerifier.VerifyAsync(directory.Store, revision,
            sealedProfile.Reference, 2, Recovery).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(absentSelection.Failure).IsEqualTo(ProfileRecoveryFailure.MissingRecipient);
        var wrongSelection = await ProfileRecoveryVerifier.VerifyAsync(directory.Store, revision,
            sealedProfile.Reference, 1, Replacement).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(wrongSelection.State).IsEqualTo(ProfileRecoveryState.ConfiguredUnverified);
    }

    [Test]
    public async Task SameAuthenticatedIdentityWithDifferentCiphertextDoesNotMatchTheTrustedCopy()
    {
        using var profile = Profile();
        using var codec = new NativeProfileContainerCodec();
        using var trusted = await ProfileRecipientLifecycle.SealAsync(profile, codec, [Recovery]).ConfigureAwait(continueOnCapturedContext: true);
        using var substituted = await ProfileRecipientLifecycle.SealAsync(profile, codec, [Recovery]).ConfigureAwait(continueOnCapturedContext: true);
        using var directory = new StoreDirectory();
        var revision = await Save(directory.Store, substituted).ConfigureAwait(continueOnCapturedContext: true);
        var result = await ProfileRecoveryVerifier.VerifyAsync(directory.Store, revision, trusted.Reference, 0, Recovery).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Failure).IsEqualTo(ProfileRecoveryFailure.CiphertextMismatch);
        await Assert.That(result.State).IsEqualTo(ProfileRecoveryState.ConfiguredUnverified);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task AuthenticatedIdentityMustMatchIndependentlyExpectedStoreNames(bool wrongProfile, bool useNative)
    {
        using var native = new NativeStore();
        var keyring = new OsKeyringProvider(native);
        using var key = await keyring.CreateAsync(OsKeyringPurpose.NativeRecipient).ConfigureAwait(continueOnCapturedContext: true);
        using var profile = Profile();
        using var codec = new NativeProfileContainerCodec(useNative ? key.Lease : null);
        using var sealedProfile = await ProfileRecipientLifecycle.SealAsync(profile, codec, [Recovery]).ConfigureAwait(continueOnCapturedContext: true);
        using var directory = new StoreDirectory();
        Guid profileId = wrongProfile ? NewSnapshot : profile.ProfileId;
        Guid snapshotId = wrongProfile ? profile.SnapshotId : NewSnapshot;
        byte[] bytes = sealedProfile.CopyContainer();
        try
        {
            await Assert.That((await directory.Store.SaveAsync(profileId: profileId, snapshotId: snapshotId,
                ProfileFileKind.Encrypted, bytes).ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsTrue();
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
        var revision = (await directory.Store.ListAsync().ConfigureAwait(continueOnCapturedContext: true)).Single();
        var expected = new ProfileRecoveryReference(profileId: profileId, snapshotId: snapshotId, sealedProfile.Reference.Digest,
            codec.DeviceRecipientId, portableRecoveryConfigured: true);
        int portableIndex = useNative ? 1 : 0;
        var result = await ProfileRecoveryVerifier.VerifyAsync(directory.Store, revision, expected, portableIndex, Recovery).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Failure).IsEqualTo(ProfileRecoveryFailure.IdentityMismatch);
        await Assert.That(result.State).IsEqualTo(ProfileRecoveryState.ConfiguredUnverified);
        await Assert.That(async () =>
        {
            using var opened = useNative
                ? await codec.OpenNativeAsync(directory.Store, revision, 0, keyring).ConfigureAwait(continueOnCapturedContext: true)
                : await codec.OpenStoredAsync(directory.Store, revision, 0, Recovery).ConfigureAwait(continueOnCapturedContext: true);
        }).Throws<ProfileRecoveryException>();
    }

    [Test]
    public async Task UnrelatedRevisionCannotUseAnEarlierRecoveryReference()
    {
        using var profile = Profile();
        using var codec = new NativeProfileContainerCodec();
        using var original = await ProfileRecipientLifecycle.SealAsync(profile, codec, [Recovery]).ConfigureAwait(continueOnCapturedContext: true);
        using var later = await ProfileRecipientLifecycle.ResealAsync(profile, NewSnapshot, codec, [Recovery]).ConfigureAwait(continueOnCapturedContext: true);
        using var directory = new StoreDirectory();
        var revision = await Save(directory.Store, later).ConfigureAwait(continueOnCapturedContext: true);
        var result = await ProfileRecoveryVerifier.VerifyAsync(directory.Store, revision, original.Reference, 0, Recovery).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Failure).IsEqualTo(ProfileRecoveryFailure.IdentityMismatch);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task UnauthenticatedRecoveryLabelOrRemovalCannotBorrowTheOriginalDigest(bool remove)
    {
        using var native = new NativeStore();
        var keyring = new OsKeyringProvider(native);
        using var key = await keyring.CreateAsync(OsKeyringPurpose.NativeRecipient).ConfigureAwait(continueOnCapturedContext: true);
        using var codec = new NativeProfileContainerCodec(key.Lease!);
        using var profile = Profile();
        using var sealedProfile = await ProfileRecipientLifecycle.SealAsync(profile, codec, [Recovery]).ConfigureAwait(continueOnCapturedContext: true);
        byte[] bytes = sealedProfile.CopyContainer();
        var node = JsonNode.Parse(bytes)!;
        CryptographicOperations.ZeroMemory(bytes);
        if (remove) node["recipients"]!.AsArray().RemoveAt(1);
        else node["recipients"]![1]!["header"]!["kid"] = NewSnapshot.ToString("N");
        bytes = Encoding.UTF8.GetBytes(node.ToJsonString());
        using var directory = new StoreDirectory();
        try
        {
            await Assert.That((await directory.Store.SaveAsync(profileId: profile.ProfileId, snapshotId: profile.SnapshotId,
                ProfileFileKind.Encrypted, bytes).ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsTrue();
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
        var revision = (await directory.Store.ListAsync().ConfigureAwait(continueOnCapturedContext: true)).Single();
        using var opened = await codec.OpenNativeAsync(directory.Store, revision, 0, keyring).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(opened.SnapshotId).IsEqualTo(profile.SnapshotId);
        var result = await ProfileRecoveryVerifier.VerifyAsync(directory.Store, revision,
            sealedProfile.Reference, 1, Recovery).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Failure).IsEqualTo(ProfileRecoveryFailure.CiphertextMismatch);
    }

    private static UnlockedProfile Profile(ProfileProtectionMode mode = ProfileProtectionMode.ImportUpgradeOnly,
        ProfileSecretCommitment? commitment = null)
    {
        byte[] payload = ProfileVaultCodecTests.Payload(commitment, mode);
        try { return ProfilePayloadCodec.Admit(payload); }
        finally { CryptographicOperations.ZeroMemory(payload); }
    }

    private static async Task<ProfileRevisionDescriptor> Save(LocalProfileVaultStore store, ProfileSealedSnapshot snapshot)
    {
        byte[] bytes = snapshot.CopyContainer();
        try
        {
            await Assert.That((await store.SaveAsync(profileId: snapshot.Reference.ProfileId, snapshotId: snapshot.Reference.SnapshotId,
                ProfileFileKind.Encrypted, bytes).ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsTrue();
            return (await store.ListAsync().ConfigureAwait(continueOnCapturedContext: true)).Single(revision => revision.SnapshotId == snapshot.Reference.SnapshotId);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private sealed class StoreDirectory : IDisposable
    {
        internal StoreDirectory()
        {
            if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
            Path = System.IO.Path.Combine(path1: System.IO.Path.GetTempPath(), path2: "synthetic-profile-recovery-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Store = new LocalProfileVaultStore(Path);
        }
        internal string Path { get; }
        internal LocalProfileVaultStore Store { get; }
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private sealed class NativeStore : IOsKeyringNative, IDisposable
    {
        internal Dictionary<(Guid Id, OsKeyringPurpose Purpose), byte[]> Entries { get; } = [];
        internal int Creations { get; private set; }
        internal int Lookups { get; private set; }
        internal OsKeyringStatus? Failure { get; set; }
        public async ValueTask<OsKeyringNativeResult> LookupAsync(Guid id, OsKeyringPurpose purpose, CancellationToken cancellationToken)
        {
            Lookups++;
            await Task.Yield();
            if (Failure is { } failure) return new(failure);
            return Entries.TryGetValue((id, purpose), out byte[]? value)
                ? new OsKeyringNativeResult(OsKeyringStatus.Success, value.ToArray())
                : new OsKeyringNativeResult(OsKeyringStatus.Missing);
        }
        public async ValueTask<OsKeyringNativeResult> CreateAsync(Guid id, OsKeyringPurpose purpose,
            ReadOnlyMemory<byte> canonicalUtf8, CancellationToken cancellationToken)
        {
            Creations++;
            Entries.Add((id, purpose), canonicalUtf8.ToArray());
            await Task.Yield();
            return new(OsKeyringStatus.Success, creation: OsKeyringCreation.Created);
        }
        internal void LoseAll()
        {
            foreach (byte[] value in Entries.Values) CryptographicOperations.ZeroMemory(value);
            Entries.Clear();
        }
        public void Dispose() => LoseAll();
    }

    private sealed class GatedCodec(IProfileContainerCodec inner) : IProfileContainerCodec
    {
        public Guid? DeviceRecipientId => inner.DeviceRecipientId;
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal byte[]? Output { get; private set; }
        internal ReadOnlyMemory<byte> Payload { get; private set; }
        public async ValueTask<byte[]> SealAsync(ReadOnlyMemory<byte> payload,
            IReadOnlyList<ReadOnlyMemory<byte>> recipientMaterials, CancellationToken cancellationToken = default)
        {
            Payload = payload;
            Output = await inner.SealAsync(payload, recipientMaterials, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            Entered.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(15), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            return Output;
        }
        public ValueTask<UnlockedProfile> OpenAsync(ReadOnlyMemory<byte> container, int recipientIndex,
            ReadOnlyMemory<byte> passphraseUtf8, CancellationToken cancellationToken = default) =>
            inner.OpenAsync(container, recipientIndex, passphraseUtf8, cancellationToken);
    }

    private sealed class GatedStore(LocalProfileVaultStore inner) : IProfileVaultStore
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal byte[]? ReadBytes { get; private set; }
        public async ValueTask<byte[]> ReadAsync(ProfileRevisionDescriptor revision, CancellationToken cancellationToken = default)
        {
            byte[] bytes = await inner.ReadAsync(revision, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            try
            {
                ReadBytes = bytes;
                Entered.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(15), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
                return bytes;
            }
            catch
            {
                CryptographicOperations.ZeroMemory(bytes);
                throw;
            }
        }
        public ValueTask<IReadOnlyList<ProfileRevisionDescriptor>> ListAsync(CancellationToken cancellationToken = default) =>
            inner.ListAsync(cancellationToken);
        public Task<ProtectedArtifactBundleResult> SaveAsync(Guid profileId, Guid snapshotId, ProfileFileKind kind,
            ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default) =>
            inner.SaveAsync(profileId: profileId, snapshotId: snapshotId, kind, bytes, cancellationToken);
    }

    private sealed class MutatingCodec(IProfileContainerCodec inner, Action beforeConsumption) : IProfileContainerCodec
    {
        public Guid? DeviceRecipientId => inner.DeviceRecipientId;
        public ValueTask<byte[]> SealAsync(ReadOnlyMemory<byte> payload,
            IReadOnlyList<ReadOnlyMemory<byte>> recipientMaterials, CancellationToken cancellationToken = default)
        {
            beforeConsumption();
            return inner.SealAsync(payload, recipientMaterials, cancellationToken);
        }
        public ValueTask<UnlockedProfile> OpenAsync(ReadOnlyMemory<byte> container, int recipientIndex,
            ReadOnlyMemory<byte> passphraseUtf8, CancellationToken cancellationToken = default) =>
            inner.OpenAsync(container, recipientIndex, passphraseUtf8, cancellationToken);
    }
}
