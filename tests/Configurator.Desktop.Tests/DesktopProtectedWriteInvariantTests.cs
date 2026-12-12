namespace Configurator.Desktop.Tests;

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Desktop.ViewModels;

internal sealed class DesktopProtectedWriteInvariantTests
{
    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task InstalledSaveRetainsVerificationAndCleanupWithoutClaimingCompleteSuccess(
        bool verificationSucceeded, bool cleanupFailed)
    {
        ProtectedArtifactCommitResult established = verificationSucceeded
            ? ProtectedArtifactCommitResult.InstalledVerified()
            : ProtectedArtifactCommitResult.InstalledUnverified();
        if (cleanupFailed) established = established.WithCleanupFailure();
        using var shell = DesktopTestContext.Root((_, _, _) => Task.FromResult(established),
            "/synthetic/private-output", protectedOutputAvailable: true);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        ProtectedArtifactCommitResult result = await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result).IsEqualTo(established);
        await Assert.That(result.InstallationEstablished).IsTrue();
        await Assert.That(result.VerificationSucceeded).IsEqualTo(verificationSucceeded);
        await Assert.That(result.CleanupFailed).IsEqualTo(cleanupFailed);
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(shell.Status).Contains(verificationSucceeded ? "installed-verified" : "installed-unverified");
        await Assert.That(shell.Status).Contains("current-integrity-not-guaranteed");
        if (cleanupFailed) await Assert.That(shell.Status).Contains("cleanup-failed");
        await Assert.That(shell.Status).DoesNotContain("save-complete");
        await Assert.That(shell.Status).DoesNotContain("/synthetic/private-output");
        await Assert.That(shell.Status).DoesNotContain("Example service");
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That(shell.Publisher.Preparation).IsNull();
    }

    [Test]
    public async Task DesktopWorkflowCreatesOwnerOnlyArtifactAndRefusesOverwrite()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-native-" + Guid.CreateVersion7().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            using var shell = DesktopTestContext.Root(outputDirectory: directory);
            await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
            await Assert.That(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
            await Assert.That((await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsTrue();
            string target = Path.Combine(path1: directory, path2: shell.Publisher.FileName);
            byte[] original = await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(File.GetUnixFileMode(target)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            shell.Workspace.Form!.GetFieldEditor("name").Input.Text = "Replacement";
            await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
            ProtectedArtifactCommitResult conflict = await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(conflict.Status).IsEqualTo(ProtectedArtifactStatus.TargetExists);
            await Assert.That(conflict.InstallationEstablished).IsFalse();
            await Assert.That((await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(original)).IsTrue();
            await Assert.That(shell.Publisher.CanSave).IsFalse();
            await Assert.That(Directory.GetFileSystemEntries(directory)).IsEquivalentTo([target]);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CancellationCannotRetractAnInstalledUnverifiedSaveResult(bool cleanupFailed)
    {
        using var cancellation = new CancellationTokenSource();
        using var shell = DesktopTestContext.Root(async (_, _, _) =>
        {
            await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
            ProtectedArtifactCommitResult installed = ProtectedArtifactCommitResult.InstalledUnverified();
            return cleanupFailed ? installed.WithCleanupFailure() : installed;
        }, protectedOutputAvailable: true);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        ProtectedArtifactCommitResult result = await shell.Publisher.SaveAsync(cancellationToken: cancellation.Token).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.InstallationEstablished).IsTrue();
        await Assert.That(result.VerificationSucceeded).IsFalse();
        await Assert.That(result.CleanupFailed).IsEqualTo(cleanupFailed);
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That(shell.Status).DoesNotContain("save-complete");
        ProtectedArtifactPublicationReceipt receipt = shell.Publisher.PublicationHistory.Single();
        await Assert.That(receipt.Outcomes.Single().Result).IsEqualTo(result);
        await Assert.That(receipt.CompletionCode).IsEqualTo(ProtectedArtifactBundleCompletionCode.Cancelled);
    }

    [Test]
    public async Task DesktopDependencyUsesSharedCreateOnlyWriter()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-desktop-" + Guid.CreateVersion7().ToString("N"));
        Directory.CreateDirectory(directory);
        string target = Path.Combine(path1: directory, path2: "output");
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        try
        {
            var writer = new ProtectedArtifactWriter();
            using var preparation = await writer.PrepareAsync(ArtifactKind.Unknown, target, bytes).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That((await preparation.CommitAsync().ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsTrue();
            using var overwrite = await writer.PrepareAsync(
                ArtifactKind.Unknown, target, RandomNumberGenerator.GetBytes(64)).ConfigureAwait(continueOnCapturedContext: true);
            ProtectedArtifactCommitResult conflict = await overwrite.CommitAsync().ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(conflict.Status).IsEqualTo(ProtectedArtifactStatus.TargetExists);
            await Assert.That(conflict.InstallationEstablished).IsFalse();
            await Assert.That((await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(bytes)).IsTrue();
            await Assert.That(File.GetUnixFileMode(target)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            await Assert.That(Directory.GetFileSystemEntries(directory)).IsEquivalentTo([target]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task UnprovedHostsCannotEnableProtectedSave()
    {
        bool supported = OperatingSystem.IsLinux()
            && RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.Arm64;
        await Assert.That(new ProtectedArtifactWriter().IsAvailable).IsEqualTo(supported);
    }
}
