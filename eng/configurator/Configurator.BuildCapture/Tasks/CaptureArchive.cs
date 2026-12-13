using System.Text.Json;
using static Configurator.BuildCapture.CaptureSession;

namespace Configurator.BuildCapture;

/// <summary>Resolves recorded identities and reads receipts without starting a build or writing to the archive.</summary>
internal sealed class CaptureArchive(string root)
{
    internal string Root { get; } = Path.GetFullPath(root);
    internal string Work => Path.Combine(path1: Root, path2: "work/repo");
    internal string Frozen => Path.Combine(path1: Root, path2: "frozen");
    internal string Tool => Path.Combine(path1: Root, path2: "private/tool", path3: TaskFile);

    internal string Resolve(string logical)
    {
        Require(Relative(logical), "CAPTURE_ALIAS_INVALID");
        if (logical.StartsWith("generated/versions/", StringComparison.Ordinal))
            return Path.Combine(path1: Frozen, path2: logical);
        if (logical.StartsWith("generated/repo/", StringComparison.Ordinal))
            return Path.Combine(path1: Work, path2: logical["generated/repo/".Length..]);
        if (logical.StartsWith("generated/tmp/", StringComparison.Ordinal))
            return Path.Combine(path1: Root, path2: "private/tmp", path3: logical["generated/tmp/".Length..]);
        if (logical.StartsWith("generated/home/", StringComparison.Ordinal))
            return Path.Combine(path1: Root, path2: "private/home", path3: logical["generated/home/".Length..]);
        if (logical.StartsWith("generated/external-store/", StringComparison.Ordinal))
            return Path.Combine(path1: Root, path2: "work/external-store", path3: logical["generated/external-store/".Length..]);
        if (logical.StartsWith("capture-tool/", StringComparison.Ordinal))
            return Path.Combine(path1: Root, path2: "private/tool", path3: logical["capture-tool/".Length..]);
        Require(logical.StartsWith("repo/", StringComparison.Ordinal) || logical.StartsWith("sdk/", StringComparison.Ordinal)
            || logical.StartsWith("package/", StringComparison.Ordinal) || logical.StartsWith("external-store/", StringComparison.Ordinal),
            "CAPTURE_ALIAS_INVALID");
        return Path.Combine(path1: Frozen, path2: logical);
    }

    internal static void CheckFile(string path, FileIdentity identity)
    {
        Unlinked(path);
        if (!File.Exists(path) || new FileInfo(path).Length != identity.Length || FileHash(path) != identity.Sha256)
        {
            Console.Error.WriteLine("CAPTURE_BYTES_CHANGED " + identity.Path);
            throw new CaptureException("CAPTURE_BYTES_CHANGED");
        }
    }

    internal string LifecyclePath(string group, string id)
    {
        Require(Guid.TryParseExact(input: id, format: "N", out _), "CAPTURE_LIFECYCLE_ID_INVALID");
        return Path.Combine(path1: Root, path2: "private/lifecycles", path3: group, path4: id + ".json");
    }

    internal T ReadLifecycle<T>(string group, string id)
    {
        string path = LifecyclePath(@group: group, id: id);
        Unlinked(path);
        Require(new FileInfo(path).Length is > 0 and <= 1_048_576, "CAPTURE_LIFECYCLE_RECEIPT_INVALID");
        return JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), CaptureJson.Options)
            ?? throw new CaptureException("CAPTURE_LIFECYCLE_RECEIPT_INVALID");
    }

    internal FileIdentity OriginalRecipe(string relative)
    {
        string path = Path.Combine(path1: Frozen, path2: "repo", path3: relative);
        Unlinked(path);
        return new("repo/" + relative, new FileInfo(path).Length, Sha256: FileHash(path), Kind: "recipe");
    }
}
