namespace Configurator.Desktop.Contracts;

/// <summary>Validates local file selections before handing paths to native operations.</summary>
internal static class DesktopLocalPath
{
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
