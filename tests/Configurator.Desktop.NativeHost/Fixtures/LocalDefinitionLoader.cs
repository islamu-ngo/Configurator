namespace Configurator.Desktop.NativeHost;

using CommunityToolkit.Mvvm.Messaging;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Platform.Storage;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Presentation.Store;

internal static partial class Program
{
    private static DefinitionLoaderViewModel LocalDefinitionLoader(IMessenger messenger, IStorageDialogService dialogs)
    {
        var offline = LocalSourcesOnly.Instance;
        return new DefinitionLoaderViewModel(messenger, dialogs, DesktopLocalFiles.OpenRead, offline, offline);
    }

    // These standalone scenarios exercise only local admission. A new source would invalidate their scope.
    private sealed class LocalSourcesOnly : IDefinitionRemoteFetcher, IDefinitionStoreProvider
    {
        internal static LocalSourcesOnly Instance { get; } = new();

        public Task<DefinitionRemoteResult> FetchAsync(string address, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Unexpected remote admission.");

        public Task<IReadOnlyList<DefinitionStoreProject>> LoadAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Unexpected catalogue load.");

        public Task<DefinitionStoreResult> OpenAsync(string projectId, long revision, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Unexpected catalogue admission.");

        public void Dispose() { }
    }
}
