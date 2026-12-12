namespace Configurator.Desktop.Services;

using System.Runtime.ExceptionServices;
using Avalonia.Platform.Storage;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Desktop.Resources;
using Configurator.Desktop.ViewModels;

internal sealed class AvaloniaStorageDialogService(Func<IStorageProvider> provider, Func<string?>? locale = null) : IStorageDialogService
{
    private DesktopStrings Strings => new(locale?.Invoke());
    public async Task<StorageSelection<BoundedFileInput>> ReadImportAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IStorageProvider storageProvider = provider();
        if (!storageProvider.CanOpen) return new(StorageSelectionStatus.Unavailable);
        IReadOnlyList<IStorageFile> items = await storageProvider.OpenFilePickerAsync(FileOptionsFor(DesktopPathSelectionKind.Import))
            .ConfigureAwait(continueOnCapturedContext: true);
        BoundedFileInput? input = null;
        try
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (items.Count == 1)
                    // BoundedFileInput owns open/stat/read/disposal off the UI owner.
                    // Provider paths are never used as native filesystem authority.
                    input = await BoundedFileInput.ReadAsync(
                        () => new ValueTask<Stream>(items[0].OpenReadAsync()),
                        ProtectedArtifactWriter.MaximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            }
            finally
            {
                ExceptionDispatchInfo? failure = null;
                foreach (IStorageFile item in items)
                    try { item.Dispose(); }
                    catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
                    {
                        // Containment reason: Try to dispose every selected file, then propagate the first disposal failure with its stack intact.
                        failure ??= ExceptionDispatchInfo.Capture(exception);
                    }
                failure?.Throw();
            }
            cancellationToken.ThrowIfCancellationRequested();
            return input is null ? new(StorageSelectionStatus.Cancelled) : new(StorageSelectionStatus.Selected, input);
        }
        catch
        {
            // Containment reason: Dispose the captured input if selection fails before handing ownership to the caller.
            input?.Dispose();
            throw;
        }
    }

    public async Task<StorageSelection<Uri>> SelectAsync(DesktopPathSelectionKind kind, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IStorageProvider storageProvider = provider();
        IReadOnlyList<IStorageItem> items;
        switch (kind)
        {
            case DesktopPathSelectionKind.OutputDirectory:
            case DesktopPathSelectionKind.ProfileDirectory:
                if (!storageProvider.CanPickFolder) return new(StorageSelectionStatus.Unavailable);
                items = await storageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = Strings.Read("ChooseFolder"),
                    AllowMultiple = false
                }).ConfigureAwait(continueOnCapturedContext: true);
                break;
            case DesktopPathSelectionKind.Definition:
            case DesktopPathSelectionKind.EnvSchema:
            case DesktopPathSelectionKind.Import:
                if (!storageProvider.CanOpen) return new(StorageSelectionStatus.Unavailable);
                items = await storageProvider.OpenFilePickerAsync(FileOptionsFor(kind)).ConfigureAwait(continueOnCapturedContext: true);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
        return ConsumeSelection(items, cancellationToken);
    }

    private static StorageSelection<Uri> ConsumeSelection(IReadOnlyList<IStorageItem> items, CancellationToken cancellationToken)
    {
        try
        {
            // Avalonia pickers have no cancellation token. Never accept their late result.
            cancellationToken.ThrowIfCancellationRequested();
            if (items.Count != 1) return new(StorageSelectionStatus.Cancelled);
            Uri location = items[0].Path;
            bool local = TryGetLocalPath(location, out _);
            cancellationToken.ThrowIfCancellationRequested();
            return local ? new(StorageSelectionStatus.Selected, location) : new(StorageSelectionStatus.Nonlocal);
        }
        finally { foreach (IStorageItem item in items) item.Dispose(); }
    }

    private FilePickerOpenOptions FileOptionsFor(DesktopPathSelectionKind kind)
    {
        (string title, string filter, string[] patterns) = kind switch
        {
            DesktopPathSelectionKind.Definition => ("ChooseDefinition", "DefinitionFiles", new[] { "*.json", "*.yaml", "*.yml" }),
            DesktopPathSelectionKind.EnvSchema => ("ChooseEnvSchema", "EnvSchemaFiles", new[] { "*.env.schema" }),
            DesktopPathSelectionKind.Import => ("ChooseImport", "AllFiles", new[] { "*" }),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return new FilePickerOpenOptions
        {
            Title = Strings.Read(title),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Strings.Read(filter)) { Patterns = patterns }]
        };
    }

    private static bool IsLocalFile(Uri location) =>
        location.IsAbsoluteUri && location.IsFile && !location.IsUnc && location.Host.Length == 0 &&
        location.UserInfo.Length == 0 && location.Query.Length == 0 && location.Fragment.Length == 0;

    /// <summary>
    /// Converts only host-free, fully qualified local file locations. This lexical
    /// boundary does not establish filesystem access or protected-write capability.
    /// </summary>
    public static bool TryGetLocalPath(Uri location, out string path)
    {
        path = string.Empty;
        if (!IsLocalFile(location)) return false;
        string localPath = location.LocalPath;
        if (!Path.IsPathFullyQualified(localPath) ||
            localPath.StartsWith("//", StringComparison.Ordinal) ||
            localPath.StartsWith(@"\\", StringComparison.Ordinal) ||
            localPath.StartsWith(@"/\", StringComparison.Ordinal) ||
            localPath.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
        path = localPath;
        return true;
    }
}
