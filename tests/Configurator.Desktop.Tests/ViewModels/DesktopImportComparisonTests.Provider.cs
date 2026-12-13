namespace Configurator.Desktop.Tests.ViewModels;

using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Desktop.Platform.Storage;
using Configurator.Desktop.Platform.Threading;
using Configurator.Desktop.Tests.Integration;
using Configurator.Desktop.ViewModels.Editors;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Desktop.ViewModels.Shell;

internal sealed partial class DesktopImportComparisonTests
{
    [Test]
    [Arguments("complete")]
    [Arguments("cancel")]
    [Arguments("purpose")]
    public async Task ProviderImportUsesItsStreamWithoutNativePathAndOwnsCleanupThroughCancellation(string retirement)
    {
        using var stream = new HeldReadStream();
        bool disposed = false;
        IStorageFile file = StorageDialogServiceTests.ReadableFile(stream, DisposeItem);
        IStorageProvider provider = StorageDialogServiceTests.FileProvider(file);
        var messenger = new WeakReferenceMessenger();
        var dialogs = new AvaloniaStorageDialogService(() => provider);
        using var loader = DesktopTestContext.Loader(messenger, dialogs);
        using var workspace = new FormWorkspaceViewModel(messenger);
        using var publisher = new ArtifactPublisherViewModel(messenger, dialogs, new ProtectedArtifactWriter());
        using var importReview = new DesktopImportReviewViewModel(messenger, dialogs, publisher, DesktopLocalFiles.OpenRead, _ => ValueTask.CompletedTask, DesktopDispatcher.Deliver);
        using var shell = new DesktopShellViewModel(messenger, loader, workspace, publisher, importReview);
        await loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        long revision = workspace.Form!.InputRevision;
        Task<bool> pending = importReview.SelectImportAsync();
        try
        {
            await Task.WhenAny(task1: stream.Entered.Task, task2: pending).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(stream.Entered.Task.IsCompletedSuccessfully).IsTrue();
            await Assert.That(disposed).IsFalse();
            await Assert.That(shell.IsBusy).IsTrue();
            if (retirement == "cancel") shell.Cancel();
            else if (retirement == "purpose") importReview.ImportPurposeIndex = 1;
            await Assert.That(shell.ActiveCompletion.IsCompleted).IsFalse();
        }
        finally { stream.Release.TrySetResult(); }
        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(retirement == "complete");
        await Assert.That(disposed).IsTrue();
        await Assert.That(stream.CloseCount).IsEqualTo(1);
        await Assert.That(stream.Borrowed.ToArray().All(value => value == 0)).IsTrue();
        await Assert.That(workspace.Form.InputRevision).IsEqualTo(revision);
        await Assert.That(workspace.Form.ImportComparison is not null).IsEqualTo(retirement == "complete");
        await Assert.That(shell.IsBusy).IsFalse();

        object? DisposeItem() { disposed = true; return null; }
    }
}
