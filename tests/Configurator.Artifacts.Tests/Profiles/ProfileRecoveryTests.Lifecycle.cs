namespace Configurator.Artifacts.Tests.Profiles;

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Artifacts.Profiles;
using Configurator.Core;
using Configurator.Core.Profiles;

public sealed partial class ProfileRecoveryTests
{
    [Test]
    public async Task DeviceOnlyCreationRequiresAcknowledgementForThisProfile()
    {
        using var native = new NativeStore();
        using var key = await new OsKeyringProvider(native).CreateAsync(OsKeyringPurpose.NativeRecipient);
        using var codec = new NativeProfileContainerCodec(key.Lease!);
        using var profile = Profile();
        foreach (Guid? acknowledgement in new Guid?[] { null, NewSnapshot })
        {
            ProfileRecoveryException? failure = null;
            try { using var rejected = await ProfileRecipientLifecycle.SealAsync(profile, codec, [], acknowledgement); }
            catch (ProfileRecoveryException exception) { failure = exception; }
            await Assert.That(failure?.Failure).IsEqualTo(ProfileRecoveryFailure.DeviceBoundAcknowledgementRequired);
        }
        using var accepted = await ProfileRecipientLifecycle.SealAsync(profile, codec, [], profile.ProfileId);
        await Assert.That(accepted.Reference.State).IsEqualTo(ProfileRecoveryState.DeviceBoundOnly);
        await Assert.That(accepted.Reference.DeviceRecipientId).IsEqualTo(key.KeyId);
        using var directory = new StoreDirectory();
        var revision = await Save(directory.Store, accepted);
        var recovery = await ProfileRecoveryVerifier.VerifyAsync(directory.Store, revision, accepted.Reference, 0, Recovery);
        await Assert.That(recovery.State).IsEqualTo(ProfileRecoveryState.DeviceBoundOnly);
        await Assert.That(recovery.Failure).IsEqualTo(ProfileRecoveryFailure.NotPortableRecipient);
    }

    [Test]
    public async Task AdmissionCountsTheConfiguredDeviceRecipientAndRejectsEmptyRecipientSets()
    {
        using var native = new NativeStore();
        using var key = await new OsKeyringProvider(native).CreateAsync(OsKeyringPurpose.NativeRecipient);
        using var codec = new NativeProfileContainerCodec(key.Lease!);
        using var portable = new NativeProfileContainerCodec();
        using var profile = Profile();
        await Assert.That(async () =>
        {
            using var rejected = await ProfileRecipientLifecycle.SealAsync(profile, codec,
                Enumerable.Repeat<ReadOnlyMemory<byte>>(Recovery, 8).ToArray());
        }).Throws<ProfileException>();
        await Assert.That(async () =>
        {
            using var rejected = await ProfileRecipientLifecycle.SealAsync(profile, portable, [], profile.ProfileId);
        }).Throws<ProfileException>();
        using var comparison = await new OsKeyringProvider(native).CreateAsync(OsKeyringPurpose.ComparisonKey);
        await Assert.That(() => new NativeProfileContainerCodec(comparison.Lease!)).Throws<ArgumentException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SnapshotIdentityAdmissionRejectsEmptyOrReusedHostIdentifiers(bool empty)
    {
        using var profile = Profile();
        using var codec = new NativeProfileContainerCodec();
        ProfileRecoveryException? failure = null;
        try
        {
            using var rejected = await ProfileRecipientLifecycle.ResealAsync(profile,
                empty ? Guid.Empty : profile.SnapshotId, codec, [Recovery]);
        }
        catch (ProfileRecoveryException exception) { failure = exception; }
        await Assert.That(failure?.Failure).IsEqualTo(ProfileRecoveryFailure.InvalidSnapshotIdentity);
    }

    [Test]
    [Arguments(ProfileProtectionMode.ImportUpgradeOnly)]
    [Arguments(ProfileProtectionMode.InspectableEncrypted)]
    public async Task ResealingRetainsCustodyAndOldRecipientsInSeparateImmutableFiles(ProfileProtectionMode mode)
    {
        using var native = new NativeStore();
        var keyring = new OsKeyringProvider(native);
        using var key = await keyring.CreateAsync(OsKeyringPurpose.NativeRecipient);
        using var oldCodec = new NativeProfileContainerCodec(key.Lease!);
        using var portableCodec = new NativeProfileContainerCodec();
        using var commitment = new ProfileSecretCommitment(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"),
            Enumerable.Range(0, 32).Select(value => (byte)value).ToArray());
        using var profile = Profile(mode, commitment);
        var before = CompareBaselineCodec.Create(profile);
        using var original = await ProfileRecipientLifecycle.SealAsync(profile, oldCodec, [Recovery]);
        using var changed = await ProfileRecipientLifecycle.ResealAsync(profile, NewSnapshot, portableCodec, [Replacement]);
        using var directory = new StoreDirectory();
        var originalRevision = await Save(directory.Store, original);
        var changedRevision = await Save(directory.Store, changed);
        using var oldNative = await oldCodec.OpenNativeAsync(directory.Store, originalRevision, 0, keyring);
        using var oldPortable = await portableCodec.OpenStoredAsync(directory.Store, originalRevision, 1, Recovery);
        using var newPortable = await portableCodec.OpenStoredAsync(directory.Store, changedRevision, 0, Replacement);
        await Assert.That(newPortable.ProfileId).IsEqualTo(profile.ProfileId);
        await Assert.That(newPortable.SnapshotId).IsEqualTo(NewSnapshot);
        await Assert.That(newPortable.Mode).IsEqualTo(mode);
        await Assert.That(newPortable.DefinitionDigest).IsEqualTo(profile.DefinitionDigest);
        var after = CompareBaselineCodec.Create(newPortable);
        await Assert.That(after.KeyId).IsEqualTo(before.KeyId);
        await Assert.That(after.ContextTag).IsEqualTo(before.ContextTag);
        await Assert.That(after.Commitments["/token"]).IsEqualTo(before.Commitments["/token"]);
        if (mode == ProfileProtectionMode.ImportUpgradeOnly)
            await Assert.That(() => ProfilePayloadCodec.InspectAnswers(newPortable)).Throws<ProfileException>();
        else
            await Assert.That(ProfilePayloadCodec.InspectAnswers(newPortable).Values["token"].GetString())
                .IsEqualTo("synthetic-private-answer");
        await Assert.That(async () =>
        {
            using var wrong = await portableCodec.OpenStoredAsync(directory.Store, changedRevision, 0, Recovery);
        }).Throws<ProfileException>();
        await Assert.That((await directory.Store.ListAsync()).Count).IsEqualTo(2);
        await Assert.That(native.Entries.Count).IsEqualTo(1);
        byte[] first = original.CopyContainer();
        byte[] second = changed.CopyContainer();
        try
        {
            using var left = JsonDocument.Parse(first);
            using var right = JsonDocument.Parse(second);
            await Assert.That(left.RootElement.GetProperty("iv").GetString() ==
                right.RootElement.GetProperty("iv").GetString()).IsFalse();
            await Assert.That(left.RootElement.GetProperty("ciphertext").GetString() ==
                right.RootElement.GetProperty("ciphertext").GetString()).IsFalse();
            await Assert.That((await directory.Store.SaveAsync(profile.ProfileId, profile.SnapshotId,
                ProfileFileKind.Encrypted, second)).Succeeded).IsFalse();
            await Assert.That(await directory.Store.ReadAsync(originalRevision)).IsEquivalentTo(first);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(first);
            CryptographicOperations.ZeroMemory(second);
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CancellationOrOwnerDisposalBeforeSealPublicationClearsTheLosingOutput(bool dispose)
    {
        using var profile = Profile();
        using var real = new NativeProfileContainerCodec();
        var gate = new GatedCodec(real);
        using var cancellation = new CancellationTokenSource();
        Task<ProfileSealedSnapshot> pending = ProfileRecipientLifecycle.ResealAsync(
            profile, NewSnapshot, gate, [Recovery], cancellationToken: cancellation.Token).AsTask();
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        if (dispose) profile.Dispose();
        else cancellation.Cancel();
        gate.Release.TrySetResult();
        if (dispose)
            await Assert.That(async () => { using var rejected = await pending; }).Throws<ObjectDisposedException>();
        else
            await Assert.That(async () => { using var rejected = await pending; }).Throws<OperationCanceledException>();
        await Assert.That(gate.Output!.All(value => value == 0)).IsTrue();
        await Assert.That(gate.Payload.ToArray().All(value => value == 0)).IsTrue();
    }

    [Test]
    [Arguments(OsKeyringStatus.Missing)]
    [Arguments(OsKeyringStatus.Locked)]
    [Arguments(OsKeyringStatus.Denied)]
    [Arguments(OsKeyringStatus.ServiceMissing)]
    [Arguments(OsKeyringStatus.Unavailable)]
    public async Task NativeLookupFailuresRemainDistinctAndNeverCreateRecipients(OsKeyringStatus failure)
    {
        using var native = new NativeStore();
        var keyring = new OsKeyringProvider(native);
        using var key = await keyring.CreateAsync(OsKeyringPurpose.NativeRecipient);
        using var codec = new NativeProfileContainerCodec(key.Lease!);
        using var profile = Profile();
        using var sealedProfile = await ProfileRecipientLifecycle.SealAsync(profile, codec, [Recovery]);
        using var directory = new StoreDirectory();
        var revision = await Save(directory.Store, sealedProfile);
        native.Failure = failure;
        OsKeyringException? refused = null;
        try { using var opened = await codec.OpenNativeAsync(directory.Store, revision, 0, keyring); }
        catch (OsKeyringException exception) { refused = exception; }
        await Assert.That(refused?.Status).IsEqualTo(failure);
        await Assert.That(native.Creations).IsEqualTo(1);
        await Assert.That(refused?.ToString().Contains(directory.Path, StringComparison.Ordinal)).IsFalse();
        await Assert.That(refused?.ToString().Contains("synthetic", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RecoveryOwnsTheCredentialAcrossReadAndHonorsCancellationBeforeAdoption(bool cancel)
    {
        using var profile = Profile();
        using var codec = new NativeProfileContainerCodec();
        using var sealedProfile = await ProfileRecipientLifecycle.SealAsync(profile, codec, [Recovery]);
        using var directory = new StoreDirectory();
        var revision = await Save(directory.Store, sealedProfile);
        var gate = new GatedStore(directory.Store);
        using var cancellation = new CancellationTokenSource();
        byte[] material = Recovery.ToArray();
        Task<ProfileRecoveryResult> pending = ProfileRecoveryVerifier.VerifyAsync(gate, revision,
            sealedProfile.Reference, 0, material, cancellation.Token).AsTask();
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        CryptographicOperations.ZeroMemory(material);
        if (cancel) cancellation.Cancel();
        gate.Release.TrySetResult();
        if (cancel)
            await Assert.That(async () => { _ = await pending; }).Throws<OperationCanceledException>();
        else
            await Assert.That((await pending).State).IsEqualTo(ProfileRecoveryState.VerifiedForSnapshot);
        await Assert.That(gate.ReadBytes!.All(value => value == 0)).IsTrue();
    }

    [Test]
    public async Task RecoveryReferenceAdmissionRequiresIndependentlySuppliedIdentityAndDigest()
    {
        using var profile = Profile();
        await Assert.That(() => new ProfileRecoveryReference(profile.ProfileId, profile.SnapshotId,
            default, null, true)).Throws<ProfileRecoveryException>();
        await Assert.That(() => new ProfileRecoveryReference(Guid.Empty, profile.SnapshotId,
            ArtifactDigest.Compute("synthetic-ciphertext"u8), null, true)).Throws<ProfileRecoveryException>();
    }

    [Test]
    public async Task CallerMutationAtCodecEntryCannotRemovePortableRecoveryAfterPolicyAdmission()
    {
        using var native = new NativeStore();
        using var key = await new OsKeyringProvider(native).CreateAsync(OsKeyringPurpose.NativeRecipient);
        using var codec = new NativeProfileContainerCodec(key.Lease!);
        using var profile = Profile();
        using var control = await ProfileRecipientLifecycle.SealAsync(profile, codec, [Recovery]);
        using var controlDirectory = new StoreDirectory();
        var controlRevision = await Save(controlDirectory.Store, control);
        var admitted = await ProfileRecoveryVerifier.VerifyAsync(controlDirectory.Store, controlRevision,
            control.Reference, 1, Recovery);
        await Assert.That(admitted.State).IsEqualTo(ProfileRecoveryState.VerifiedForSnapshot);

        var materials = new List<ReadOnlyMemory<byte>> { Recovery };
        var mutation = new MutatingCodec(codec, materials.Clear);
        using var raced = await ProfileRecipientLifecycle.SealAsync(profile, mutation, materials);
        using var racedDirectory = new StoreDirectory();
        var racedRevision = await Save(racedDirectory.Store, raced);
        var recovered = await ProfileRecoveryVerifier.VerifyAsync(racedDirectory.Store, racedRevision,
            raced.Reference, 1, Recovery);
        await Assert.That(recovered.State).IsEqualTo(ProfileRecoveryState.VerifiedForSnapshot);
        await Assert.That(recovered.Failure).IsEqualTo(ProfileRecoveryFailure.None);
    }
}
