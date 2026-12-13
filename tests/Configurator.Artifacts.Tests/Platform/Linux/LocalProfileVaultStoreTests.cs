namespace Configurator.Artifacts.Tests.Profiles;

using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Configurator.Artifacts.Profiles;
using Configurator.Core.Profiles;

[SupportedOSPlatform("linux")]
internal sealed class LocalProfileVaultStoreTests
{
    private static readonly Guid ProfileId = Guid.Parse("ff6c108f-f794-4e32-b8a4-bc7807c6a7a4");
    private static readonly Guid SnapshotId = Guid.Parse("d923397e-b5bb-475c-bb03-4d6517ae1605");
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode PrivateDirectory = PrivateFile | UnixFileMode.UserExecute;

    [Test]
    public async Task StorageRefusalsCannotClaimInstallationOrAnUnknownStatus()
    {
        await Assert.That(() => new ProfileVaultStoreException(ProtectedArtifactStatus.Written))
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => new ProfileVaultStoreException((ProtectedArtifactStatus)999))
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    [Arguments(ProfileFileKind.Encrypted)]
    [Arguments(ProfileFileKind.Comparison)]
    public async Task InstallsExactImmutablePrivateBytesAndListsOnlyUnverifiedMetadata(ProfileFileKind kind)
    {
        Linux();
        using var directory = new TestDirectory();
        var store = new LocalProfileVaultStore(directory.Path);
        byte[] bytes = Bytes(kind);
        ProtectedArtifactBundleResult result = await store.SaveAsync(profileId: ProfileId, snapshotId: SnapshotId, kind, bytes).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Succeeded).IsTrue();
        ProfileRevisionDescriptor revision = (await store.ListAsync().ConfigureAwait(continueOnCapturedContext: true)).Single();
        await Assert.That(revision.IsAuthenticated).IsFalse();
        await Assert.That(revision.ProfileId).IsEqualTo(ProfileId);
        await Assert.That(revision.SnapshotId).IsEqualTo(SnapshotId);
        await Assert.That(await store.ReadAsync(revision).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(bytes);
        await Assert.That(File.GetUnixFileMode(Path.Combine(path1: directory.Path, path2: revision.Name))).IsEqualTo(PrivateFile);
        await Assert.That(Directory.GetFileSystemEntries(directory.Path).Length).IsEqualTo(1);
    }

    [Test]
    public async Task ConcurrentSameRevisionSavesNeverOverwriteAnInstalledFile()
    {
        Linux();
        using var directory = new TestDirectory();
        var store = new LocalProfileVaultStore(directory.Path);
        byte[] bytes = Bytes();
        ProtectedArtifactBundleResult[] results = await Task.WhenAll(
            store.SaveAsync(profileId: ProfileId, snapshotId: SnapshotId, ProfileFileKind.Encrypted, bytes),
            store.SaveAsync(profileId: ProfileId, snapshotId: SnapshotId, ProfileFileKind.Encrypted, bytes)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(results.Count(result => result.Succeeded)).IsEqualTo(1);
        await Assert.That(results.Count(result => result.Outcomes.Single().Result is { InstallationEstablished: false })).IsEqualTo(1);
        await Assert.That(await File.ReadAllBytesAsync(FilePath(directory.Path)).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(bytes);
    }

    [Test]
    public async Task SaveSnapshotsCallerBytesBeforeReturningItsPendingOperation()
    {
        Linux();
        using var directory = new TestDirectory();
        var store = new LocalProfileVaultStore(directory.Path);
        byte[] bytes = Bytes();
        byte[] expected = (byte[])bytes.Clone();
        Task<ProtectedArtifactBundleResult> pending = store.SaveAsync(profileId: ProfileId, snapshotId: SnapshotId, ProfileFileKind.Encrypted, bytes);
        CryptographicOperations.ZeroMemory(bytes);
        await Assert.That((await pending.ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsTrue();
        await Assert.That(await File.ReadAllBytesAsync(FilePath(directory.Path)).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(expected);
    }

    [Test]
    public async Task ExistingSharedRootIsRefusedForDiscoveryAndPublication()
    {
        Linux();
        using var directory = new TestDirectory();
        File.SetUnixFileMode(directory.Path, PrivateDirectory | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        var store = new LocalProfileVaultStore(directory.Path);
        await Assert.That(async () => { _ = await store.ListAsync().ConfigureAwait(continueOnCapturedContext: true); }).Throws<ProfileVaultStoreException>();
        ProtectedArtifactBundleResult result = await store.SaveAsync(profileId: ProfileId, snapshotId: SnapshotId, ProfileFileKind.Encrypted, Bytes()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Outcomes.Single().Result?.InstallationEstablished).IsFalse();
        await Assert.That(Directory.GetFileSystemEntries(directory.Path).Length).IsEqualTo(0);
    }

    [Test]
    public async Task SymlinkAncestorCannotCreateAStoreInItsDestination()
    {
        Linux();
        using var directory = new TestDirectory();
        string actual = Path.Combine(path1: directory.Path, path2: "actual");
        Directory.CreateDirectory(actual, PrivateDirectory);
        string alias = Path.Combine(path1: directory.Path, path2: "alias");
        Directory.CreateSymbolicLink(path: alias, pathToTarget: actual);
        var store = new LocalProfileVaultStore(Path.Combine(path1: alias, path2: "vault"));
        await Assert.That(async () => { _ = await store.ListAsync().ConfigureAwait(continueOnCapturedContext: true); }).Throws<ProfileVaultStoreException>();
        await Assert.That(Directory.Exists(Path.Combine(path1: actual, path2: "vault"))).IsFalse();
    }

    [Test]
    [Arguments("replacement")]
    [Arguments("symlink")]
    [Arguments("permissions")]
    [Arguments("oversized")]
    public async Task ReopenCannotSubstituteChangedOrUnrestrictedFileAuthority(string attack)
    {
        Linux();
        using var directory = new TestDirectory();
        var store = new LocalProfileVaultStore(directory.Path);
        await store.SaveAsync(profileId: ProfileId, snapshotId: SnapshotId, ProfileFileKind.Encrypted, Bytes()).ConfigureAwait(continueOnCapturedContext: true);
        ProfileRevisionDescriptor revision = (await store.ListAsync().ConfigureAwait(continueOnCapturedContext: true)).Single();
        string path = FilePath(directory.Path);
        if (attack is "replacement" or "symlink")
        {
            string retained = Path.Combine(path1: directory.Path, path2: "retained");
            File.Move(sourceFileName: path, destFileName: retained);
            if (attack == "symlink") File.CreateSymbolicLink(path: path, pathToTarget: retained);
            else
            {
                await File.WriteAllBytesAsync(path, Bytes()).ConfigureAwait(continueOnCapturedContext: true);
                File.SetUnixFileMode(path, PrivateFile);
            }
        }
        else if (attack == "permissions") File.SetUnixFileMode(path, PrivateFile | UnixFileMode.GroupRead);
        else
        {
            var output = new FileStream(path, FileMode.Open, FileAccess.Write);
            await using (output.ConfigureAwait(continueOnCapturedContext: true))
                output.SetLength(ProfileContainerPolicy.MaximumContainerBytes + 1L);
        }
        ProfileVaultStoreException? failure = null;
        try { _ = await store.ReadAsync(revision).ConfigureAwait(continueOnCapturedContext: true); }
        catch (ProfileVaultStoreException exception) { failure = exception; }
        await Assert.That(failure is not null).IsTrue();
        await Assert.That(failure?.ToString().Contains(directory.Path, StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task RootReplacementCannotRedirectAnExistingDescriptor()
    {
        Linux();
        using var directory = new TestDirectory();
        string root = Path.Combine(path1: directory.Path, path2: "vault");
        var store = new LocalProfileVaultStore(root);
        await store.SaveAsync(profileId: ProfileId, snapshotId: SnapshotId, ProfileFileKind.Encrypted, Bytes()).ConfigureAwait(continueOnCapturedContext: true);
        ProfileRevisionDescriptor revision = (await store.ListAsync().ConfigureAwait(continueOnCapturedContext: true)).Single();
        Directory.Move(sourceDirName: root, destDirName: Path.Combine(path1: directory.Path, path2: "retained"));
        Directory.CreateDirectory(root, PrivateDirectory);
        await File.WriteAllBytesAsync(FilePath(root), Bytes()).ConfigureAwait(continueOnCapturedContext: true);
        File.SetUnixFileMode(FilePath(root), PrivateFile);
        await Assert.That(async () => { _ = await store.ReadAsync(revision).ConfigureAwait(continueOnCapturedContext: true); }).Throws<ProfileVaultStoreException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task FileReplacementDuringDiscoveryOrReadRejectsBeforePublishing(bool reading)
    {
        Linux();
        using var directory = new TestDirectory();
        var original = new LocalProfileVaultStore(directory.Path);
        await original.SaveAsync(profileId: ProfileId, snapshotId: SnapshotId, ProfileFileKind.Encrypted, Bytes()).ConfigureAwait(continueOnCapturedContext: true);
        ProfileRevisionDescriptor revision = (await original.ListAsync().ConfigureAwait(continueOnCapturedContext: true)).Single();
        var store = new LocalProfileVaultStore(directory.Path, null, () =>
        {
            string path = FilePath(directory.Path);
            File.Move(sourceFileName: path, destFileName: Path.Combine(path1: directory.Path, path2: "retained"));
            File.WriteAllBytes(path, Bytes());
            File.SetUnixFileMode(path, PrivateFile);
        });
        await Assert.That(async () =>
        {
            if (reading) _ = await store.ReadAsync(revision).ConfigureAwait(continueOnCapturedContext: true);
            else _ = await store.ListAsync().ConfigureAwait(continueOnCapturedContext: true);
        }).Throws<ProfileVaultStoreException>();
    }

    [Test]
    public async Task InventoryIsBoundedEvenWhenNamesAreUnrecognized()
    {
        Linux();
        using var directory = new TestDirectory();
        for (int index = 0; index <= ProfileFileReader.MaximumEntries; index++)
            await File.WriteAllBytesAsync(Path.Combine(path1: directory.Path, path2: "ignored-" + index), []).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(async () => { _ = await new LocalProfileVaultStore(directory.Path).ListAsync().ConfigureAwait(continueOnCapturedContext: true); })
            .Throws<ProfileVaultStoreException>();
    }

    [Test]
    public async Task CancellationBeforePublicationCreatesNoRootOrFile()
    {
        Linux();
        using var directory = new TestDirectory();
        string root = Path.Combine(path1: directory.Path, path2: "vault");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(async () =>
        {
            _ = await new LocalProfileVaultStore(root).SaveAsync(profileId: ProfileId, snapshotId: SnapshotId, ProfileFileKind.Encrypted,
                Bytes(), cancellation.Token).ConfigureAwait(continueOnCapturedContext: true);
        }).Throws<OperationCanceledException>();
        await Assert.That(Directory.Exists(root)).IsFalse();
    }

    [Test]
    public async Task CancellationAfterInstallationRetainsTheFileAndItsEstablishedReceipt()
    {
        Linux();
        using var directory = new TestDirectory();
        using var cancellation = new CancellationTokenSource();
        var store = new LocalProfileVaultStore(directory.Path, new ProtectedArtifactWriter(() => cancellation.Cancel()));
        ProtectedArtifactBundleResult result = await store.SaveAsync(profileId: ProfileId, snapshotId: SnapshotId, ProfileFileKind.Encrypted,
            Bytes(), cancellation.Token).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Outcomes.Single().Result?.InstallationEstablished).IsTrue();
        await Assert.That(result.CompletionCode).IsEqualTo(ProtectedArtifactBundleCompletionCode.Cancelled);
        await Assert.That(await File.ReadAllBytesAsync(FilePath(directory.Path)).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(Bytes());
    }

    [Test]
    public async Task LostRevisionConfirmationKeepsTheInstalledFileAndReportsUncertainty()
    {
        Linux();
        using var directory = new TestDirectory();
        var store = new LocalProfileVaultStore(directory.Path, new CleanupFaultWriter(loseConfirmation: true));
        ProtectedArtifactBundleResult result = await store.SaveAsync(profileId: ProfileId, snapshotId: SnapshotId,
            ProfileFileKind.Encrypted, Bytes()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await File.ReadAllBytesAsync(FilePath(directory.Path)).ConfigureAwait(continueOnCapturedContext: true))
            .IsEquivalentTo(Bytes());
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.CleanupFailed).IsTrue();
        await Assert.That(result.Outcomes.Single().Result).IsNull();
        await Assert.That(result.Outcomes.Single().IsUnknown).IsTrue();
    }

    [Test]
    public async Task PostInstallationFailureAndCleanupUncertaintyNeverBecomeNotInstalled()
    {
        Linux();
        using var directory = new TestDirectory();
        var store = new LocalProfileVaultStore(directory.Path, new CleanupFaultWriter());
        ProtectedArtifactBundleResult result = await store.SaveAsync(profileId: ProfileId, snapshotId: SnapshotId, ProfileFileKind.Encrypted, Bytes()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Outcomes.Single().Result?.InstallationEstablished).IsTrue();
        await Assert.That(result.CleanupFailed).IsTrue();
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(await File.ReadAllBytesAsync(FilePath(directory.Path)).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(Bytes());
    }

    [Test]
    public async Task UnavailableWriterCreatesNoOrdinaryFileOrDirectoryFallback()
    {
        using var directory = new TestDirectory();
        string root = Path.Combine(path1: directory.Path, path2: "vault");
        var store = new LocalProfileVaultStore(root, new UnavailableWriter());
        ProtectedArtifactBundleResult result = await store.SaveAsync(profileId: ProfileId, snapshotId: SnapshotId, ProfileFileKind.Encrypted, Bytes()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Outcomes.Single().Result?.Status).IsEqualTo(ProtectedArtifactStatus.UnsupportedPlatform);
        await Assert.That(Directory.Exists(root)).IsFalse();
    }

    private static string FilePath(string root) => Path.Combine(path1: root,
        path2: ProfileRevisionDescriptor.NameOf(profileId: ProfileId, snapshotId: SnapshotId, ProfileFileKind.Encrypted));

    private static byte[] Bytes(ProfileFileKind kind = ProfileFileKind.Encrypted)
    {
        if (kind == ProfileFileKind.Encrypted) return Encoding.UTF8.GetBytes(ProfileVaultCodecTests.GeneralOne);
        byte[] payload = ProfileVaultCodecTests.Payload();
        try
        {
            using UnlockedProfile profile = ProfilePayloadCodec.Admit(payload);
            return CompareBaselineCodec.Serialize(CompareBaselineCodec.Create(profile));
        }
        finally { CryptographicOperations.ZeroMemory(payload); }
    }

    private static void Linux()
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("actual-linux-required");
    }

    private sealed class UnavailableWriter : IProtectedArtifactWriter
    {
        public bool IsAvailable => false;
        public Task<ProtectedArtifactPreparation> PrepareAsync(Configurator.Core.ArtifactKind kind, string targetPath,
            ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("unavailable-writer-invoked");
    }

    private sealed class CleanupFaultWriter(bool loseConfirmation = false) : IProtectedArtifactWriter
    {
        public bool IsAvailable => true;
        public async Task<ProtectedArtifactPreparation> PrepareAsync(Configurator.Core.ArtifactKind kind, string targetPath,
            ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default)
        {
            ProtectedArtifactPreparation native = await new ProtectedArtifactWriter().PrepareAsync(kind, targetPath, bytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            return new ProtectedArtifactPreparation(async (token, establish) =>
            {
                ProtectedArtifactCommitResult result = await native.CommitAsync(token).ConfigureAwait(continueOnCapturedContext: true);
                if (loseConfirmation) throw new IOException("synthetic-lost-confirmation");
                if (result.InstallationEstablished) establish();
                return result;
            }, () =>
            {
                native.Dispose();
                throw new IOException("synthetic-private-cleanup-sentinel");
            });
        }
    }
}
