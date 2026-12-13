namespace Configurator.Desktop.Tests.ViewModels;

using System.Text;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Core.Artifacts;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Platform.Storage;
using Configurator.Desktop.Platform.Threading;
using Configurator.Desktop.ViewModels.Editors;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Desktop.ViewModels.Shell;

internal sealed partial class DesktopShellViewModelTests
{
    [Test]
    public async Task SaveSelectionCommandFailsClosedWithoutPreparedOutput()
    {
        using var shell = CreateShell();
        await Assert.That(shell.Publisher.SaveSelectionCommand.CanExecute(null)).IsFalse();
    }

    [Test]
    public async Task CancellationDiscardsCurrentOperationAndReportsStableStatus()
    {
        using var shell = CreateShell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.CancelCommand.Execute(null);
        await Assert.That(shell.Status).IsEqualTo("operation-cancelled");
        await Assert.That(shell.CancelCommand.CanExecute(null)).IsTrue();
    }

    [Test]
    public async Task CancelledGenerationDiscardsLatePickerWithoutChangingDestination()
    {
        var selected = new TaskCompletionSource<Uri?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = CreateShell(new Dialogs((_, _) => selected.Task));
        string destination = shell.Publisher.OutputDirectory;
        Task<bool> pending = shell.Publisher.SelectOutputDirectoryAsync();
        shell.CancelCommand.Execute(null);
        selected.SetResult(new Uri(Path.Combine(path1: Path.GetTempPath(), path2: "discarded")));
        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Publisher.OutputDirectory).IsEqualTo(destination);
        await Assert.That(shell.Status).IsEqualTo("operation-cancelled");
    }

    [Test]
    public async Task SharedBusyGateDisablesEveryActionExceptCancellationAndRecoversReactively()
    {
        var selected = new TaskCompletionSource<Uri?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = CreateShell(new Dialogs((_, _) => selected.Task));
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        int changes = 0;
        shell.Publisher.SaveSelectionCommand.CanExecuteChanged += (_, _) => changes++;
        Task<bool> pending = shell.Publisher.SelectOutputDirectoryAsync();
        await Assert.That(shell.IsBusy).IsTrue();
        await Assert.That(shell.IsSelecting).IsTrue();
        await Assert.That(shell.Loader.LoadDefinitionCommand.CanExecute(null)).IsFalse();
        await Assert.That(shell.Loader.SelectDefinitionCommand.CanExecute(null)).IsFalse();
        await Assert.That(shell.Workspace.ValidateCommand.CanExecute(null)).IsFalse();
        await Assert.That(shell.Publisher.PrepareSelectionCommand.CanExecute(null)).IsFalse();
        await Assert.That(shell.Publisher.SaveSelectionCommand.CanExecute(null)).IsFalse();
        await Assert.That(shell.ImportReview.ImportFileCommand.CanExecute(null)).IsFalse();
        await Assert.That(shell.ImportReview.SelectImportCommand.CanExecute(null)).IsFalse();
        await Assert.That(shell.Publisher.SelectOutputDirectoryCommand.CanExecute(null)).IsFalse();
        await Assert.That(shell.CancelCommand.CanExecute(null)).IsTrue();
        selected.SetResult(null);
        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.IsBusy).IsFalse();
        await Assert.That(shell.Publisher.SaveSelectionCommand.CanExecute(null)).IsEqualTo(shell.Publisher.ProtectedSaveAvailable);
        await Assert.That(changes > 0).IsTrue();
        await Assert.That(shell.FocusTarget).IsEqualTo("SelectOutput");
    }

    [Test]
    [Arguments("edit")]
    [Arguments("definition")]
    [Arguments("definition-path")]
    [Arguments("artifact")]
    [Arguments("filename")]
    [Arguments("destination")]
    [Arguments("import-path")]
    [Arguments("bundle-selection")]
    [Arguments("cancel")]
    [Arguments("dispose")]
    public async Task EveryInvalidationFencesNativeCommitAndZeroesItsOwnedBuffer(string change)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TemporaryDirectory();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ReadOnlyMemory<byte> held = default;
        using var shell = CreateShell(save: async (path, bytes, token) =>
        {
            held = bytes;
            using ProtectedArtifactPreparation staged = await new ProtectedArtifactWriter()
                .PrepareAsync(ArtifactKind.Unknown, path, bytes, token).ConfigureAwait(continueOnCapturedContext: true);
            started.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            return await staged.CommitAsync(token).ConfigureAwait(continueOnCapturedContext: true);
        }, outputDirectory: directory.Path);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Workspace.Form!.GetFieldEditor("owner").Input.Text =
            """{"name":"synthetic-private-answer"}""";
        await Assert.That(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        Task<ProtectedArtifactCommitResult> pending = shell.Publisher.SaveAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            await Assert.That(held.IsEmpty).IsFalse();
            await ChangeAsync(shell, change).ConfigureAwait(continueOnCapturedContext: true);
            string status = shell.Status;
            await Assert.That(held.ToArray().Any(value => value != 0)).IsTrue();
            release.SetResult();
            await Assert.That((await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).Status)
                .IsEqualTo(ProtectedArtifactStatus.InvalidRequest);
            await Assert.That(Directory.GetFiles(directory.Path).Length).IsEqualTo(0);
            await Assert.That(shell.Status).IsEqualTo(status);
            await Assert.That(shell.Status).DoesNotContain("synthetic-private");
            await Assert.That(shell.Publisher.CanSave).IsFalse();
            await Assert.That(shell.IsBusy).IsFalse();
            await Assert.That(held.ToArray().All(value => value == 0)).IsTrue();
        }
        finally { release.TrySetResult(); }
    }

    [Test]
    [Arguments("edit")]
    [Arguments("definition")]
    [Arguments("destination")]
    [Arguments("cancel")]
    [Arguments("dispose")]
    public async Task BundleInvalidationCancelsPublicationWithoutRestoringReadiness(string change)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var directory = new TemporaryDirectory();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = new PausingWriter(started: started, release: release);
        using var shell = CreateNativeShell(directory.Path, writer);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.SelectArtifact("environment", selected: true);
        await Assert.That(await shell.Publisher.PrepareBundleAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        Task<ProtectedArtifactBundleResult?> pending = shell.Publisher.SaveBundleAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            await ChangeAsync(shell, change).ConfigureAwait(continueOnCapturedContext: true);
            string status = shell.Status;
            release.SetResult();
            await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(Directory.GetFiles(directory.Path).Length).IsEqualTo(0);
            await Assert.That(shell.Status).IsEqualTo(status);
            await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
            await Assert.That(shell.IsBusy).IsFalse();
            await Assert.That(writer.Bytes.ToArray().All(value => value == 0)).IsTrue();
        }
        finally { release.TrySetResult(); }
    }

    [Test]
    [Arguments("edit")]
    [Arguments("definition")]
    [Arguments("definition-path")]
    [Arguments("artifact")]
    [Arguments("filename")]
    [Arguments("destination")]
    [Arguments("import-path")]
    [Arguments("bundle-selection")]
    [Arguments("cancel")]
    [Arguments("dispose")]
    public async Task LatePickerCannotReplaceAnyInvalidatedWorkspace(string change)
    {
        var selected = new TaskCompletionSource<Uri?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = CreateShell(new Dialogs((_, _) => selected.Task));
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        string destination = shell.Publisher.OutputDirectory;
        Task<bool> pending = shell.Publisher.SelectOutputDirectoryAsync();
        await ChangeAsync(shell, change).ConfigureAwait(continueOnCapturedContext: true);
        string currentDestination = shell.Publisher.OutputDirectory;
        string status = shell.Status;
        selected.SetResult(new Uri(Path.Combine(path1: Path.GetTempPath(), path2: "discarded")));
        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Publisher.OutputDirectory).IsEqualTo(currentDestination);
        await Assert.That(shell.Status).IsEqualTo(status);
        if (change != "destination") await Assert.That(currentDestination).IsEqualTo(destination);
    }

    [Test]
    public async Task ExperienceAndExpansionChangesPreservePinnedInputsAndPreparation()
    {
        JsonObject source = JsonNode.Parse(DesktopApplicationTests.Definition(2))!.AsObject();
        source["presentation"] = JsonNode.Parse("""
            {"defaultJourney":"deployment","navigation":"sections",
             "sections":[{"id":"service","title":"Service settings",
               "pointers":["/name","/mode","/enabled","/port","/ratio","/owner","/hosts","/note"]}],
             "journeys":[
               {"id":"deployment","title":"Prepare deployment","sections":["service"]},
               {"id":"inspection","title":"Inspect all settings","sections":["service"]}]}
            """);
        using var shell = CreateShell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes(source.ToJsonString())).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        var form = shell.Workspace.Form!;
        var preparation = shell.Publisher.Preparation;
        long revision = form.InputRevision;
        var editors = shell.Workspace.Fields;
        var owner = (ObjectFieldViewModel)editors.Single(item => item.Id == "owner");
        var child = owner.Children[0];
        string status = shell.Status;
        await Assert.That(shell.Workspace.Fields.Single(item => item.Id == "note").IsVisible).IsFalse();
        await Assert.That(shell.Workspace.Fields.Single(item => item.Id == "owner").IsVisible).IsTrue();
        shell.Workspace.SelectedExperience = shell.Workspace.Experiences.Single(item => item.Id == "inspection");
        // Journeys no longer declare disclosure; expansion is an explicit workspace action.
        shell.Workspace.OptionalEditorsExpanded = true;
        await Assert.That(shell.Workspace.Fields.Single(item => item.Id == "note").IsVisible).IsTrue();
        await Assert.That(form.SelectedExperienceId).IsEqualTo("inspection");
        form.SelectExperience("deployment");
        await Assert.That(shell.Workspace.SelectedExperience!.Id).IsEqualTo("deployment");
        await Assert.That(shell.Workspace.Fields.Single(item => item.Id == "note").IsVisible).IsFalse();
        shell.Workspace.OptionalEditorsExpanded = true;
        await Assert.That(shell.Workspace.Fields.Single(item => item.Id == "note").IsVisible).IsTrue();
        shell.Workspace.OptionalEditorsExpanded = false;
        await Assert.That(shell.Workspace.Fields.Single(item => item.Id == "note").IsVisible).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(ReferenceEquals(objA: preparation, objB: shell.Publisher.Preparation)).IsTrue();
        await Assert.That(ReferenceEquals(objA: editors, objB: shell.Workspace.Fields)).IsTrue();
        await Assert.That(ReferenceEquals(objA: child, objB: owner.Children[0])).IsTrue();
        await Assert.That(shell.Status).IsEqualTo(status);
    }

    private static async Task ChangeAsync(TestShell shell, string change)
    {
        switch (change)
        {
            case "edit": shell.Workspace.Form!.Fields[0].Text = "later-edit"; break;
            case "definition":
                await Assert.That(await shell.Loader.LoadDefinitionBytesAsync(DesktopApplicationTests.Definition(2)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
                break;
            case "definition-path": shell.Loader.DefinitionPath = "later.json"; break;
            case "artifact": shell.Publisher.SelectArtifact("yaml", selected: true); break;
            case "filename": shell.Publisher.FileName = "later.json"; break;
            case "destination": shell.Publisher.OutputDirectory = Path.Combine(path1: Path.GetTempPath(), path2: "later"); break;
            case "import-path": shell.ImportReview.ExistingFilePath = "later.json"; break;
            case "bundle-selection": shell.Publisher.SelectArtifact("environment", selected: true); break;
            case "cancel": shell.Cancel(); break;
            case "dispose": shell.Dispose(); break;
        }
    }

    private static TestShell CreateShell(IStorageDialogService? dialogs = null,
        Func<string, ReadOnlyMemory<byte>, CancellationToken, Task<ProtectedArtifactCommitResult>>? save = null,
        string? outputDirectory = null, bool protectedOutputAvailable = true,
        Func<IReadOnlyList<DefinitionArtifact>, string, Action<ProtectedArtifactBundleOutcome>, CancellationToken, Task<ProtectedArtifactBundleResult>>? publishBundle = null)
        => new(dialogs, save, outputDirectory, protectedOutputAvailable, publishBundle);

    private static TestShell CreateNativeShell(string directory, IProtectedArtifactWriter? writer = null) =>
        new(outputDirectory: directory, native: true, writer: writer);

    private sealed class PausingWriter(TaskCompletionSource started, TaskCompletionSource release)
        : IProtectedArtifactWriter
    {
        public bool IsAvailable => OperatingSystem.IsLinux();
        public ReadOnlyMemory<byte> Bytes { get; private set; }
        public async Task<ProtectedArtifactPreparation> PrepareAsync(ArtifactKind kind, string targetPath,
            ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default)
        {
            Bytes = bytes;
            ProtectedArtifactPreparation staged = await new ProtectedArtifactWriter()
                .PrepareAsync(kind, targetPath, bytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            try
            {
                started.SetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
                return staged;
            }
            catch
            {
                staged.Dispose();
                throw;
            }
        }
    }

    private sealed class TestShell : IDisposable
    {
        private readonly DefinitionLoaderViewModel _loader;
        private readonly FormWorkspaceViewModel _workspace;
        private readonly ArtifactPublisherViewModel _publisher;
        private readonly DesktopImportReviewViewModel _importReview;
        private readonly DesktopShellViewModel _root;

        public TestShell(IStorageDialogService? dialogs = null,
            Func<string, ReadOnlyMemory<byte>, CancellationToken, Task<ProtectedArtifactCommitResult>>? save = null,
            string? outputDirectory = null, bool protectedOutputAvailable = true,
            Func<IReadOnlyList<DefinitionArtifact>, string, Action<ProtectedArtifactBundleOutcome>, CancellationToken, Task<ProtectedArtifactBundleResult>>? publishBundle = null,
            bool native = false, IProtectedArtifactWriter? writer = null)
        {
            var messenger = new StrongReferenceMessenger();
            dialogs ??= new Dialogs((_, _) => Task.FromResult<Uri?>(null));
            _loader = DesktopTestContext.Loader(messenger, dialogs);
            _workspace = new FormWorkspaceViewModel(messenger);
            _publisher = native ? new ArtifactPublisherViewModel(messenger, dialogs, writer ?? new ProtectedArtifactWriter())
                : new ArtifactPublisherViewModel(messenger, dialogs,
                    save ?? ((_, _, _) => Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified())),
                    outputDirectory ?? Path.GetTempPath(), protectedOutputAvailable, publishBundle);
            _importReview = new DesktopImportReviewViewModel(messenger, dialogs, _publisher, DesktopLocalFiles.OpenRead,
                static _ => ValueTask.CompletedTask, DesktopDispatcher.Deliver);
            _root = new DesktopShellViewModel(messenger, _loader, _workspace, _publisher, _importReview);
            _root.ConfirmWorkspaceDiscard = _ => Task.FromResult(result: true);
            if (native) _publisher.OutputDirectory = outputDirectory!;
        }

        public DefinitionLoaderViewModel Loader => _loader;
        public FormWorkspaceViewModel Workspace => _workspace;
        public ArtifactPublisherViewModel Publisher => _publisher;
        public DesktopImportReviewViewModel ImportReview => _root.ImportReview;
        public string Status => _root.Status;
        public string? FocusTarget => _root.FocusTarget;
        public int FocusRequestGeneration => _root.FocusRequestGeneration;
        public bool IsBusy => _root.IsBusy;
        public bool IsSelecting => _root.IsSelecting;
        public IRelayCommand CancelCommand => _root.CancelCommand;
        public void Cancel() => _root.Cancel();
        public void Dispose()
        {
            _root.Dispose();
            _loader.Dispose();
            _workspace.Dispose();
            _importReview.Dispose();
            _publisher.Dispose();
        }
        public override string ToString() => _root.ToString();
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("configurator-focused-workflow-").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private sealed class Dialogs(Func<DesktopPathSelectionKind, CancellationToken, Task<Uri?>> select)
        : IStorageDialogService
    {
        public async Task<StorageSelection<Uri>> SelectAsync(DesktopPathSelectionKind kind, CancellationToken cancellationToken = default)
        {
            Uri? value = await select(kind, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            return new(value is null ? StorageSelectionStatus.Cancelled : StorageSelectionStatus.Selected, value);
        }

        public async Task<StorageSelection<BoundedFileInput>> ReadImportAsync(CancellationToken cancellationToken = default)
        {
            Uri? selected = await select(DesktopPathSelectionKind.Import, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            cancellationToken.ThrowIfCancellationRequested();
            if (selected is null) return new(StorageSelectionStatus.Cancelled);
            if (!DesktopLocalPath.TryGetLocalPath(selected, out string path))
                return new(StorageSelectionStatus.Nonlocal);
            return new(StorageSelectionStatus.Selected,
                await BoundedFileInput.ReadAsync(path, ProtectedArtifactWriter.MaximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: true));
        }
    }
}
