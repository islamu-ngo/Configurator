using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Configurator.Artifacts;
using Configurator.Core;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Configurator.Artifacts.Tests;

internal sealed class ProtectedArtifactWriterTests
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const string OutputFileName = "output";

    [Test]
    [Arguments(Architecture.X64, 0xb0000, 0x490002)]
    [Arguments(Architecture.Arm64, 0x8c000, 0x484002)]
    public async Task LinuxOpenFlagsMatchTheProcessArchitectureAbi(Architecture architecture, int directory, int anonymousFile)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("actual-linux-required");
        var flags = UnixProtectedArtifactWriter.GetOpenFlags(architecture);
        await Assert.That(flags.Directory).IsEqualTo(directory);
        await Assert.That(flags.AnonymousFile).IsEqualTo(anonymousFile);
    }

    [Test]
    [Arguments(Architecture.X86)]
    [Arguments(Architecture.Arm)]
    [Arguments((Architecture)int.MaxValue)]
    public async Task UnverifiedLinuxArchitecturesCannotBorrowAnotherAbi(Architecture architecture)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("actual-linux-required");
        bool rejected = false;
        try { _ = UnixProtectedArtifactWriter.GetOpenFlags(architecture); }
        catch (PlatformNotSupportedException) { rejected = true; }
        await Assert.That(rejected).IsTrue();
    }

    [Test]
    public async Task RestrictedAndUnknownBytesNeverReachPublicStreams()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(64);
        foreach (ArtifactKind kind in new[]
        {
            ArtifactKind.Environment, ArtifactKind.Configuration,
            ArtifactKind.OperatorIdentity, ArtifactKind.Unknown, (ArtifactKind)999
        })
        {
            using var output = new MemoryStream();
            await Assert.That(() => ProtectedArtifactWriter.WritePublic(output, kind, bytes)).Throws<IOException>();
            await Assert.That(output.Length).IsEqualTo(0);
        }
        using var publicOutput = new MemoryStream();
        ProtectedArtifactWriter.WritePublic(publicOutput, ArtifactKind.PublicCatalogue, bytes);
        await Assert.That(publicOutput.ToArray()).IsEquivalentTo(bytes);
    }

    [Test]
    public async Task HostAvailabilityDoesNotInferWindowsOrMacProtection()
    {
        var writer = new ProtectedArtifactWriter();
        bool supported = OperatingSystem.IsLinux()
            && RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.Arm64;
        await Assert.That(writer.IsAvailable).IsEqualTo(supported);
        if (writer.IsAvailable) return;
        using var directory = new TestDirectory();
        string target = Path.Combine(path1: directory.Path, path2: OutputFileName);
        using var preparation = await writer.PrepareAsync(ArtifactKind.Environment, target, RandomNumberGenerator.GetBytes(64)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(preparation.RejectionStatus).IsEqualTo(ProtectedArtifactStatus.UnsupportedPlatform);
        ProtectedArtifactCommitResult refusal = await preparation.CommitAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(refusal.Status).IsEqualTo(ProtectedArtifactStatus.UnsupportedPlatform);
        await Assert.That(refusal.InstallationEstablished).IsFalse();
        await Assert.That(refusal.VerificationSucceeded).IsFalse();
        await Assert.That(Directory.GetFileSystemEntries(directory.Path)).IsEmpty();
    }

    [Test]
    [Arguments(OutputFileName)]
    [Arguments("إعداد-é-😀")]
    public async Task NewFileHasExactBytesOwnerModeAndNoSidecars(string fileName)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        string target = Path.Combine(path1: directory.Path, path2: fileName);
        byte[] bytes = RandomNumberGenerator.GetBytes(64);
        using var preparation = await new ProtectedArtifactWriter().PrepareAsync(ArtifactKind.Environment, target, bytes).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That((await preparation.CommitAsync().ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsTrue();
        await Assert.That(await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(bytes);
        await Assert.That(File.GetUnixFileMode(target)).IsEqualTo(OwnerOnly);
        await Assert.That(Directory.GetFileSystemEntries(directory.Path)).IsEquivalentTo([target]);
        await Assert.That((await preparation.CommitAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.InvalidRequest);
    }

    [Test]
    public async Task MaximumSizedSliceIsFullyStagedBeforeTheCallerClearsItsBuffer()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        string target = Path.Combine(path1: directory.Path, path2: OutputFileName);
        const int length = 4 * 1024 * 1024;
        byte[] buffer = RandomNumberGenerator.GetBytes(length + 2);
        byte[] expected = SHA256.HashData(buffer.AsSpan(start: 1, length: length));

        using var preparation = await new ProtectedArtifactWriter().PrepareAsync(
            ArtifactKind.Environment, target, buffer.AsMemory(start: 1, length: length)).ConfigureAwait(continueOnCapturedContext: true);
        CryptographicOperations.ZeroMemory(buffer);
        await Assert.That(Directory.GetFileSystemEntries(directory.Path)).IsEmpty();
        await Assert.That((await preparation.CommitAsync().ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsTrue();
        await Assert.That(new FileInfo(target).Length).IsEqualTo((long)length);
        await Assert.That(SHA256.HashData(await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(expected)).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task PostPublicationInspectionFailureRetainsEstablishedInstallation(bool replaceTarget)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("actual-linux-required");
        using var directory = new TestDirectory();
        string target = Path.Combine(path1: directory.Path, path2: OutputFileName);
        string retained = Path.Combine(path1: directory.Path, path2: "installed");
        byte[] bytes = RandomNumberGenerator.GetBytes(64);
        var writer = new ProtectedArtifactWriter(() =>
        {
            File.Move(sourceFileName: target, destFileName: retained);
            if (replaceTarget) File.WriteAllBytes(target, [1, 2, 3]);
        });
        using var preparation = await writer.PrepareAsync(ArtifactKind.Configuration, target, bytes).ConfigureAwait(continueOnCapturedContext: true);
        ProtectedArtifactCommitResult result = await preparation.CommitAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await File.ReadAllBytesAsync(retained).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(bytes);
        await Assert.That(File.GetUnixFileMode(retained)).IsEqualTo(OwnerOnly);
        await Assert.That(result.InstallationEstablished).IsTrue();
        await Assert.That(result.VerificationSucceeded).IsFalse();
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(preparation.EstablishedResult).IsEqualTo(result);
        await Assert.That(preparation.CleanupFailed).IsFalse();
    }

    [Test]
    public async Task PostPublicationExceptionRetainsInstallationBeforeCleanup()
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("actual-linux-required");
        using var directory = new TestDirectory();
        string target = Path.Combine(path1: directory.Path, path2: OutputFileName);
        byte[] bytes = RandomNumberGenerator.GetBytes(64);
        var writer = new ProtectedArtifactWriter(() => throw new InvalidOperationException("synthetic-inspection-fault"));
        using var preparation = await writer.PrepareAsync(ArtifactKind.Configuration, target, bytes).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(async () => await preparation.CommitAsync().ConfigureAwait(continueOnCapturedContext: true)).Throws<InvalidOperationException>();
        await Assert.That(preparation.EstablishedResult!.InstallationEstablished).IsTrue();
        await Assert.That(preparation.EstablishedResult!.VerificationSucceeded).IsFalse();
        await Assert.That(preparation.CleanupFailed).IsFalse();
        await Assert.That(await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(bytes);
    }

    [Test]
    public async Task ResultFactoriesRejectFictionalWrittenRefusals()
    {
        await Assert.That(() => ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.Written))
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => ProtectedArtifactCommitResult.NotInstalled((ProtectedArtifactStatus)999))
            .Throws<ArgumentOutOfRangeException>();
        ProtectedArtifactCommitResult result = ProtectedArtifactCommitResult.InstalledVerified().WithCleanupFailure();
        await Assert.That(result.InstallationEstablished).IsTrue();
        await Assert.That(result.VerificationSucceeded).IsTrue();
        await Assert.That(result.CleanupFailed).IsTrue();
        await Assert.That(result.Succeeded).IsFalse();
    }

    [Test]
    public async Task ExistingTargetIsNeverChanged()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        string target = Path.Combine(path1: directory.Path, path2: OutputFileName);
        byte[] original = RandomNumberGenerator.GetBytes(64);
        await File.WriteAllBytesAsync(target, original).ConfigureAwait(continueOnCapturedContext: true);
        using var preparation = await new ProtectedArtifactWriter().PrepareAsync(
            ArtifactKind.Environment, target, RandomNumberGenerator.GetBytes(64)).ConfigureAwait(continueOnCapturedContext: true);
        ProtectedArtifactCommitResult result = await preparation.CommitAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Status).IsEqualTo(ProtectedArtifactStatus.TargetExists);
        await Assert.That(result.InstallationEstablished).IsFalse();
        await Assert.That(await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(original);
        await Assert.That(Directory.GetFileSystemEntries(directory.Path)).IsEquivalentTo([target]);
    }

    [Test]
    public async Task RacingPreparationsHaveExactlyOneWinner()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        string target = Path.Combine(path1: directory.Path, path2: OutputFileName);
        byte[] first = RandomNumberGenerator.GetBytes(64);
        byte[] second = RandomNumberGenerator.GetBytes(64);
        var writer = new ProtectedArtifactWriter();
        TimeSpan timeout = TimeSpan.FromSeconds(10);
        int ready = 0;
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<ProtectedArtifactCommitResult> Commit(byte[] payload)
        {
            using var prepared = await writer.PrepareAsync(ArtifactKind.Environment, target, payload)
                .ConfigureAwait(continueOnCapturedContext: true);
            if (Interlocked.Increment(ref ready) == 2) start.SetResult();
            await start.Task.WaitAsync(timeout).ConfigureAwait(continueOnCapturedContext: false);
            return await prepared.CommitAsync().ConfigureAwait(continueOnCapturedContext: true);
        }
        ProtectedArtifactCommitResult[] results = await Task.WhenAll(Commit(first), Commit(second))
            .WaitAsync(timeout).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(results.Count(result => result.Succeeded)).IsEqualTo(1);
        int winner = results[0].Succeeded ? 0 : 1;
        ProtectedArtifactCommitResult loser = results[1 - winner];
        await Assert.That(loser.Status).IsEqualTo(ProtectedArtifactStatus.TargetChanged);
        await Assert.That(loser.InstallationEstablished).IsFalse();
        await Assert.That(loser.VerificationSucceeded).IsFalse();
        await Assert.That(await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(winner == 0 ? first : second);
        await Assert.That(File.GetUnixFileMode(target)).IsEqualTo(OwnerOnly);
        await Assert.That(Directory.GetFileSystemEntries(directory.Path)).IsEquivalentTo([target]);
    }

    [Test]
    public async Task TargetAppearingAfterPrepareSurvivesCommit()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        string target = Path.Combine(path1: directory.Path, path2: OutputFileName);
        using var preparation = await new ProtectedArtifactWriter().PrepareAsync(
            ArtifactKind.Environment, target, RandomNumberGenerator.GetBytes(64)).ConfigureAwait(continueOnCapturedContext: true);
        byte[] competing = RandomNumberGenerator.GetBytes(64);
        await File.WriteAllBytesAsync(target, competing).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That((await preparation.CommitAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.TargetChanged);
        await Assert.That(await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(competing);
        await Assert.That(Directory.GetFileSystemEntries(directory.Path)).IsEquivalentTo([target]);
    }

    [Test]
    public async Task CancellationAndDisposalLeaveNoStagedBytes()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        var writer = new ProtectedArtifactWriter();
        using var cancellation = new CancellationTokenSource();
        using var preparation = await writer.PrepareAsync(
            ArtifactKind.Environment, Path.Combine(path1: directory.Path, path2: "cancelled"), RandomNumberGenerator.GetBytes(64)).ConfigureAwait(continueOnCapturedContext: true);
        await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(async () => await preparation.CommitAsync(cancellation.Token).ConfigureAwait(continueOnCapturedContext: true)).Throws<OperationCanceledException>();
        {
            using var uncommitted = await writer.PrepareAsync(
                ArtifactKind.Environment, Path.Combine(path1: directory.Path, path2: "disposed"), RandomNumberGenerator.GetBytes(64)).ConfigureAwait(continueOnCapturedContext: true);
            _ = uncommitted;
        }
        await Assert.That(async () => await writer.PrepareAsync(
            ArtifactKind.Environment, Path.Combine(path1: directory.Path, path2: "pre-cancelled"),
            RandomNumberGenerator.GetBytes(64), cancellation.Token).ConfigureAwait(continueOnCapturedContext: true)).Throws<OperationCanceledException>();
        await Assert.That(Directory.GetFileSystemEntries(directory.Path)).IsEmpty();
    }

    [Test]
    public async Task LinksDirectoriesAndPublicDestinationAreRefused()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        string link = Path.Combine(path1: directory.Path, path2: "dangling");
        File.CreateSymbolicLink(path: link, pathToTarget: Path.Combine(path1: directory.Path, path2: "absent"));
        string child = Path.Combine(path1: directory.Path, path2: "child");
        Directory.CreateDirectory(child);
        string parentLink = Path.Combine(path1: directory.Path, path2: "parent-link");
        Directory.CreateSymbolicLink(path: parentLink, pathToTarget: child);
        foreach (string target in new[] { link, child, Path.Combine(path1: parentLink, path2: OutputFileName), "-", "/dev/null" })
        {
            using var preparation = await new ProtectedArtifactWriter().PrepareAsync(
                ArtifactKind.Environment, target, RandomNumberGenerator.GetBytes(64)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That((await preparation.CommitAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.UnsafeTarget);
        }
        await Assert.That(Directory.GetFileSystemEntries(child)).IsEmpty();
        await Assert.That(File.Exists(Path.Combine(path1: directory.Path, path2: "absent"))).IsFalse();
    }

    [Test]
    public async Task WritableParentCannotStagePrivateBytes()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        File.SetUnixFileMode(directory.Path, OwnerOnly | UnixFileMode.UserExecute | UnixFileMode.OtherWrite);
        using var preparation = await new ProtectedArtifactWriter().PrepareAsync(
            ArtifactKind.Environment, Path.Combine(path1: directory.Path, path2: OutputFileName), RandomNumberGenerator.GetBytes(64)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That((await preparation.CommitAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.UnsafeTarget);
        await Assert.That(Directory.GetFileSystemEntries(directory.Path)).IsEmpty();
    }

    [Test]
    public async Task PermissionChangeBetweenPrepareAndCommitFailsClosed()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        using var preparation = await new ProtectedArtifactWriter().PrepareAsync(
            ArtifactKind.Environment, Path.Combine(path1: directory.Path, path2: OutputFileName), RandomNumberGenerator.GetBytes(64)).ConfigureAwait(continueOnCapturedContext: true);
        File.SetUnixFileMode(directory.Path, OwnerOnly | UnixFileMode.UserExecute | UnixFileMode.OtherWrite);
        await Assert.That((await preparation.CommitAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.UnsafeTarget);
        await Assert.That(Directory.GetFileSystemEntries(directory.Path)).IsEmpty();
    }

    [Test]
    public async Task ParentReplacementCannotRedirectPreparedOutput()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        string parent = Path.Combine(path1: directory.Path, path2: "parent");
        string moved = Path.Combine(path1: directory.Path, path2: "moved");
        Directory.CreateDirectory(parent);
        using var preparation = await new ProtectedArtifactWriter().PrepareAsync(
            ArtifactKind.Environment, Path.Combine(path1: parent, path2: OutputFileName), RandomNumberGenerator.GetBytes(64)).ConfigureAwait(continueOnCapturedContext: true);
        Directory.Move(sourceDirName: parent, destDirName: moved);
        Directory.CreateDirectory(parent);
        await Assert.That((await preparation.CommitAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.TargetChanged);
        await Assert.That(Directory.GetFileSystemEntries(parent)).IsEmpty();
        await Assert.That(Directory.GetFileSystemEntries(moved)).IsEmpty();
    }

    [Test]
    public async Task PrivateStagingHasNoReplaceableDirectoryEntry()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        using var preparation = await new ProtectedArtifactWriter().PrepareAsync(
            ArtifactKind.Environment, Path.Combine(path1: directory.Path, path2: OutputFileName), RandomNumberGenerator.GetBytes(64)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(Directory.GetFileSystemEntries(directory.Path)).IsEmpty();
    }

    [Test]
    public async Task BoundsRejectBeforeStagingAndUnknownKindStillUsesPrivateFile()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        var writer = new ProtectedArtifactWriter();
        string target = Path.Combine(path1: directory.Path, path2: OutputFileName);
        foreach (byte[] bytes in new[] { Array.Empty<byte>(), RandomNumberGenerator.GetBytes(ProtectedArtifactWriter.MaximumBytes + 1) })
        {
            using var rejected = await writer.PrepareAsync(ArtifactKind.Environment, target, bytes).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That((await rejected.CommitAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.InvalidRequest);
            await Assert.That(Directory.GetFileSystemEntries(directory.Path)).IsEmpty();
        }
        byte[] unknown = RandomNumberGenerator.GetBytes(32);
        using var preparation = await writer.PrepareAsync((ArtifactKind)999, target, unknown).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That((await preparation.CommitAsync().ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsTrue();
        await Assert.That(await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(unknown);
        await Assert.That(File.GetUnixFileMode(target)).IsEqualTo(OwnerOnly);
    }

    [Test]
    public async Task SymlinkInstalledAfterPrepareCannotReceiveBytes()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TestDirectory();
        string target = Path.Combine(path1: directory.Path, path2: OutputFileName);
        string original = Path.Combine(path1: directory.Path, path2: "original");
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        await File.WriteAllBytesAsync(original, bytes).ConfigureAwait(continueOnCapturedContext: true);
        using var preparation = await new ProtectedArtifactWriter().PrepareAsync(
            ArtifactKind.Environment, target, RandomNumberGenerator.GetBytes(64)).ConfigureAwait(continueOnCapturedContext: true);
        File.CreateSymbolicLink(path: target, pathToTarget: original);
        await Assert.That((await preparation.CommitAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.TargetChanged);
        await Assert.That(await File.ReadAllBytesAsync(original).ConfigureAwait(continueOnCapturedContext: true)).IsEquivalentTo(bytes);
        await Assert.That(new FileInfo(target).LinkTarget).IsEqualTo(original);
        await Assert.That(Directory.GetFileSystemEntries(directory.Path)).IsEquivalentTo([target, original]);
    }
}

internal sealed class TestDirectory : IDisposable
{
    internal TestDirectory()
    {
        Path = System.IO.Path.Combine(path1: System.IO.Path.GetTempPath(), path2: "event-artifacts-" + Guid.CreateVersion7().ToString("N"));
        Directory.CreateDirectory(Path);
        if (OperatingSystem.IsLinux())
            File.SetUnixFileMode(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    internal string Path { get; }

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
