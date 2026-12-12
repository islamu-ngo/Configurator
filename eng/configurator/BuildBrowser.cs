#:property PublishAot=false
#:property RestorePackagesWithLockFile=false
#:property NuGetLockFilePath=$(BaseIntermediateOutputPath)browser-builder.packages.lock.json
#:property JsonSerializerIsReflectionEnabledByDefault=true
#:project Configurator.BuildCapture/Tasks/Configurator.BuildCapture.Tasks.csproj
#:include BrowserEditorAssets.cs
#:include BrowserProfileAssets.cs
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

if (args is ["editor", .. string[] editorArguments])
    return await BrowserEditorBuilder.RunAsync(editorArguments).ConfigureAwait(continueOnCapturedContext: false);
if (args is ["profile-worker", .. string[] profileArguments])
    return await ProfileWorkerBuilder.RunAsync(profileArguments).ConfigureAwait(continueOnCapturedContext: false);
if (args is ["publish-worker", string workerRoot, string configuration, string artifacts, string stage])
    return await PublishWorkerAsync(workerRoot, configuration, artifacts, stage).ConfigureAwait(continueOnCapturedContext: false);
if (args is not ["discovery", string root, string output])
    throw new ArgumentException("Expected editor, profile-worker, discovery, or publish-worker operation.");

const string discovery = ".well-known/agent-skills/";
const string schema = "https://schemas.agentskills.io/discovery/0.2.0/schema.json";
const int maxTextBytes = 64 * 1024;
string manifestPath = Path.Combine(root, "eng/configurator/browser-discovery.json");
using var manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(manifestPath).ConfigureAwait(continueOnCapturedContext: false));
var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
var links = new List<string>();
var skills = new List<object>();
foreach (JsonElement document in manifest.RootElement.GetProperty("documents").EnumerateArray())
{
    string path = document.GetProperty("path").GetString()!;
    if (!path.StartsWith("docs/public/", StringComparison.Ordinal))
        throw new InvalidDataException("Discovery document must be first-party public documentation.");
    files.Add(discovery + path, ReadMarkdown(path));
    links.Add($"- [{document.GetProperty("label").GetString()}]({discovery}{path})");
}

foreach (JsonElement skill in manifest.RootElement.GetProperty("skills").EnumerateArray())
{
    string name = skill.GetProperty("name").GetString()!;
    if (!Regex.IsMatch(name, @"\A[a-z0-9]+(?:-[a-z0-9]+)*\z"))
        throw new InvalidDataException("Invalid discovery skill name.");
    string directory = "skills/" + name + "/";
    var entries = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
    foreach (JsonElement file in skill.GetProperty("files").EnumerateArray())
    {
        string path = file.GetString()!;
        if (path != "SKILL.md" && !path.StartsWith("resources/", StringComparison.Ordinal))
            throw new InvalidDataException("Unexpected file in a public skill.");
        byte[] bytes = ReadMarkdown(directory + path);
        entries.Add(path, bytes);
        files.Add(discovery + directory + path, bytes);
    }
    byte[] body = entries["SKILL.md"];
    string metadata = Encoding.UTF8.GetString(body).ReplaceLineEndings("\n").Split("\n---\n", 2)[0];
    if (!metadata.StartsWith("---\n", StringComparison.Ordinal) || Field("name") != name)
        throw new InvalidDataException("Public skill must declare its manifest name.");
    string description = Field("description");
    string type = "skill-md";
    string url = directory + "SKILL.md";
    byte[] payload = body;
    if (entries.Count > 1)
    {
        type = "skill-zip";
        url = "skills/" + name + ".zip";
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string path, byte[] bytes) in entries)
            {
                ZipArchiveEntry entry = zip.CreateEntry(path, CompressionLevel.NoCompression);
                entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                entry.ExternalAttributes = 0;
                Stream stream = await entry.OpenAsync().ConfigureAwait(continueOnCapturedContext: false);
                await using var lifetime = stream.ConfigureAwait(continueOnCapturedContext: false);
                await stream.WriteAsync(bytes).ConfigureAwait(continueOnCapturedContext: false);
            }
        }
        payload = buffer.ToArray();
        files.Add(discovery + url, payload);
    }
    links.Add($"- [{name}]({discovery}{directory}SKILL.md): {description}");
    skills.Add(new { name, type, description, url, digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(payload)) });

    string Field(string key)
    {
        string prefix = key + ": ";
        string value = metadata.Split('\n').Single(line => line.StartsWith(prefix, StringComparison.Ordinal))[prefix.Length..];
        return !string.IsNullOrWhiteSpace(value) ? value : throw new InvalidDataException("Empty skill metadata.");
    }
}
if (skills.Count == 0 || links.Count == skills.Count)
    throw new InvalidDataException("Discovery must describe public skills and documentation.");

var index = new Dictionary<string, object> { ["$schema"] = schema, ["skills"] = skills };
files.Add(discovery + "index.json", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(index,
    new JsonSerializerOptions { WriteIndented = true }) + "\n"));
files.Add("llms.txt", Encoding.UTF8.GetBytes("# Configurator\n\n"
    + "> Configurator 0.0.1 prepares candidate configuration offline. The target application owns validation and apply.\n\n"
    + "## Public offline references\n\n" + string.Join('\n', links) + "\n\n"
    + $"## Skill discovery\n\n- [Agent Skills discovery index]({discovery}index.json)\n"));

foreach ((string relative, byte[] bytes) in files)
    WriteOutput(relative, bytes);
WriteOutput(".discovery-files", Encoding.UTF8.GetBytes(string.Join('\n', files.Keys.Order(StringComparer.Ordinal)) + "\n"));
return 0;

static async Task<int> PublishWorkerAsync(string root, string configuration, string artifacts, string stage)
{
    var publication = new DirectoryInfo(Path.GetFullPath(stage));
    RequireUnlinked(publication);
    DirectoryInfo parent = publication.Parent ?? throw new ArgumentException("Expected a worker staging directory.");
    RequireUnlinked(parent);
    parent.Create();
    DirectoryInfo scratch = parent.CreateSubdirectory($".worker-publish-{Guid.NewGuid():N}");
    try
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = Path.GetFullPath(root), UseShellExecute = false };
        foreach (string argument in new[]
        {
            "publish", "src/Configurator.Browser.Worker/Configurator.Browser.Worker.csproj",
            "--configuration", configuration, "--output", scratch.FullName, "--tl:off",
            "-p:UseArtifactsOutput=true", $"-p:ArtifactsPath={Path.GetFullPath(artifacts)}", "-p:RestoreLockedMode=true"
        })
            start.ArgumentList.Add(argument);
        using Process child = Process.Start(start) ?? throw new InvalidOperationException("Worker publication did not start.");
        await child.WaitForExitAsync().ConfigureAwait(false);
        if (child.ExitCode != 0) return child.ExitCode;

        var source = new DirectoryInfo(Path.Combine(scratch.FullName, "wwwroot"));
        if (!File.Exists(Path.Combine(source.FullName, "profile-worker.js")) ||
            !File.Exists(Path.Combine(source.FullName, "_framework", "dotnet.js")))
            throw new InvalidDataException("The independent profile worker publication is incomplete.");
        ReconcileWorkerDirectory(source, new DirectoryInfo(Path.Combine(publication.FullName, "wwwroot")), scratch);
        return 0;
    }
    finally
    {
        scratch.Delete(recursive: true);
    }
}

static void ReconcileWorkerDirectory(DirectoryInfo source, DirectoryInfo destination, DirectoryInfo scratch)
{
    RequireUnlinked(source);
    RequireUnlinked(destination);
    StringComparer names = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    var published = source.EnumerateFileSystemInfos().ToDictionary(entry => entry.Name, names);
    foreach (FileSystemInfo entry in published.Values)
        RequireUnlinked(entry);
    destination.Create();
    foreach (FileSystemInfo existing in destination.GetFileSystemInfos())
    {
        RequireUnlinked(existing);
        if (!published.TryGetValue(existing.Name, out FileSystemInfo? replacement) ||
            (existing is DirectoryInfo) != (replacement is DirectoryInfo))
        {
            if (existing is DirectoryInfo directory) directory.Delete(recursive: true);
            else existing.Delete();
        }
    }

    foreach (FileSystemInfo entry in published.Values)
    {
        string target = Path.Combine(destination.FullName, entry.Name);
        if (entry is DirectoryInfo directory)
        {
            ReconcileWorkerDirectory(directory, new DirectoryInfo(target), scratch);
            continue;
        }
        var file = (FileInfo)entry;
        var previous = new FileInfo(target);
        if (previous.Exists && previous.Length == file.Length && SameBytes(file, previous))
            continue;
        // Stage a replacement before moving it over the old entry, never writing through it.
        string pending = Path.Combine(scratch.FullName, ".replacement");
        using (FileStream input = file.OpenRead())
        using (FileStream output = File.Open(pending, FileMode.CreateNew, FileAccess.Write))
            input.CopyTo(output);
        File.Move(pending, target, overwrite: true);
    }
}

static bool SameBytes(FileInfo source, FileInfo destination)
{
    using FileStream first = source.OpenRead();
    using FileStream second = destination.OpenRead();
    return SHA256.HashData(first).AsSpan().SequenceEqual(SHA256.HashData(second));
}

void WriteOutput(string relative, byte[] bytes)
{
    string[] segments = relative.Split('/');
    var directory = new DirectoryInfo(output);
    RequireUnlinked(directory);
    foreach (string segment in segments.AsSpan(0, segments.Length - 1))
    {
        directory = new DirectoryInfo(Path.Combine(directory.FullName, segment));
        RequireUnlinked(directory);
    }

    var existing = new FileInfo(Path.Combine(directory.FullName, segments[^1]));
    RequireUnlinked(existing);
    string path = existing.FullName;
    if (existing.Exists && existing.Length == bytes.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
        return;
    directory.Create();
    // Replace the directory entry rather than writing through a retained hard link.
    File.Delete(path);
    using FileStream stream = File.Open(path, FileMode.CreateNew, FileAccess.Write);
    stream.Write(bytes);
}

static void RequireUnlinked(FileSystemInfo item)
{
    if (item.LinkTarget is not null || item.Exists && (item.Attributes & FileAttributes.ReparsePoint) != 0)
        throw new InvalidDataException("Browser staging entries cannot be links.");
}

byte[] ReadMarkdown(string path)
{
    if (!Regex.IsMatch(path, @"\A(?:[a-zA-Z0-9_-]+/)*[a-zA-Z0-9_-]+\.md\z"))
        throw new InvalidDataException("Invalid public discovery input path.");
    string physical = root;
    foreach (string segment in path.Split('/'))
    {
        physical = Path.Combine(physical, segment);
        if ((File.GetAttributes(physical) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Public discovery inputs cannot be links.");
    }
    if (new FileInfo(physical).Length is <= 0 or > maxTextBytes)
        throw new InvalidDataException("Public discovery input is empty or oversized.");
    return File.ReadAllBytes(physical);
}
