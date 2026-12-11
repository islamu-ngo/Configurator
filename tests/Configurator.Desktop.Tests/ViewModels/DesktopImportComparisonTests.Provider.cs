namespace Configurator.Desktop.Tests.ViewModels;

using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Desktop.Services;
using Configurator.Desktop.Tests.Services;
using Configurator.Desktop.ViewModels;

public sealed partial class DesktopImportComparisonTests
{
    [Test]
    [Arguments("complete")]
    [Arguments("cancel")]
    [Arguments("purpose")]
    public async Task ProviderImportUsesItsStreamWithoutNativePathAndOwnsCleanupThroughCancellation(string retirement)
    {
        using var stream = new HeldReadStream();
        bool disposed = false;
        IStorageFile file = StorageDialogServiceTests.StorageProxy.Create<IStorageFile>((method, _) => method switch
        {
            "OpenReadAsync" => Task.FromResult<Stream>(stream),
            "Dispose" => DisposeItem(),
            // A provider need not expose a native path. Reading it is an observable contract failure.
            _ => throw new InvalidOperationException("native-path-assumed")
        });
        IStorageProvider provider = StorageDialogServiceTests.StorageProxy.Create<IStorageProvider>((method, _) => method switch
        {
            "get_CanOpen" => true,
            "OpenFilePickerAsync" => Task.FromResult<IReadOnlyList<IStorageFile>>([file]),
            _ => throw new NotSupportedException()
        });
        var messenger = new WeakReferenceMessenger();
        var dialogs = new AvaloniaStorageDialogService(() => provider);
        using var loader = new DefinitionLoaderViewModel(messenger, dialogs);
        using var workspace = new FormWorkspaceViewModel(messenger);
        using var publisher = new ArtifactPublisherViewModel(messenger, dialogs, new ProtectedArtifactWriter());
        using var importReview = new DesktopImportReviewViewModel(messenger, dialogs, publisher, _ => ValueTask.CompletedTask);
        using var shell = new DesktopShellViewModel(messenger, loader, workspace, publisher, importReview);
        await loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition());
        long revision = workspace.Form!.InputRevision;
        Task<bool> pending = importReview.SelectImportAsync();
        try
        {
            await Task.WhenAny(stream.Entered.Task, pending).WaitAsync(TimeSpan.FromSeconds(10));
            await Assert.That(stream.Entered.Task.IsCompletedSuccessfully).IsTrue();
            await Assert.That(disposed).IsFalse();
            await Assert.That(shell.IsBusy).IsTrue();
            if (retirement == "cancel") shell.Cancel();
            else if (retirement == "purpose") importReview.ImportPurposeIndex = 1;
            await Assert.That(shell.ActiveCompletion.IsCompleted).IsFalse();
        }
        finally { stream.Release.TrySetResult(); }
        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(10))).IsEqualTo(retirement == "complete");
        await Assert.That(disposed).IsTrue();
        await Assert.That(stream.CloseCount).IsEqualTo(1);
        await Assert.That(stream.Borrowed.ToArray().All(value => value == 0)).IsTrue();
        await Assert.That(workspace.Form.InputRevision).IsEqualTo(revision);
        await Assert.That(workspace.Form.ImportComparison is not null).IsEqualTo(retirement == "complete");
        await Assert.That(shell.IsBusy).IsFalse();

        object? DisposeItem() { disposed = true; return null; }
    }
}
