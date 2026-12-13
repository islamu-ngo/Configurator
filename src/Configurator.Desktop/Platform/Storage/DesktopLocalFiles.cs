namespace Configurator.Desktop.Platform.Storage;

/// <summary>Local definition and import streams transfer to the bounded reader at the point of selection.</summary>
internal static class DesktopLocalFiles
{
    internal static Stream OpenRead(string path) =>
        new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
}
