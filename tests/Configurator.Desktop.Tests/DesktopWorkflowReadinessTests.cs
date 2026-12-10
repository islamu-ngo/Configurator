namespace Configurator.Desktop.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Desktop.ViewModels;

public sealed class DesktopWorkflowReadinessTests
{
    [Test]
    public async Task InactiveBundleSelectionCannotEnableSaveAndCorrectionPreparesCurrentOutput()
    {
        JsonObject source = JsonNode.Parse(DesktopApplicationTests.Definition())!.AsObject();
        source["artifacts"]![0]!["projection"]!["when"] = JsonNode.Parse("""
            {"op":"equals","reference":{"scope":"root","path":"/mode"},"value":"remote"}
            """);
        using var shell = DesktopTestContext.Root();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes(source.ToJsonString()));
        await Assert.That(await shell.Publisher.PrepareBundleAsync()).IsEqualTo(DesktopPreparationOutcome.Invalid);
        await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
        shell.Workspace.Form!.Fields.Single(input => input.Definition.Id == "mode").Text = "remote";
        await Assert.That(await shell.Publisher.PrepareBundleAsync()).IsEqualTo(DesktopPreparationOutcome.Prepared);
        await Assert.That(shell.Publisher.CanSaveBundle).IsEqualTo(shell.Publisher.ProtectedSaveAvailable);
        shell.Publisher.SelectArtifact("config", false);
        await Assert.That(await shell.Publisher.PrepareBundleAsync()).IsEqualTo(DesktopPreparationOutcome.Invalid);
        await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
    }

    [Test]
    public async Task ConflictingBundleFileNamesCannotEnableSave()
    {
        JsonObject source = JsonNode.Parse(DesktopApplicationTests.Definition())!.AsObject();
        source["artifacts"]![1]!["fileName"] = "SERVICE.JSON";
        using var shell = DesktopTestContext.Root();
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes(source.ToJsonString()))).IsFalse();
        await Assert.That(await shell.Publisher.PrepareBundleAsync()).IsEqualTo(DesktopPreparationOutcome.Invalid);
        await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition());
        await Assert.That(await shell.Publisher.PrepareBundleAsync()).IsEqualTo(DesktopPreparationOutcome.Prepared);
    }

    [Test]
    public async Task DisabledProtectedCapabilityCannotPublishBundleEvenThroughDirectSave()
    {
        using var directory = new TemporaryDirectory();
        using var shell = DesktopTestContext.Root(
            (_, _, _) => Task.FromResult(ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.UnsupportedPlatform)),
            directory.Path, protectedOutputAvailable: false);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition());
        await Assert.That(await shell.Publisher.PrepareBundleAsync()).IsEqualTo(DesktopPreparationOutcome.Prepared);
        await shell.Publisher.SaveBundleAsync();
        await Assert.That(Directory.GetFiles(directory.Path).Length).IsEqualTo(0);
        await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
        await Assert.That(shell.Publisher.IsSaving).IsFalse();
    }

    [Test]
    [Arguments("edit")]
    [Arguments("definition")]
    [Arguments("destination")]
    [Arguments("cancel")]
    [Arguments("dispose")]
    public async Task InvalidationBeforeRealNativeCommitCannotPublishOrRestoreStatus(string change)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TemporaryDirectory();
        var prepared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ReadOnlyMemory<byte> heldBytes = default;
        using var shell = DesktopTestContext.Root(async (path, bytes, cancellation) =>
        {
            heldBytes = bytes;
            using var output = await new ProtectedArtifactWriter().PrepareAsync(
                ArtifactKind.Unknown, path, bytes, cancellation);
            prepared.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
            return await output.CommitAsync(cancellation);
        }, directory.Path, protectedOutputAvailable: true);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition());
        shell.Workspace.Form!.Fields.Single(input => input.Definition.Id == "name").Text = "synthetic-private-answer";
        await shell.Publisher.PrepareAsync();
        Task<ProtectedArtifactCommitResult> save = shell.Publisher.SaveAsync();
        await prepared.Task.WaitAsync(TimeSpan.FromSeconds(10));
        switch (change)
        {
            case "edit": shell.Workspace.Form!.Fields[0].Text = "corrected"; break;
            case "definition":
                shell.ConfirmWorkspaceDiscard = _ => Task.FromResult(true);
                await Assert.That(await shell.Loader.LoadDefinitionBytesAsync(DesktopApplicationTests.Definition(2))).IsTrue();
                break;
            case "destination": shell.Publisher.OutputDirectory = directory.Path + "-synthetic-private-path"; break;
            case "cancel": shell.Cancel(); break;
            case "dispose": shell.Dispose(); break;
        }
        string currentStatus = shell.Status;
        release.SetResult();
        await save.WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.That(Directory.GetFiles(directory.Path).Length).IsEqualTo(0);
        await Assert.That(shell.Status).IsEqualTo(currentStatus);
        await Assert.That(shell.Status.Contains("synthetic-private", StringComparison.Ordinal)).IsFalse();
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That(shell.Publisher.IsSaving).IsFalse();
        await Assert.That(heldBytes.ToArray().All(value => value == 0)).IsTrue();
    }

    [Test]
    [Arguments("edit")]
    [Arguments("definition")]
    [Arguments("destination")]
    [Arguments("cancel")]
    [Arguments("dispose")]
    public async Task InvalidatedBundleCannotEnterNativePublicationOrRestoreStatus(string change)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TemporaryDirectory();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = DesktopTestContext.Root(
            (_, _, _) => Task.FromResult(ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.InvalidRequest)),
            directory.Path, protectedOutputAvailable: true, async (artifacts, destination, observe, cancellation) =>
            {
                started.SetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
                return await ProtectedArtifactBundlePublisher.PublishAsync(
                    new ProtectedArtifactWriter(), artifacts, destination, observe, cancellation);
            });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition());
        shell.Publisher.SelectArtifact("environment", true);
        await shell.Publisher.PrepareBundleAsync();
        Task<ProtectedArtifactBundleResult?> save = shell.Publisher.SaveBundleAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        switch (change)
        {
            case "edit": shell.Workspace.Form!.Fields[0].Text = "corrected"; break;
            case "definition": await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(2)); break;
            case "destination": shell.Publisher.OutputDirectory = directory.Path + "-synthetic-private-path"; break;
            case "cancel": shell.Cancel(); break;
            case "dispose": shell.Dispose(); break;
        }
        string status = shell.Status;
        release.SetResult();
        await save.WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.That(Directory.GetFiles(directory.Path).Length).IsEqualTo(0);
        await Assert.That(shell.Status).IsEqualTo(status);
        await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
        await Assert.That(shell.Publisher.IsSaving).IsFalse();
    }

    [Test]
    public async Task LateConflictPreservesExistingBytesAndRequiresFreshPreparation()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TemporaryDirectory();
        using var shell = DesktopTestContext.Root(async (path, bytes, cancellation) =>
        {
            using var output = await new ProtectedArtifactWriter().PrepareAsync(
                ArtifactKind.Unknown, path, bytes, cancellation);
            await File.WriteAllTextAsync(path, "existing-operator-data", cancellation);
            return await output.CommitAsync(cancellation);
        }, directory.Path, protectedOutputAvailable: true);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition());
        await shell.Publisher.PrepareAsync();
        ProtectedArtifactCommitResult conflict = await shell.Publisher.SaveAsync();
        await Assert.That(conflict.Status).IsEqualTo(ProtectedArtifactStatus.TargetChanged);
        await Assert.That(conflict.InstallationEstablished).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(System.IO.Path.Combine(directory.Path, "service.json")))
            .IsEqualTo("existing-operator-data");
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That(await shell.Publisher.PrepareBundleAsync()).IsEqualTo(DesktopPreparationOutcome.Prepared);
        await Assert.That((await shell.Publisher.SaveBundleAsync())!.Succeeded).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(System.IO.Path.Combine(directory.Path, "service.json")))
            .IsEqualTo("existing-operator-data");
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("configurator-desktop-readiness-").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
