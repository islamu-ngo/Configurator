namespace Configurator.Desktop.Tests;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Input;
using Configurator.Artifacts;
using Configurator.Desktop.ViewModels;

internal sealed partial class DesktopApplicationTests
{
    [Test]
    [Arguments("config")]
    [Arguments("environment")]
    [Arguments("yaml")]
    [Arguments("notes")]
    public async Task GenericArtifactIdsSaveAllDeclaredFormats(string artifactId)
    {
        byte[] written = [];
        using var shell = Shell((_, bytes, _) =>
        {
            written = bytes.ToArray();
            return Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified());
        });
        try
        {
            await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
            shell.Publisher.ArtifactId = artifactId;
            await Assert.That(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
            await Assert.That(shell.Publisher.Preparation!.ArtifactId).IsEqualTo(artifactId);
            await Assert.That(shell.Publisher.Preparation.InputRevision).IsEqualTo(shell.Workspace.Form!.InputRevision);
            await Assert.That((await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsTrue();
            string output = Encoding.UTF8.GetString(written);
            await Assert.That(output).Contains("Example service");
            if (artifactId == "config")
            {
                using var parsed = JsonDocument.Parse(written);
                await Assert.That(parsed.RootElement.GetProperty("name").GetString()).IsEqualTo("Example service");
            }
            await Assert.That(shell.Publisher.CanSave).IsFalse();
            await Assert.That(shell.Publisher.Preparation).IsNull();
            await Assert.That((await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.InvalidRequest);
        }
        finally { CryptographicOperations.ZeroMemory(written); }
    }

    [Test]
    public async Task InputsTargetsAndDefinitionReplacementInvalidatePreparations()
    {
        using var shell = Shell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        shell.Workspace.Form!.GetFieldEditor("name").Input.Text = "Updated";
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.FileName = "other.json";
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.OutputDirectory = Path.Combine(path1: Path.GetTempPath(), path2: "different");
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.SelectArtifact("notes", selected: true);
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        string pin = shell.Loader.DefinitionPin;
        shell.ConfirmWorkspaceDiscard = _ => Task.FromResult(result: true);
        await Assert.That(await shell.Loader.LoadDefinitionBytesAsync(Definition(2)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That(shell.Loader.DefinitionPin == pin).IsFalse();
        await Assert.That(shell.Workspace.Profiles!.Target.Revision).IsEqualTo(2L);
        await Assert.That(shell.Workspace.Form.GetFieldEditor("name").Input.Text).IsEqualTo("Example service");
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        var active = shell.Workspace.Form;
        var prepared = shell.Publisher.Preparation;
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes("{}")).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(active);
        await Assert.That(shell.Publisher.Preparation).IsSameReferenceAs(prepared);
    }

    [Test]
    public async Task FailedProtectedSaveConsumesOutputAndZeroesNativeBuffer()
    {
        ReadOnlyMemory<byte> observed = default;
        using var shell = Shell((_, bytes, _) =>
        {
            observed = bytes;
            return Task.FromResult(ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.UnsafeTarget));
        });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That((await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.UnsafeTarget);
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That(shell.Status).IsEqualTo("save-failed:UnsafeTarget");
        await Assert.That(observed.Span.ToArray().All(value => value == 0)).IsTrue();
        await Assert.That((await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.InvalidRequest);
    }

    [Test]
    public async Task StaleSaveCompletionCannotOverwriteNewDefinitionState()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken observed = default;
        using var shell = Shell(async (_, _, cancellation) =>
        {
            observed = cancellation;
            started.SetResult();
            await finish.Task.ConfigureAwait(continueOnCapturedContext: true);
            return ProtectedArtifactCommitResult.InstalledVerified();
        });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        Task<ProtectedArtifactCommitResult> pending = shell.Publisher.SaveAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition(2)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(observed.IsCancellationRequested).IsTrue();
        finish.SetResult();
        await Assert.That((await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsTrue();
        await Assert.That(shell.Status).IsEqualTo("definition-loaded");
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That(shell.Workspace.Profiles!.Target.Revision).IsEqualTo(2L);
    }

    [Test]
    public async Task CancellationConsumesOutputWithoutRestoringSave()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = Shell(async (_, _, cancellation) =>
        {
            using var subscription = cancellation.Register(() => cancelled.TrySetResult());
            started.SetResult();
            await cancelled.Task.ConfigureAwait(continueOnCapturedContext: true);
            cancellation.ThrowIfCancellationRequested();
            return ProtectedArtifactCommitResult.InstalledVerified();
        });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        var pending = shell.Publisher.SaveAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        shell.Cancel();
        await Assert.That((await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.InvalidRequest);
        await Assert.That(shell.Status).IsEqualTo("operation-cancelled");
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That(shell.Publisher.IsSaving).IsFalse();
    }

    [Test]
    [Arguments("../output.json")]
    [Arguments("-")]
    [Arguments("/tmp/output.json")]
    public async Task UnsafeNamesNeverReachNativeOutput(string fileName)
    {
        bool reached = false;
        using var shell = Shell((_, _, _) =>
        {
            reached = true;
            return Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified());
        });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.FileName = fileName;
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That((await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.UnsafeTarget);
        await Assert.That(reached).IsFalse();
        await Assert.That(shell.Publisher.CanSave).IsFalse();
    }

    [Test]
    public async Task UnsupportedHostHasNoPrivateSaveFallback()
    {
        bool reached = false;
        using var shell = DesktopTestContext.Root((_, _, _) =>
        {
            reached = true;
            return Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified());
        }, Path.GetTempPath(), protectedOutputAvailable: false);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That((await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.UnsupportedPlatform);
        await Assert.That(reached).IsFalse();
        using var native = DesktopTestContext.Root();
        await Assert.That(native.Publisher.ProtectedSaveAvailable).IsEqualTo(OperatingSystem.IsLinux());
    }

    [Test]
    public async Task ExplicitLocalPathPinsAdmittedBytesUntilUserReloads()
    {
        string path = Path.Combine(path1: Path.GetTempPath(), path2: $"configurator-definition-{Guid.CreateVersion7():N}.json");
        using var shell = Shell();
        try
        {
            await File.WriteAllBytesAsync(path, Definition()).ConfigureAwait(continueOnCapturedContext: true);
            shell.Loader.DefinitionPath = path;
            await Assert.That(await shell.Loader.LoadDefinitionAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
            var pin = shell.Workspace.Profiles!.Target.Digest;
            await File.WriteAllBytesAsync(path, Definition(2)).ConfigureAwait(continueOnCapturedContext: true);
            await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(shell.Workspace.Profiles!.Target.Digest).IsEqualTo(pin);
            await Assert.That(shell.Publisher.Preparation!.InputRevision).IsEqualTo(shell.Workspace.Form!.InputRevision);
            await Assert.That(await shell.Loader.LoadDefinitionAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
            await Assert.That(shell.Workspace.Profiles!.Target.Revision).IsEqualTo(2L);
            await Assert.That(shell.Publisher.CanSave).IsFalse();
        }
        finally { File.Delete(path); }
    }

    [Test]
    public async Task NoDefinitionMeansNoDefaultTargetOrArtifact()
    {
        using var shell = Shell();
        await Assert.That(shell.Workspace.Form).IsNull();
        await Assert.That(shell.Publisher.Artifacts.Count).IsEqualTo(0);
        await Assert.That(shell.Publisher.CanPrepare).IsFalse();
        await Assert.That(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Invalid);
        await Assert.That((await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.InvalidRequest);
    }

    [Test]
    public async Task PreparationMetadataAndDiagnosticsNeverContainProtectedAnswersOrBytes()
    {
        string marker = "Private-" + Guid.CreateVersion7().ToString("N");
        using var shell = Shell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Workspace.Form!.GetFieldEditor("owner").Input.Text =
            JsonSerializer.Serialize(new { name = marker });
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.Publisher.Preparation).IsNotNull();
        await Assert.That(JsonSerializer.Serialize(shell.Publisher.Preparation)).DoesNotContain(marker, StringComparison.Ordinal);
        await Assert.That(shell.Status).DoesNotContain(marker, StringComparison.Ordinal);
        await Assert.That(shell.ToString()).DoesNotContain(marker, StringComparison.Ordinal);
        shell.Workspace.Form.GetFieldEditor("owner").Input.Text = marker;
        shell.Workspace.Validate();
        await Assert.That(shell.Status).DoesNotContain(marker, StringComparison.Ordinal);
        await Assert.That(shell.Publisher.CanSave).IsFalse();
    }
}
