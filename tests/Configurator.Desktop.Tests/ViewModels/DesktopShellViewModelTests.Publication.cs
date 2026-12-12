namespace Configurator.Desktop.Tests.ViewModels;

using System.Text;
using System.Text.Json.Nodes;
using Configurator.Artifacts;
using Configurator.Desktop.ViewModels;
using Configurator.Desktop.ViewModels.Fields;

internal sealed partial class DesktopShellViewModelTests
{
    [Test]
    [Arguments("config")]
    [Arguments("environment")]
    [Arguments("yaml")]
    [Arguments("notes")]
    public async Task DeclaredFormatsPrepareAndConsumeExactlyOneRestrictedOutput(string artifact)
    {
        ReadOnlyMemory<byte> held = default;
        string output = string.Empty;
        using var shell = CreateShell(save: (_, bytes, _) =>
        {
            held = bytes;
            output = Encoding.UTF8.GetString(bytes.Span);
            return Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified());
        });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.ArtifactId = artifact;
        await Assert.That(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        await Assert.That(shell.Publisher.Preparation!.ArtifactId).IsEqualTo(artifact);
        await Assert.That(shell.Publisher.Preparation.InputRevision).IsEqualTo(shell.Workspace.Form!.InputRevision);
        await Assert.That(shell.Publisher.SaveSelectionCommand.CanExecute(null)).IsTrue();
        await Assert.That((await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsTrue();
        await Assert.That(output).Contains("Example service");
        await Assert.That(held.ToArray().All(value => value == 0)).IsTrue();
        await Assert.That(shell.Publisher.Preparation).IsNull();
        await Assert.That(shell.Publisher.SaveSelectionCommand.CanExecute(null)).IsFalse();
        await Assert.That((await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.InvalidRequest);
    }

    [Test]
    public async Task UnsupportedHostRefusesDirectSingleAndBundleSaveWithoutNativeFallback()
    {
        int writes = 0;
        using var shell = CreateShell(save: (_, _, _) =>
        {
            writes++;
            return Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified());
        }, protectedOutputAvailable: false);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        await Assert.That(shell.Publisher.SaveSelectionCommand.CanExecute(null)).IsFalse();
        await Assert.That((await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.UnsupportedPlatform);
        await Assert.That(await shell.Publisher.PrepareBundleAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        await Assert.That(shell.Publisher.SaveSelectionCommand.CanExecute(null)).IsFalse();
        await Assert.That(await shell.Publisher.SaveBundleAsync().ConfigureAwait(continueOnCapturedContext: true)).IsNull();
        await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
        await Assert.That(writes).IsEqualTo(0);
    }

    [Test]
    [Arguments("../escape.json")]
    [Arguments("/tmp/escape.json")]
    [Arguments("-")]
    public async Task UnsafeFilenameCannotReachProtectedWriter(string name)
    {
        bool reached = false;
        using var shell = CreateShell(save: (_, _, _) =>
        {
            reached = true;
            return Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified());
        });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.FileName = name;
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That((await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.UnsafeTarget);
        await Assert.That(reached).IsFalse();
    }

    [Test]
    public async Task InactiveAndEmptyBundleSelectionsCannotEnableSave()
    {
        JsonObject source = JsonNode.Parse(DesktopApplicationTests.Definition())!.AsObject();
        source["artifacts"]![0]!["projection"]!["when"] =
            JsonNode.Parse("""{"op":"equals","reference":{"scope":"root","path":"/mode"},"value":"remote"}""");
        using var shell = CreateShell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes(source.ToJsonString())).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await shell.Publisher.PrepareBundleAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Invalid);
        await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
        shell.Workspace.Form!.GetFieldEditor("mode").Input.Text = "remote";
        await Assert.That(await shell.Publisher.PrepareBundleAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        shell.Publisher.ArtifactSelections.Single(item => item.Id == "config").IsSelected = false;
        await Assert.That(shell.Publisher.SelectedArtifactIds.Count).IsEqualTo(0);
        await Assert.That(await shell.Publisher.PrepareBundleAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Invalid);
        await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
    }

    [Test]
    public async Task InvalidStructuredInputsDisableSaveAndRequestErrorFocus()
    {
        using var shell = CreateShell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        shell.Workspace.Form!.GetFieldEditor("owner").Input.Text = """{"age":"invalid"}""";
        await Assert.That(shell.Workspace.Validate()).IsFalse();
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That(shell.Workspace.FirstError).IsNotNull();
        var owner = (ObjectFieldViewModel)shell.Workspace.FirstError!;
        await Assert.That(owner.Children.Single(item => item.Id == "age").FocusRequestVersion > 0).IsTrue();
        await Assert.That(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Invalid);
    }

    [Test]
    public async Task CreateOnlySingleAndBundlePublicationPreserveExistingDestination()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TemporaryDirectory();
        using var shell = CreateNativeShell(directory.Path);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        string existing = Path.Combine(path1: directory.Path, path2: "service.json");
        await File.WriteAllTextAsync(path: existing, contents: "existing-data").ConfigureAwait(continueOnCapturedContext: true);
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That((await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.TargetExists);
        shell.Publisher.SelectArtifact("environment", selected: true);
        await shell.Publisher.PrepareBundleAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That((await shell.Publisher.SaveBundleAsync().ConfigureAwait(continueOnCapturedContext: true))!.Succeeded).IsFalse();
        await Assert.That(File.Exists(Path.Combine(path1: directory.Path, path2: "service.env"))).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(existing).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("existing-data");
        File.Delete(existing);
        await shell.Publisher.PrepareBundleAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That((await shell.Publisher.SaveBundleAsync().ConfigureAwait(continueOnCapturedContext: true))!.Succeeded).IsTrue();
        await Assert.That(File.Exists(existing)).IsTrue();
        await Assert.That(File.Exists(Path.Combine(path1: directory.Path, path2: "service.env"))).IsTrue();
    }

    [Test]
    public async Task FailedSaveErasesNativeBufferAndCannotBeRetriedWithoutPreparation()
    {
        ReadOnlyMemory<byte> held = default;
        using var shell = CreateShell(save: (_, bytes, _) =>
        {
            held = bytes;
            throw new IOException("synthetic-private-path");
        });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That((await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.IoFailure);
        await Assert.That(held.ToArray().All(value => value == 0)).IsTrue();
        await Assert.That(shell.Status).IsEqualTo("save-failed:IoFailure");
        await Assert.That(shell.IsBusy).IsFalse();
        await Assert.That((await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true)).Status).IsEqualTo(ProtectedArtifactStatus.InvalidRequest);
    }
}
