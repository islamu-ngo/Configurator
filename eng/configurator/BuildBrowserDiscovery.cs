#:property PublishAot=false
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

if (args is not [string root, string output])
    throw new ArgumentException("Expected repository root and discovery staging directory.");

const string discovery = ".well-known/agent-skills/";
const string schema = "https://schemas.agentskills.io/discovery/0.2.0/schema.json";
const int maxTextBytes = 64 * 1024;
using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "eng/configurator/browser-discovery.json")));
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
                using Stream stream = entry.Open();
                stream.Write(bytes);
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
        throw new InvalidDataException("Discovery outputs cannot be links.");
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
