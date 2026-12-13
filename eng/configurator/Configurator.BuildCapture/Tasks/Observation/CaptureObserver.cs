using System.Diagnostics;
using System.Text.Json;
using static Configurator.BuildCapture.CaptureArchive;
using static Configurator.BuildCapture.CaptureSession;

namespace Configurator.BuildCapture;

/// <summary>Records consumption and completion events. Admission and sealing belong to the session.</summary>
internal sealed class CaptureObserver(CaptureArchive archive)
{
    private readonly Dictionary<string, FileIdentity> _observed = new(StringComparer.Ordinal);
    private HashSet<string>? _boundaries;

    internal string Work => archive.Work;
    internal string Frozen => archive.Frozen;
    internal string Tool => archive.Tool;

    internal FileIdentity Observe(string path, string kind)
    {
        path = Path.GetFullPath(path);
        Unlinked(path);
        Require(File.Exists(path), "CAPTURE_INPUT_MISSING");
        string logical = Logical(path);
        long length = new FileInfo(path).Length;
        string hash = FileHash(path);
        if (logical.StartsWith("repo/", StringComparison.Ordinal) || logical.StartsWith("external-store/", StringComparison.Ordinal)
            || logical.StartsWith("package/", StringComparison.Ordinal))
        {
            string original = Path.Combine(path1: Frozen, path2: logical);
            if (File.Exists(original))
                Require(FileHash(original) == hash, "CAPTURE_ORIGINAL_MUTATED");
            else
            {
                Require(!logical.StartsWith("package/", StringComparison.Ordinal), "CAPTURE_PACKAGE_UNADMITTED");
                logical = "generated/" + logical;
                kind = "generated";
            }
        }
        if (logical.StartsWith("generated/", StringComparison.Ordinal))
        {
            kind = "generated";
            Append(new() { Operation = "generation", Path = logical, Kind = kind, Hash = hash, Length = length });
            logical = "generated/versions/" + hash + "/" + logical["generated/".Length..];
        }
        if (_observed.TryGetValue(logical, out var previous))
            Require(previous.Sha256 == hash, "CAPTURE_CONSUMED_INPUT_MUTATED");
        else
        {
            if (logical.StartsWith("generated/", StringComparison.Ordinal))
            {
                string preserved = Path.Combine(path1: Frozen, path2: logical);
                Directory.CreateDirectory(Path.GetDirectoryName(preserved)!);
                if (!File.Exists(preserved)) File.Copy(sourceFileName: path, destFileName: preserved);
                Require(FileHash(preserved) == hash, "CAPTURE_GENERATED_INPUT_MUTATED");
            }
            _observed.Add(logical, new(logical, length, Sha256: hash, Kind: kind));
            Append(new() { Operation = "input", Path = logical, Kind = kind, Hash = hash, Length = length });
        }
        return new(logical, length, Sha256: hash, Kind: kind);
    }

    internal void Setting(string project, string name, JsonElement value) =>
        Append(new() { Operation = "setting", Project = Logical(project), Name = name, Value = value });

    internal void RecordAssets(string project, string path)
    {
        string directory = Path.Combine(path1: archive.Root, path2: "private/assets");
        Directory.CreateDirectory(directory);
        File.WriteAllText(path: Path.Combine(path1: directory, path2: Hash(System.Text.Encoding.UTF8.GetBytes(Logical(project))) + ".txt"), contents: path);
    }

    internal string Assets(string project)
    {
        string path = Path.Combine(path1: archive.Root, path2: "private/assets", path3: Hash(System.Text.Encoding.UTF8.GetBytes(Logical(Path.GetFullPath(path: project, basePath: Work)))) + ".txt");
        Require(File.Exists(path), "CAPTURE_ASSETS_BINDING_MISSING");
        string assets = File.ReadAllText(path);
        Require(Inside(path: assets, root: Work) && File.Exists(assets), "CAPTURE_ASSETS_BINDING_INVALID");
        return assets;
    }

    internal string NormalizeSetting(string value)
    {
        foreach ((string path, string alias) in new[]
        {
            (Work, "repo"), (Path.Combine(path1: archive.Root, path2: "work/external-store"), "external-store"),
            (Path.Combine(path1: archive.Root, path2: "work/package"), "package"),
            (Path.Combine(path1: Frozen, path2: "repo"), "repo"), (Path.Combine(path1: Frozen, path2: "package"), "package"),
            (Path.Combine(path1: Frozen, path2: "sdk"), "sdk"), (Path.Combine(path1: archive.Root, path2: "private/tool"), "capture-tool"),
            (Path.Combine(path1: archive.Root, path2: "private/tmp"), "generated/tmp"), (Path.Combine(path1: archive.Root, path2: "private/home"), "generated/home")
        })
            value = value.Replace(oldValue: path, newValue: alias, StringComparison.Ordinal);
        return value;
    }

    internal void PackageMetadata(string assetsPath)
    {
        using var assets = JsonDocument.Parse(File.ReadAllBytes(assetsPath));
        string[] folders = assets.RootElement.GetProperty("packageFolders").EnumerateObject().Select(item => item.Name).ToArray();
        foreach (var library in assets.RootElement.GetProperty("libraries").EnumerateObject())
        {
            if (library.Value.GetProperty("type").GetString() != "package") continue;
            string relative = library.Value.GetProperty("path").GetString()!;
            Require(Relative(relative), "CAPTURE_PACKAGE_ALIAS_INVALID");
            string? directory = folders.Select(folder => Path.Combine(path1: folder, path2: relative)).FirstOrDefault(Directory.Exists);
            Require(directory is not null, "CAPTURE_PACKAGE_MISSING");
            foreach (string path in Directory.EnumerateFiles(directory!, "*", SearchOption.TopDirectoryOnly))
                if (Path.GetExtension(path) == ".nuspec" || path.EndsWith(".nupkg.sha512", StringComparison.Ordinal)
                    || Path.GetFileName(path) is ".nupkg.metadata" or "runtime.json")
                    Observe(path: path, kind: "dependency");
        }
    }

    internal void Finished(bool success) =>
        Append(new() { Operation = success ? "finished" : "failed", Path = CurrentGraph });

    internal void Started() => Append(new() { Operation = "started", Path = CurrentGraph });

    internal bool RequiresBoundary(string task) => (_boundaries ??= JsonSerializer.Deserialize<string[]>(
        File.ReadAllBytes(Path.Combine(path1: archive.Root, path2: "private/boundary-tasks.json")), CaptureJson.Options)!.ToHashSet(StringComparer.Ordinal)).Contains(task);

    internal void Consumer(string project, string task, bool expected) =>
        Append(new() { Operation = expected ? "task" : "consumer", Path = Logical(project), Kind = task });

    internal void InvocationEvent(string operation, string id, JsonElement value) =>
        Append(new() { Operation = operation, Path = id, Value = value });

    internal void ExpectGraph(ProcessStartInfo start)
    {
        string id = Guid.NewGuid().ToString("N");
        start.Environment["CONFIGURATOR_CAPTURE_GRAPH"] = id;
        string? parent = Environment.GetEnvironmentVariable("CONFIGURATOR_CAPTURE_PARENT_INVOCATION");
        string? graph = Environment.GetEnvironmentVariable("CONFIGURATOR_CAPTURE_GRAPH");
        Require(parent is null || graph is not null && parent.StartsWith(graph + "/", StringComparison.Ordinal),
            "CAPTURE_CHILD_HOST_UNBOUND");
        Append(new() { Operation = "expected", Path = id, Project = graph, Name = parent });
    }

    internal void Rejected(string code) => Append(new() { Operation = "refused", Kind = code });

    private void Append(Observation observation)
    {
        string directory = Path.Combine(path1: archive.Root, path2: "private/events");
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(path1: directory, path2: Guid.NewGuid().ToString("N") + ".json"), Canonical(observation));
    }

    internal string Logical(string path)
    {
        path = Path.GetFullPath(path);
        if (Inside(path: path, root: Work)) return "repo/" + Path.GetRelativePath(relativeTo: Work, path: path).Replace(oldChar: '\\', newChar: '/');
        if (Inside(path: path, root: Path.Combine(path1: archive.Root, path2: "work/package")))
            return "package/" + Path.GetRelativePath(relativeTo: Path.Combine(path1: archive.Root, path2: "work/package"), path: path).Replace(oldChar: '\\', newChar: '/');
        if (Inside(path: path, root: Path.Combine(path1: archive.Root, path2: "work/external-store")))
            return "external-store/" + Path.GetRelativePath(relativeTo: Path.Combine(path1: archive.Root, path2: "work/external-store"), path: path).Replace(oldChar: '\\', newChar: '/');
        foreach (string alias in new[] { "repo", "package", "sdk", "external-store" })
        {
            string root = Path.Combine(path1: Frozen, path2: alias);
            if (Inside(path: path, root: root)) return alias + "/" + Path.GetRelativePath(relativeTo: root, path: path).Replace(oldChar: '\\', newChar: '/');
        }
        if (Inside(path: path, root: Path.Combine(path1: archive.Root, path2: "private/tool")))
            return "capture-tool/" + Path.GetRelativePath(relativeTo: Path.Combine(path1: archive.Root, path2: "private/tool"), path: path).Replace(oldChar: '\\', newChar: '/');
        if (Inside(path: path, root: Path.Combine(path1: archive.Root, path2: "private/tmp")))
            return "generated/tmp/" + Path.GetRelativePath(relativeTo: Path.Combine(path1: archive.Root, path2: "private/tmp"), path: path).Replace(oldChar: '\\', newChar: '/');
        if (Inside(path: path, root: Path.Combine(path1: archive.Root, path2: "private/home")))
            return "generated/home/" + Path.GetRelativePath(relativeTo: Path.Combine(path1: archive.Root, path2: "private/home"), path: path).Replace(oldChar: '\\', newChar: '/');
        throw new CaptureException("CAPTURE_ROOT_UNADMITTED");
    }

    internal void RecordMove(CapturedInvocation invocation, IReadOnlyList<string> sources, IReadOnlyList<string> destinations)
    {
        Require(invocation.Succeeded && sources.Count == 1 && destinations.Count == 1, "CAPTURE_MOVE_INVALID");
        string sourcePath = "generated/" + Logical(sources[0]);
        string destinationPath = "generated/" + Logical(destinations[0]);
        var source = invocation.Parameters.Single(parameter => parameter.Name == "SourceFiles").Inputs.Single(
            identity => identity.Path.StartsWith("generated/versions/", StringComparison.Ordinal)
                && identity.Path.EndsWith("/" + sourcePath["generated/".Length..], StringComparison.Ordinal));
        CheckFile(Path.Combine(path1: Frozen, path2: source.Path), source);
        Require(LifecycleAbsent(sources[0]), "CAPTURE_MOVE_INVALID");
        var destination = Observe(path: destinations[0], kind: "generated");
        Require(destination.Path.StartsWith("generated/versions/", StringComparison.Ordinal)
            && destination.Sha256 == source.Sha256 && destination.Length == source.Length, "CAPTURE_MOVE_INVALID");
        var move = new CapturedMove
        {
            Invocation = invocation.Id,
            Recipe = archive.OriginalRecipe("eng/configurator/Configurator.Release.proj"),
            SourcePath = sourcePath,
            DestinationPath = destinationPath,
            Source = source,
            Destination = destination
        };
        InvocationEvent(operation: "moved", id: invocation.Id, JsonSerializer.SerializeToElement(move, CaptureJson.Options));
    }
}
