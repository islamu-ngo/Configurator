#:property RestorePackagesWithLockFile=false
#:property PublishAot=false
#:property AllowUnsafeBlocks=true
#:property NuGetLockFilePath=obj/Configurator.DefinitionStoreBuilder/packages.lock.json
#:property JsonSerializerIsReflectionEnabledByDefault=true
#:property AssemblyName=Configurator.DefinitionStoreBuilder
#:property RootNamespace=Configurator.Engineering
#:project ../../src/Configurator.Core/Configurator.Core.csproj
#:project ../../src/Configurator.Artifacts/Configurator.Artifacts.csproj
#:project Configurator.BuildCapture/Tasks/Configurator.BuildCapture.Tasks.csproj

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Globalization;
using System.Runtime.InteropServices;
using Configurator.Artifacts.Composition;
using Configurator.Core;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.BuildCapture;

return DefinitionStoreBuilder.Run(args);

internal static partial class DefinitionStoreBuilder
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private const int MaximumMetadataBytes = 16 * 1024;
    private const int MaximumDefinitionBytes = 4 * 1024 * 1024;
    private const int MaximumIndexBytes = 4 * 1024 * 1024;
    private const int MaximumProjects = 1024;
    private const int MaximumEntries = 4096;
    private const int MaximumProjectRevisions = 64;
    private const int MaximumProjectRootEntries = 64; // Bound the union of all distinct entry and include files per project.
    private static readonly IReadOnlySet<string> ReservedProjectNames =
        new HashSet<string>(["curation", "curation.json", "releases", "configurator.json", "configurator.yaml", "configurator.yml"], StringComparer.OrdinalIgnoreCase);
    private const int MaximumIconDecodedBytes = 12 * 1024;
    private const int MaximumIconDataUriLength = 22 + ((MaximumIconDecodedBytes + 2) / 3 * 4);
    private const string PngDataUriPrefix = "data:image/png;base64,";
    private static ReadOnlySpan<byte> PngSignature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly string[] CurationMembers = ["schemaVersion", "tags", "developmentVersion", "versionAliases", "iconDataUri", "iconLicense", "iconAttribution", "conformance"];
    private static readonly string[] ConformanceMembers = ["evidenceKind", "definitionDigest", "fixtureDigest", "engineVersion", "recordedAt", "claimBoundary"];
    private static readonly string[] ConformanceKinds = ["format-only", "fixture-verified", "target-runtime-verified"];
    private static readonly string[] ForgedAuthorityPhrases =
    [
        "cryptographically signed",
        "signed release",
        "grants apply",
        "grants target apply",
        "publisher authenticated",
        "authenticates the publisher"
    ];

    internal static int Run(string[] arguments)
    {
        try
        {
            if (arguments is ["--self-test"]) return SelfTest();
            if (arguments.Length >= 5 && arguments[0] == "--source" && arguments[2] == "--output"
                && arguments[^1] is "--write" or "--check")
            {
                string schema = "schemas/definition-store-curation.schema.json";
                string? baseline = null;
                bool required = false;
                var options = new HashSet<string>(StringComparer.Ordinal);
                for (int index = 4; index < arguments.Length - 1; index++)
                {
                    string option = arguments[index];
                    if (!options.Add(option)) throw new StoreException("store-arguments-invalid");
                    if (option == "--require-baseline") { required = true; continue; }
                    if (option is not ("--schema" or "--baseline") || ++index >= arguments.Length - 1)
                        throw new StoreException("store-arguments-invalid");
                    if (option == "--schema") schema = arguments[index];
                    else baseline = arguments[index];
                }
                if (required && baseline is null) throw new StoreException("store-baseline-required");
                return Generate(arguments[1], arguments[3], schema, arguments[^1] == "--check", baseline);
            }
            Console.Error.WriteLine("Usage: BuildDefinitionStore.cs (--self-test|--source root --output directory [--schema path] [--baseline inventory] [--require-baseline] (--write|--check))");
            return 64;
        }
        catch (StoreException exception) { Console.Error.WriteLine(exception.Code); return 1; }
        catch (DefinitionException exception) { Console.Error.WriteLine(exception.Code); return 1; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException
            or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            Console.Error.WriteLine("store-invalid");
            return 1;
        }
    }

    internal static SortedDictionary<string, byte[]> Build(string source, string? baseline = null)
    {
        source = Path.GetFullPath(source);
        RequireUnlinked(source);
        if (!Directory.Exists(source)) throw new StoreException("store-source-unavailable");
        string[] children = Directory.EnumerateFileSystemEntries(source).Take(MaximumProjects + 3).ToArray();
        if (children.Length > MaximumProjects + 2) throw new StoreException("store-project-limit");
        foreach (string child in children) RequireUnlinked(child);
        string curationRoot = Path.Combine(source, "curation");
        string[] directories = children.Where(path => path != curationRoot && Directory.Exists(path)).Order(StringComparer.Ordinal).ToArray();
        if (directories.Length > MaximumProjects) throw new StoreException("store-project-limit");
        if (children.Any(path => !Directory.Exists(path) && Path.GetFileName(path) != "README.md"))
            throw new StoreException("store-layout-invalid");
        if (children.Contains(Path.Combine(source, "README.md"), StringComparer.Ordinal)) RequireRegularFile(Path.Combine(source, "README.md"));
        var slugs = directories.Select(path => Path.GetFileName(path)).ToHashSet(StringComparer.Ordinal);
        foreach (string slug in slugs)
        {
            if (!IsProjectSlug(slug)) throw new StoreException("store-slug-invalid");
            for (int i = slug.IndexOf('-', StringComparison.Ordinal); i >= 0; i = slug.IndexOf('-', i + 1))
                if (slugs.Contains(slug[..i])) throw new StoreException("store-slug-invalid");
        }
        if (Directory.Exists(curationRoot))
            foreach (string path in Directory.EnumerateFileSystemEntries(curationRoot))
            {
                RequireUnlinked(path);
                if (!File.Exists(path) || Path.GetExtension(path) != ".json" || !slugs.Contains(Path.GetFileNameWithoutExtension(path)))
                    throw new StoreException("store-layout-invalid");
            }
        var admitted = new List<(JsonObject Metadata, Release[] Entries)>();
        var targets = new Dictionary<(string Application, string Version), string>();
        int entryCount = 0;
        foreach (string directory in directories)
        {
            string slug = Path.GetFileName(directory);
            string path = Path.Combine(curationRoot, slug + ".json");
            JsonObject curation = File.Exists(path) ? ReadCuration(path) : new();
            var project = ReadProject(directory, slug, curation, ref entryCount);
            foreach (Release entry in project.Entries)
                foreach (string version in entry.CompatibleVersions)
                    if (!targets.TryAdd((entry.Definition.ApplicationId, version), entry.Definition.Digest.Value)
                        && targets[(entry.Definition.ApplicationId, version)] != entry.Definition.Digest.Value)
                        throw new StoreException("store-version-conflict");
            admitted.Add(project);
        }
        _ = new DefinitionRegistry(admitted.SelectMany(project => project.Entries.Select(entry => entry.Definition)));
        if (admitted.Select(project => project.Entries[0].Definition.FamilyId).Distinct().Count() != admitted.Count)
            throw new StoreException("store-project-rebinding");

        var outputs = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var projects = new JsonArray();
        foreach ((JsonObject metadata, Release[] entries) in admitted)
        {
            var revisions = new JsonArray();
            foreach (Release entry in entries)
            {
                string path = SnapshotPath(metadata["projectId"]!.GetValue<string>(), entry.Version);
                outputs.Add(path, entry.Definition.CanonicalBytes.ToArray());
                revisions.Add((JsonNode)RevisionJson(entry, path));
            }
            var projectJson = new JsonObject
            {
                ["projectId"] = metadata["projectId"]!.DeepClone(), ["name"] = metadata["name"]!.DeepClone(),
                ["description"] = metadata["description"]!.DeepClone(), ["sourceRepository"] = metadata["sourceRepository"]!.DeepClone(),
                ["license"] = metadata["license"]!.DeepClone(), ["tags"] = metadata["tags"]!.DeepClone(),
                ["applicationId"] = entries[0].Definition.ApplicationId, ["familyId"] = entries[0].Definition.FamilyId.ToString("D"), ["revisions"] = revisions
            };
            if (metadata["iconDataUri"] is JsonNode iconUri
                && metadata["iconLicense"] is JsonNode iconLicense
                && metadata["iconAttribution"] is JsonNode iconAttribution)
            {
                projectJson["iconDataUri"] = iconUri.DeepClone();
                projectJson["iconLicense"] = iconLicense.DeepClone();
                projectJson["iconAttribution"] = iconAttribution.DeepClone();
            }
            if (metadata["conformance"] is JsonNode conformanceNode)
                projectJson["conformance"] = conformanceNode.DeepClone();
            projects.Add((JsonNode)projectJson);
        }
        byte[] index = Encoding.UTF8.GetBytes(new JsonObject { ["schemaVersion"] = ConfiguratorVersion.Current, ["projects"] = projects }.ToJsonString(JsonOptions) + "\n");
        if (index.Length > MaximumIndexBytes) throw new StoreException("store-index-limit");
        outputs.Add("index.json", index);
        if (baseline is not null) ValidateBaseline(source, Path.GetFullPath(baseline), outputs);
        return outputs;
    }

    private static JsonArray Strings(IEnumerable<string> values) => new(values.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());

    private sealed record Release(Definition Definition, bool Development, List<string> CompatibleVersions)
    {
        public string Version => Definition.ApplicationVersions[0];
    }

    private static string SnapshotPath(string slug, string version) => $"definitions/{slug}/{slug}-{version}.json";

    private static JsonObject RevisionJson(Release entry, string path)
    {
        Definition definition = entry.Definition;
        return new JsonObject
        {
            ["softwareVersion"] = entry.Version, ["development"] = entry.Development, ["compatibleVersions"] = Strings(entry.CompatibleVersions),
            ["revision"] = definition.Revision, ["digest"] = definition.Digest.Value,
            ["publisher"] = definition.Publisher, ["title"] = definition.Title, ["applicationVersions"] = Strings(definition.ApplicationVersions),
            ["entryPoints"] = Strings(definition.EntryPoints), ["locales"] = Strings(definition.Preparation.Locales),
            ["outputNames"] = Strings(definition.Preparation.Artifacts.Select(artifact => artifact.FileName)), ["snapshotPath"] = path
        };
    }

    private static (JsonObject Metadata, Release[] Entries) ReadProject(string directory, string slug, JsonObject curation, ref int entryCount)
    {
        string[] children = Directory.EnumerateFileSystemEntries(directory).Take(MaximumProjectRootEntries + 1).ToArray();
        foreach (string child in children) RequireUnlinked(child);
        string[] sources = children.Where(path => Path.GetFileName(path).StartsWith(slug + "-", StringComparison.Ordinal)
            && Path.GetExtension(path) is ".json" or ".yaml" or ".yml").Order(StringComparer.Ordinal).ToArray();
        if (sources.Length > MaximumProjectRevisions) throw new StoreException("store-revision-limit");
        if (sources.Length == 0 || children.Length > MaximumProjectRootEntries) throw new StoreException("store-layout-invalid");
        entryCount += sources.Length;
        if (entryCount > MaximumEntries) throw new StoreException("store-entry-limit");
        var reserved = new HashSet<string>(ReservedProjectNames, StringComparer.OrdinalIgnoreCase);
        foreach (string entry in sources) reserved.Add(Path.GetFileName(entry));
        var files = new HashSet<string>(StringComparer.Ordinal);
        var byVersion = new Dictionary<string, Release>(StringComparer.Ordinal);
        var schemas = new HashSet<ArtifactDigest>();
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var revisions = new HashSet<long>();
        string? development = curation["developmentVersion"]?.GetValue<string>();
        JsonObject? latest = null;
        long latestRevision = 0;
        foreach (string entry in sources)
        {
            string version = Path.GetFileNameWithoutExtension(entry)[(slug.Length + 1)..];
            if (!IsVersion(version)) throw new StoreException("store-version-invalid");
            if (targets.Contains(version)) throw new StoreException("store-version-conflict");
            (JsonObject metadata, Definition definition) = ReadEntry(entry, slug, curation, reserved, files);
            if (files.Count > MaximumProjectRootEntries) throw new StoreException("store-layout-invalid");
            if (version != definition.ApplicationVersions[0]) throw new StoreException("store-version-mismatch");
            if (byVersion.Count > 0 && (byVersion.Values.First().Definition.FamilyId != definition.FamilyId
                || byVersion.Values.First().Definition.ApplicationId != definition.ApplicationId)) throw new StoreException("store-identity-mismatch");
            var release = new Release(definition, version == development, [.. definition.ApplicationVersions]);
            foreach (string target in release.CompatibleVersions)
                if (!IsVersion(target) || !targets.Add(target)) throw new StoreException("store-version-conflict");
            if (!revisions.Add(definition.Revision)) throw new StoreException("revision-conflict");
            if (!schemas.Add(SchemaIdentity(definition))) throw new StoreException("store-schema-duplicate");
            byVersion.Add(version, release);
            if (definition.Revision > latestRevision) { latestRevision = definition.Revision; latest = metadata; }
        }
        if (development is not null && !byVersion.ContainsKey(development)) throw new StoreException("store-version-invalid");
        if (curation["versionAliases"] is JsonObject aliases)
            foreach ((string alias, JsonNode? origin) in aliases.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (!byVersion.TryGetValue(origin!.GetValue<string>(), out Release? release) || !targets.Add(alias))
                    throw new StoreException("store-version-conflict");
                release.CompatibleVersions.Add(alias);
            }
        if (byVersion.Values.Any(entry => entry.CompatibleVersions.Count > 128 || entry.Development && entry.CompatibleVersions.Count != 1))
            throw new StoreException("store-version-conflict");
        RequireDeclaredInventory(directory, files);
        Release[] ordered = byVersion.Values.OrderBy(entry => entry.Definition.Revision).ToArray();
        if (curation["conformance"] is JsonObject conformance)
        {
            if (conformance["definitionDigest"]!.GetValue<string>() != ordered[^1].Definition.Digest.Value)
                throw new StoreException("store-conformance-digest-mismatch");
            latest!["conformance"] = conformance.DeepClone();
        }
        return (latest!, ordered);
    }

    private static ArtifactDigest SchemaIdentity(Definition definition)
    {
        JsonObject payload = JsonNode.Parse(definition.CanonicalBytes.Span)!.AsObject();
        payload.Remove("revision");
        payload.Remove("applicationVersions");
        return ArtifactDigest.Compute(JsonSerializer.SerializeToUtf8Bytes(payload));
    }

    private static (JsonObject Metadata, Definition Definition) ReadEntry(string entry, string slug, JsonObject curation,
        HashSet<string> reserved, HashSet<string> files)
    {
        files.Add(Path.GetFileName(entry));
        byte[] bytes = ReadBounded(entry, MaximumDefinitionBytes, "document-limit");
        DefinitionAuthoringDocument root = Path.GetExtension(entry) == ".json"
            ? DefinitionAuthoringCodec.ParseJson(bytes) : DefinitionAuthoringCodec.ParseYaml(bytes);

        Definition? definition = null;
        JsonElement projectRoot = root.Root;
        if (projectRoot.TryGetProperty("includes", out _))
        {
            if (!OperatingSystem.IsLinux()) throw new StoreException("store-project-unsupported");
            AuthoringProjectCapture captured;
            try
            {
                captured = AuthoringProjectCompiler.CaptureDeclaredAsync(entry, reserved, CancellationToken.None)
                    .AsTask().GetAwaiter().GetResult();
            }
            catch (AuthoringProjectException exception)
            {
                throw new StoreException(exception.Code switch
                {
                    CompositionFailureCode.UnsafePath or CompositionFailureCode.UnsafeEntry => "store-path-invalid",
                    CompositionFailureCode.UnsupportedFilesystem => "store-project-unsupported",
                    _ => "store-project-invalid"
                });
            }
            foreach (string relative in captured.DeclaredFiles)
            {
                files.Add(relative);
                CaptureSession.Consume(Path.Combine(Path.GetDirectoryName(entry)!, relative));
            }
            definition = captured.Definition;
            using JsonDocument canonical = JsonDocument.Parse(definition.CanonicalBytes);
            projectRoot = canonical.RootElement.Clone();
        }

        if (!projectRoot.TryGetProperty("project", out JsonElement project) || project.ValueKind != JsonValueKind.Object)
            throw new StoreException("store-metadata-invalid");
        string ProjectText(string member, int limit) => project.TryGetProperty(member, out JsonElement value)
            ? ReadText(value, limit) : throw new StoreException("store-metadata-invalid");
        _ = ProjectText("id", 128);
        string repository = ProjectText("repository", 2048);
        if (!Uri.TryCreate(repository, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps
            || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.Host.Length == 0
            || repository.Contains('\\', StringComparison.Ordinal) || repository.Contains('%', StringComparison.Ordinal)
            || uri.IsLoopback || uri.HostNameType != UriHostNameType.Dns)
            throw new StoreException("store-metadata-invalid");
        var metadata = new JsonObject
        {
            ["projectId"] = slug, ["name"] = ProjectText("name", 128),
            ["description"] = ProjectText("description", 2048),
            ["sourceRepository"] = repository,
            ["license"] = ProjectText("definitionLicense", 128),
            ["tags"] = curation["tags"]?.DeepClone() ?? new JsonArray()
        };
        if (curation["iconDataUri"] is JsonNode iconUri
            && curation["iconLicense"] is JsonNode iconLicense
            && curation["iconAttribution"] is JsonNode iconAttribution)
        {
            metadata["iconDataUri"] = iconUri.DeepClone();
            metadata["iconLicense"] = iconLicense.DeepClone();
            metadata["iconAttribution"] = iconAttribution.DeepClone();
        }
        definition ??= DefinitionAuthoringCompiler.Compile(root);
        CheckPublicNode(definition.Preparation.Configuration, FieldSensitivity.Public);
        return (metadata, definition);
    }

    private static void RequireDeclaredInventory(string project, HashSet<string> declaredFiles)
    {
        var files = new HashSet<string>(declaredFiles, StringComparer.Ordinal);
        var directories = new HashSet<string>(StringComparer.Ordinal);
        foreach (string path in declaredFiles)
            for (int separator = path.LastIndexOf('/'); separator >= 0; separator = path.LastIndexOf('/', separator - 1))
                directories.Add(path[..separator]);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (files.Concat(directories).Any(path => !names.Add(path.Normalize(NormalizationForm.FormC))))
            throw new StoreException("store-layout-invalid");
        var pending = new Stack<string>();
        pending.Push("");
        while (pending.TryPop(out string? parent))
        {
            foreach (string path in Directory.EnumerateFileSystemEntries(Path.Combine(project, parent)))
            {
                string name = Path.GetFileName(path);
                string relative = parent.Length == 0 ? name : parent + "/" + name;
                RequireUnlinked(path);
                if (directories.Remove(relative) && Directory.Exists(path)) pending.Push(relative);
                else if (!files.Remove(relative) || !File.Exists(path) || Directory.Exists(path))
                    throw new StoreException("store-layout-invalid");
            }
        }
        if (files.Count != 0 || directories.Count != 0) throw new StoreException("store-layout-invalid");
    }

    private static JsonObject ReadCuration(string path)
    {
        RequireUnlinked(path);
        byte[] bytes = ReadBounded(path, MaximumMetadataBytes, "store-metadata-limit");
        try
        {
            using JsonDocument document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new StoreException("store-metadata-invalid");
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty property in root.EnumerateObject())
                if (!names.Add(property.Name) || !CurationMembers.Contains(property.Name, StringComparer.Ordinal))
                    throw new StoreException("store-metadata-invalid");
            if (!names.Contains("schemaVersion") || root.GetProperty("schemaVersion").GetString() != ConfiguratorVersion.Current)
                throw new StoreException("store-metadata-invalid");
            if (root.TryGetProperty("developmentVersion", out JsonElement dev) && !IsVersion(ReadText(dev, 64)))
                throw new StoreException("store-metadata-invalid");
            if (root.TryGetProperty("versionAliases", out JsonElement aliases))
            {
                if (aliases.ValueKind != JsonValueKind.Object) throw new StoreException("store-metadata-invalid");
                var versions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (JsonProperty alias in aliases.EnumerateObject())
                    if (!IsVersion(alias.Name) || !IsVersion(ReadText(alias.Value, 64)) || !versions.Add(alias.Name) || versions.Count > 128)
                        throw new StoreException("store-metadata-invalid");
            }
            if (root.TryGetProperty("tags", out JsonElement tags))
            {
                if (tags.ValueKind != JsonValueKind.Array || tags.GetArrayLength() > 16) throw new StoreException("store-metadata-invalid");
                var uniqueTags = new HashSet<string>(StringComparer.Ordinal);
                foreach (JsonElement tag in tags.EnumerateArray())
                {
                    string value = ReadText(tag, 32);
                    if (!IsSlug(value, 32) || !uniqueTags.Add(value)) throw new StoreException("store-metadata-invalid");
                }
            }
            bool hasIconUri = names.Contains("iconDataUri");
            bool hasIconLicense = names.Contains("iconLicense");
            bool hasIconAttribution = names.Contains("iconAttribution");
            if (hasIconUri != hasIconLicense || hasIconLicense != hasIconAttribution) throw new StoreException("store-metadata-invalid");
            if (hasIconUri)
            {
                string iconDataUri = ReadText(root.GetProperty("iconDataUri"), MaximumIconDataUriLength);
                _ = ReadText(root.GetProperty("iconLicense"), 128);
                _ = ReadText(root.GetProperty("iconAttribution"), 512);
                if (!IsValidPngDataUri(iconDataUri)) throw new StoreException("store-metadata-invalid");
            }
            if (root.TryGetProperty("conformance", out JsonElement conformance))
                ValidateConformance(conformance);
            return JsonNode.Parse(bytes)!.AsObject();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        { throw new StoreException("store-metadata-invalid"); }
    }

    private static void ValidateConformance(JsonElement conformance)
    {
        if (conformance.ValueKind != JsonValueKind.Object)
            throw new StoreException("store-metadata-invalid");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonProperty property in conformance.EnumerateObject())
            if (!names.Add(property.Name) || !ConformanceMembers.Contains(property.Name, StringComparer.Ordinal))
                throw new StoreException("store-metadata-invalid");

        if (!names.Contains("evidenceKind") || !names.Contains("definitionDigest")
            || !names.Contains("engineVersion") || !names.Contains("recordedAt")
            || !names.Contains("claimBoundary"))
            throw new StoreException("store-metadata-invalid");

        string kind = ReadText(conformance.GetProperty("evidenceKind"), 32);
        if (!ConformanceKinds.Contains(kind, StringComparer.Ordinal))
            throw new StoreException("store-metadata-invalid");

        string defDigest = ReadText(conformance.GetProperty("definitionDigest"), 64);
        if (!IsLowerHexSha256(defDigest))
            throw new StoreException("store-metadata-invalid");

        if (conformance.TryGetProperty("fixtureDigest", out JsonElement fixtureElement))
        {
            string fixtureDigest = ReadText(fixtureElement, 64);
            if (!IsLowerHexSha256(fixtureDigest))
                throw new StoreException("store-metadata-invalid");
        }
        else if (kind == "fixture-verified")
        {
            throw new StoreException("store-metadata-invalid");
        }

        _ = ReadText(conformance.GetProperty("engineVersion"), 64);
        string recordedAt = ReadText(conformance.GetProperty("recordedAt"), 32);
        if (!IsValidRecordedAt(recordedAt))
            throw new StoreException("store-metadata-invalid");

        string claimBoundary = ReadText(conformance.GetProperty("claimBoundary"), 512);
        if (claimBoundary.Length < 16)
            throw new StoreException("store-metadata-invalid");
        foreach (string phrase in ForgedAuthorityPhrases)
            if (claimBoundary.Contains(phrase, StringComparison.OrdinalIgnoreCase))
                throw new StoreException("store-conformance-authority-forged");
    }

    private static bool IsLowerHexSha256(string value) =>
        value.Length == 64 && value.All(static c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    private static bool IsValidRecordedAt(string value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
        || DateTimeOffset.TryParseExact(value, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _);

    private static string ReadText(JsonElement value, int maximum)
    {
        if (value.ValueKind != JsonValueKind.String) throw new StoreException("store-metadata-invalid");
        string text = value.GetString()!;
        if (text.Length is < 1 || text.Length > maximum || text != text.Trim() || text.Any(char.IsControl))
            throw new StoreException("store-metadata-invalid");
        return text;
    }

    private static bool IsSlug(string value, int maximum) => value.Length is > 0 && value.Length <= maximum
        && value[0] != '-' && value[^1] != '-' && value.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    private static bool IsDeviceName(string value)
    {
        string stem = value.Split('.')[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 && stem[..3] is ("COM" or "LPT") && stem[3] is >= '1' and <= '9';
    }

    private static bool IsProjectSlug(string value) => IsSlug(value, 64) && value is not ("curation" or "releases") && !IsDeviceName(value);

    private static bool IsVersion(string value) => value.Length is >= 1 and <= 64 && char.IsAsciiLetterOrDigit(value[0])
        && char.IsAsciiLetterOrDigit(value[^1]) && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-')
        && !value.Contains("..", StringComparison.Ordinal) && !IsDeviceName(value);

    private static byte[] ReadBounded(string path, int maximum, string limitCode)
    {
        RequireRegularFile(path);
        CaptureSession.Consume(path);
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = new MemoryStream();
        byte[] buffer = new byte[8192];
        int read;
        while ((read = input.Read(buffer, 0, Math.Min(buffer.Length, maximum + 1 - (int)output.Length))) != 0)
        {
            output.Write(buffer, 0, read);
            if (output.Length > maximum) throw new StoreException(limitCode);
        }
        return output.ToArray();
    }

    // Do not open a FIFO/device to find out what it is. A single-document authoring root
    // uses the larger Store limit rather than the native include reader's per-file limit.
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct LinuxFileKind
    {
        [FieldOffset(0)] internal uint Mask;
        [FieldOffset(16)] internal uint Links;
        [FieldOffset(28)] internal ushort Mode;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport("libc", EntryPoint = "statx", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int StatFile(int dir, string path, int flags, uint mask, out LinuxFileKind result);

    private static void RequireRegularFile(string path)
    {
        if (OperatingSystem.IsLinux() && (StatFile(-100, path, 0x100, 7, out var file) != 0
            || (file.Mask & 7) != 7 || (file.Mode & 0xf000) != 0x8000 || file.Links != 1))
            throw new StoreException("store-path-invalid");
        if (!File.Exists(path) || (!OperatingSystem.IsLinux() && new FileInfo(path).Length == 0) || (File.GetAttributes(path) & (FileAttributes.Device | FileAttributes.ReparsePoint)) != 0)
            throw new StoreException("store-path-invalid");
    }

    private static void RequireUnlinked(string path)
    {
        for (string? current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
        {
            FileSystemInfo item = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (item.LinkTarget is not null || item.Exists && (item.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new StoreException("store-path-invalid");
        }
    }

    private static void ValidateBaseline(string source, string baseline, SortedDictionary<string, byte[]> outputs)
    {
        if (Overlaps(source, baseline)) throw new StoreException("store-baseline-invalid");
        RequireUnlinked(baseline);
        string indexPath = Path.Combine(baseline, "index.json");
        RequireUnlinked(indexPath);
        using JsonDocument inventory = JsonDocument.Parse(ReadBounded(indexPath, MaximumIndexBytes, "store-index-limit"));
        using JsonDocument current = JsonDocument.Parse(outputs["index.json"]);
        JsonElement root = inventory.RootElement;
        RequireMembers(root, ["schemaVersion", "projects"]);
        if (root.GetProperty("schemaVersion").GetString() != ConfiguratorVersion.Current) throw new StoreException("store-baseline-invalid");
        JsonElement projects = root.GetProperty("projects");
        if (projects.GetArrayLength() > MaximumProjects) throw new StoreException("store-project-limit");
        var identities = new HashSet<Guid>();
        var slugs = new HashSet<string>(StringComparer.Ordinal);
        var definitions = new List<Definition>();
        var expected = new HashSet<string>(StringComparer.Ordinal) { "index.json" };
        foreach (JsonElement project in projects.EnumerateArray())
        {
            RequireMembers(project, ["projectId", "name", "description", "sourceRepository", "license", "tags", "applicationId", "familyId", "revisions"],
                ["iconDataUri", "iconLicense", "iconAttribution", "conformance"]);
            string? conformanceDigest = null;
            if (project.TryGetProperty("conformance", out JsonElement conformance))
            {
                try { ValidateConformance(conformance); }
                catch (Exception exception) when (exception is StoreException or InvalidOperationException)
                { throw new StoreException("store-baseline-invalid"); }
                conformanceDigest = conformance.GetProperty("definitionDigest").GetString();
            }
            bool hasIconUri = project.TryGetProperty("iconDataUri", out JsonElement baselineIconUri);
            bool hasIconLicense = project.TryGetProperty("iconLicense", out JsonElement baselineIconLicense);
            bool hasIconAttribution = project.TryGetProperty("iconAttribution", out JsonElement baselineIconAttribution);
            if (hasIconUri != hasIconLicense || hasIconLicense != hasIconAttribution) throw new StoreException("store-baseline-invalid");
            if (hasIconUri)
            {
                if (baselineIconUri.ValueKind != JsonValueKind.String || baselineIconLicense.ValueKind != JsonValueKind.String
                    || baselineIconAttribution.ValueKind != JsonValueKind.String
                    || !IsValidPngDataUri(baselineIconUri.GetString()!))
                    throw new StoreException("store-baseline-invalid");
            }
            string slug = ReadText(project.GetProperty("projectId"), 64);
            if (!IsProjectSlug(slug) || !slugs.Add(slug)) throw new StoreException("store-baseline-invalid");
            Guid family = project.GetProperty("familyId").GetGuid();
            if (!identities.Add(family)) throw new StoreException("store-baseline-invalid");
            string application = ReadText(project.GetProperty("applicationId"), 128);
            JsonElement retained = current.RootElement.GetProperty("projects").EnumerateArray()
                .SingleOrDefault(item => item.GetProperty("projectId").GetString() == slug);
            if (retained.ValueKind == JsonValueKind.Undefined) throw new StoreException("store-history-missing");
            if (retained.GetProperty("familyId").GetGuid() != family
                || retained.GetProperty("applicationId").GetString() != application)
                throw new StoreException("store-project-rebinding");
            JsonElement revisions = project.GetProperty("revisions");
            if (revisions.GetArrayLength() is < 1 or > MaximumProjectRevisions) throw new StoreException("store-baseline-invalid");
            var numbers = new HashSet<long>();
            var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var schemas = new HashSet<ArtifactDigest>();
            bool seenDevelopment = false;
            string? latestDigest = null;
            long latestRevision = 0;
            foreach (JsonElement revision in revisions.EnumerateArray())
            {
                RequireMembers(revision, ["softwareVersion", "development", "compatibleVersions", "revision", "digest", "publisher", "title", "applicationVersions", "entryPoints", "locales", "outputNames", "snapshotPath"]);
                if (definitions.Count >= MaximumEntries) throw new StoreException("store-entry-limit");
                long number = revision.GetProperty("revision").GetInt64();
                string version = ReadText(revision.GetProperty("softwareVersion"), 64);
                bool dev = revision.GetProperty("development").GetBoolean();
                JsonElement compatible = revision.GetProperty("compatibleVersions");
                if (!IsVersion(version) || dev && seenDevelopment || compatible.GetArrayLength() is < 1 or > 128
                    || dev && compatible.GetArrayLength() != 1) throw new StoreException("store-baseline-invalid");
                seenDevelopment |= dev;
                string[] versions = compatible.EnumerateArray().Select(value => ReadText(value, 64)).ToArray();
                if (versions.Any(target => !IsVersion(target) || !targets.Add(target))) throw new StoreException("store-baseline-invalid");
                string relative = SnapshotPath(slug, version);
                if (number < 1 || !numbers.Add(number) || revision.GetProperty("snapshotPath").GetString() != relative)
                    throw new StoreException("store-baseline-invalid");
                string path = Path.Combine(baseline, relative);
                expected.Add(relative);
                RequireUnlinked(path);
                byte[] bytes = ReadBounded(path, MaximumDefinitionBytes, "document-limit");
                Definition definition = DefinitionCodec.ParseJson(bytes);
                CheckPublicNode(definition.Preparation.Configuration, FieldSensitivity.Public);
                if (definition.FamilyId != family || definition.ApplicationId != application || definition.Revision != number
                    || definition.Digest.Value != revision.GetProperty("digest").GetString()
                    || !bytes.AsSpan().SequenceEqual(definition.CanonicalBytes.Span))
                    throw new StoreException("store-baseline-invalid");
                if (version != definition.ApplicationVersions[0] || !schemas.Add(SchemaIdentity(definition))
                    || !versions.Take(definition.ApplicationVersions.Count).SequenceEqual(definition.ApplicationVersions, StringComparer.Ordinal)
                    || !JsonNode.DeepEquals(JsonNode.Parse(revision.GetRawText()), RevisionJson(new(definition, dev, [.. versions]), relative)))
                    throw new StoreException("store-baseline-invalid");
                if (number > latestRevision) { latestRevision = number; latestDigest = definition.Digest.Value; }
                definitions.Add(definition);
                if (!outputs.TryGetValue(relative, out byte[]? candidate)) throw new StoreException("store-history-missing");
                JsonElement next = retained.GetProperty("revisions").EnumerateArray().Single(item => item.GetProperty("softwareVersion").GetString() == version);
                if (!dev && (next.GetProperty("development").GetBoolean() || !candidate.AsSpan().SequenceEqual(bytes))
                    || versions.Except(next.GetProperty("compatibleVersions").EnumerateArray().Select(value => value.GetString()), StringComparer.Ordinal).Any())
                    throw new StoreException("store-history-rewritten");
            }
            if (conformanceDigest is not null && latestDigest != conformanceDigest) throw new StoreException("store-baseline-invalid");
        }
        ValidateInventory(baseline, expected, "store-baseline-invalid");
        _ = new DefinitionRegistry(definitions);
    }

    private static void RequireMembers(JsonElement value, string[] members, string[]? optional = null)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new StoreException("store-baseline-invalid");
        var names = new HashSet<string>(StringComparer.Ordinal);
        var optionalSet = optional is null ? [] : new HashSet<string>(optional, StringComparer.Ordinal);
        int requiredMatched = 0;
        foreach (JsonProperty property in value.EnumerateObject())
        {
            if (!names.Add(property.Name)) throw new StoreException("store-baseline-invalid");
            if (members.Contains(property.Name, StringComparer.Ordinal)) requiredMatched++;
            else if (!optionalSet.Contains(property.Name)) throw new StoreException("store-baseline-invalid");
        }
        if (requiredMatched != members.Length) throw new StoreException("store-baseline-invalid");
    }

    private static bool IsValidPngDataUri(string dataUri)
    {
        if (string.IsNullOrEmpty(dataUri) || dataUri.Length > MaximumIconDataUriLength
            || !dataUri.StartsWith(PngDataUriPrefix, StringComparison.Ordinal))
            return false;
        ReadOnlySpan<char> base64 = dataUri.AsSpan(PngDataUriPrefix.Length);
        if (base64.Length < 44 || base64.Length % 4 != 0) return false;
        int padding = 0;
        for (int index = 0; index < base64.Length; index++)
        {
            char c = base64[index];
            if (c == '=')
            {
                if (index < base64.Length - 2) return false;
                padding++;
                continue;
            }
            if (padding > 0 || !(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '+' or '/'))
                return false;
        }
        int maximumOutputLength = (base64.Length / 4) * 3;
        if (maximumOutputLength - padding > MaximumIconDecodedBytes) return false;
        byte[] buffer = new byte[maximumOutputLength];
        if (!Convert.TryFromBase64Chars(base64, buffer, out int bytesWritten) || bytesWritten != maximumOutputLength - padding)
            return false;
        ReadOnlySpan<byte> bytes = buffer.AsSpan(0, bytesWritten);
        if (bytes.Length < 33 || bytes.Length > MaximumIconDecodedBytes || !bytes[..8].SequenceEqual(PngSignature))
            return false;
        if (System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(8, 4)) != 13) return false;
        if (bytes[12] != (byte)'I' || bytes[13] != (byte)'H' || bytes[14] != (byte)'D' || bytes[15] != (byte)'R') return false;
        int width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.Slice(16, 4));
        int height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.Slice(20, 4));
        if (width is < 16 or > 256 || height != width) return false;
        return bytes[24] is 1 or 2 or 4 or 8 or 16 && bytes[25] is 0 or 2 or 3 or 4 or 6
            && bytes[26] == 0 && bytes[27] == 0 && bytes[28] is 0 or 1;
    }

    private static void ValidateInventory(string root, HashSet<string> expected, string code)
    {
        if (!Directory.Exists(root)) return;
        var pending = new Stack<string>();
        pending.Push(root);
        int fileCount = 0;
        int directoryCount = 0;
        while (pending.TryPop(out string? directory))
        {
            foreach (string path in Directory.EnumerateFileSystemEntries(directory))
            {
                RequireUnlinked(path);
                if (Directory.Exists(path))
                {
                    if (++directoryCount > MaximumProjects + 1) throw new StoreException(code);
                    pending.Push(path);
                }
                else if (++fileCount > MaximumEntries + 1 || !expected.Contains(Path.GetRelativePath(root, path).Replace('\\', '/')))
                    throw new StoreException(code);
            }
        }
    }

    private static void CheckPublicNode(DefinitionNode node, FieldSensitivity inherited)
    {
        var sensitivity = (FieldSensitivity)Math.Max((int)inherited, (int)FieldDefinition.SensitivityOf(node));
        if (sensitivity == FieldSensitivity.Secret && node.Keywords.TryGetProperty("enum", out _))
            throw new StoreException("store-public-data-invalid");
        foreach (DefinitionNode child in node.Properties.Values.Concat(node.Variants))
            CheckPublicNode(child, sensitivity);
        if (node.Items is { } items) CheckPublicNode(items, sensitivity);
        if (node.AdditionalProperties is { } additional) CheckPublicNode(additional, sensitivity);
    }

    private static int Generate(string source, string output, string schema, bool check, string? baseline = null)
    {
        source = Path.GetFullPath(source);
        output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(output));
        schema = Path.GetFullPath(schema);
        if (Overlaps(source, output) || Overlaps(source, schema) || Overlaps(output, schema))
            throw new StoreException("store-output-overlap");
        if (baseline is not null && (Overlaps(Path.GetFullPath(baseline), output) || Overlaps(Path.GetFullPath(baseline), schema)))
            throw new StoreException("store-baseline-invalid");
        SortedDictionary<string, byte[]> files = Build(source, baseline);
        RequireUnlinked(output);
        RequireUnlinked(schema);
        foreach (string relative in files.Keys) RequireUnlinked(Path.Combine(output, relative));
        ValidateInventory(output, files.Keys.ToHashSet(StringComparer.Ordinal), "store-output-stale");
        byte[] schemaBytes = Encoding.UTF8.GetBytes(GenerateSchema().ToJsonString(JsonOptions) + "\n");
        bool Matches(string path, byte[] expected) => File.Exists(path) && new FileInfo(path).Length == expected.Length
            && ReadBounded(path, expected.Length, "store-output-stale").AsSpan().SequenceEqual(expected);
        if (check)
        {
            if (!Matches(schema, schemaBytes) || files.Any(file => !Matches(Path.Combine(output, file.Key), file.Value)))
                throw new StoreException("store-output-stale");
        }
        else if (Directory.Exists(output))
        {
            if (!Matches(schema, schemaBytes)
                || files.Any(file => !Matches(Path.Combine(output, file.Key), file.Value)))
                throw new StoreException("store-output-requires-new-directory");
        }
        else
        {
            if (File.Exists(output)) throw new StoreException("store-output-requires-new-directory");
            string parent = Path.GetDirectoryName(output)!;
            Directory.CreateDirectory(parent);
            string stage = Path.Combine(parent, ".store-stage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                WriteInventory(stage, files);
                if (!Matches(schema, schemaBytes))
                    WriteStoreFile(schema, schemaBytes, overwrite: true);
                // Both paths share a parent. Never promote by copying files into a destination.
                // This parent is operator-owned unserved staging, not a deployment root.
                Directory.Move(stage, output);
            }
            finally
            {
                if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
            }
        }
        Console.WriteLine(check ? $"Definition store is current ({files.Count - 1} schemas)." : $"Definition store generated ({files.Count - 1} schemas).");
        return 0;
    }

    private static void WriteStoreFile(string path, byte[] bytes, bool overwrite)
    {
        string parent = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(parent);
        string temporary = Path.Combine(parent, ".store-file-" + Guid.NewGuid().ToString("N"));
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream) stream.Write(bytes);
            File.Move(temporary, path, overwrite);
        }
        finally { File.Delete(temporary); }
    }

    private static bool Overlaps(string first, string second) => first == second
        || first.StartsWith(second + Path.DirectorySeparatorChar, StringComparison.Ordinal)
        || second.StartsWith(first + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static JsonObject GenerateSchema()
    {
        JsonObject Text(int maximum) => new() { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = maximum, ["pattern"] = "^\\S(?:[^\\x00-\\x1f\\x7f]*\\S)?$" };
        JsonObject Slug(int maximum) => new() { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = maximum, ["pattern"] = "^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?$" };
        JsonObject Array(JsonObject items, int minimum, int maximum) => new()
        { ["type"] = "array", ["minItems"] = minimum, ["maxItems"] = maximum, ["uniqueItems"] = true, ["items"] = items };
        JsonObject Version() => new()
        {
            ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 64,
            ["pattern"] = "^(?!.*\\.\\.)(?!(?:[Cc][Oo][Nn]|[Pp][Rr][Nn]|[Aa][Uu][Xx]|[Nn][Uu][Ll]|[Cc][Oo][Mm][1-9]|[Ll][Pp][Tt][1-9])(?:\\.|$))[A-Za-z0-9](?:[A-Za-z0-9.-]*[A-Za-z0-9])?$"
        };
        JsonObject claimBoundary = Text(512);
        claimBoundary["minLength"] = 16;
        return new JsonObject
        {
            ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
            ["$id"] = "urn:islamu:configurator:store-curation:v" + ConfiguratorVersion.Current,
            ["title"] = "Definition store optional curation",
            ["type"] = "object", ["additionalProperties"] = false, ["required"] = Strings(["schemaVersion"]),
            ["dependentRequired"] = new JsonObject
            {
                ["iconDataUri"] = Strings(["iconLicense", "iconAttribution"]),
                ["iconLicense"] = Strings(["iconDataUri", "iconAttribution"]),
                ["iconAttribution"] = Strings(["iconDataUri", "iconLicense"])
            },
            ["properties"] = new JsonObject
            {
                ["schemaVersion"] = new JsonObject { ["type"] = "string", ["const"] = ConfiguratorVersion.Current },
                ["developmentVersion"] = Version(),
                ["versionAliases"] = new JsonObject { ["type"] = "object", ["maxProperties"] = 128,
                    ["propertyNames"] = Version(), ["additionalProperties"] = Version() },
                ["tags"] = Array(Slug(32), 0, 16),
                ["iconDataUri"] = new JsonObject
                {
                    ["type"] = "string",
                    ["minLength"] = 66,
                    ["maxLength"] = MaximumIconDataUriLength,
                    ["pattern"] = "^data:image/png;base64,[A-Za-z0-9+/]+={0,2}$"
                },
                ["iconLicense"] = Text(128),
                ["iconAttribution"] = Text(512),
                ["conformance"] = new JsonObject
                {
                    ["type"] = "object",
                    ["additionalProperties"] = false,
                    ["required"] = Strings(["evidenceKind", "definitionDigest", "engineVersion", "recordedAt", "claimBoundary"]),
                    ["properties"] = new JsonObject
                    {
                        ["evidenceKind"] = new JsonObject { ["type"] = "string", ["enum"] = Strings(ConformanceKinds) },
                        ["definitionDigest"] = new JsonObject { ["type"] = "string", ["minLength"] = 64, ["maxLength"] = 64, ["pattern"] = "^[0-9a-f]{64}$" },
                        ["fixtureDigest"] = new JsonObject { ["type"] = "string", ["minLength"] = 64, ["maxLength"] = 64, ["pattern"] = "^[0-9a-f]{64}$" },
                        ["engineVersion"] = Text(64),
                        ["recordedAt"] = new JsonObject { ["type"] = "string", ["minLength"] = 10, ["maxLength"] = 32, ["pattern"] = "^\\d{4}-\\d{2}-\\d{2}(?:T\\d{2}:\\d{2}:\\d{2}Z)?$" },
                        ["claimBoundary"] = claimBoundary
                    },
                    ["allOf"] = new JsonArray(new JsonObject
                    {
                        ["if"] = new JsonObject { ["properties"] = new JsonObject { ["evidenceKind"] = new JsonObject { ["const"] = "fixture-verified" } } },
                        ["then"] = new JsonObject { ["required"] = Strings(["fixtureDigest"]) }
                    })
                }
            }
        };
    }

    private static int SelfTest()
    {
        string temporary = Path.Combine(Path.GetTempPath(), "configurator-store-self-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        int passed = 0;
        int failed = 0;
        try
        {
            void Check(string name, Action<string> assertion)
            {
                string source = Path.Combine(temporary, name);
                try { Seed(source); assertion(source); passed++; Console.WriteLine("PASS " + name); }
                catch (Exception exception) when (exception is StoreException or DefinitionException or InvalidOperationException
                    or IOException or UnauthorizedAccessException or JsonException or ArgumentException)
                {
                    failed++;
                    Console.WriteLine("FAIL " + name + (exception is DefinitionException definition ? ":" + definition.Code
                        : exception is StoreException store ? ":" + store.Code : ""));
                }
            }
            void Reject(string name, string code, Action<string> mutate) => Check(name, source =>
            {
                mutate(source);
                try { _ = Build(source); }
                catch (StoreException exception) when (exception.Code == code) { return; }
                catch (DefinitionException exception) when (exception.Code == code) { return; }
                throw new InvalidOperationException("Expected rejection.");
            });
            Check("deterministic-canonical-output", source =>
            {
                SortedDictionary<string, byte[]> first = Build(source);
                SortedDictionary<string, byte[]> second = Build(source);
                if (first.Count != 2 || first.Keys.Except(second.Keys).Any()
                    || first.Any(pair => !pair.Value.AsSpan().SequenceEqual(second[pair.Key])))
                    throw new InvalidOperationException("Output differs.");
                Definition definition = DefinitionCodec.ParseJson(first["definitions/alpha/alpha-1.0.json"]);
                using JsonDocument index = JsonDocument.Parse(first["index.json"]);
                if (index.RootElement.GetProperty("schemaVersion").GetString() != "0.0.1"
                    || definition.Revision != 2 || definition.ApplicationVersions[0] != "1.0"
                    || index.RootElement.GetProperty("projects")[0].GetProperty("revisions")[0].GetProperty("digest").GetString() != definition.Digest.Value)
                    throw new InvalidOperationException("Identity differs.");
            });
            Reject("legacy-root-forbidden", "store-layout-invalid", source => File.WriteAllText(Path.Combine(source, "alpha/configurator.json"), "{}"));
            Reject("legacy-release-directory-forbidden", "store-layout-invalid", source => Directory.CreateDirectory(Path.Combine(source, "alpha/releases")));
            Reject("legacy-curation-forbidden", "store-layout-invalid", source => File.Copy(Path.Combine(source, "curation/alpha.json"), Path.Combine(source, "alpha/curation.json")));
            Reject("orphan-central-curation", "store-layout-invalid", source => File.Copy(Path.Combine(source, "curation/alpha.json"), Path.Combine(source, "curation/beta.json")));
            Reject("path-tag-mismatch", "store-version-mismatch", source => File.Move(Path.Combine(source, "alpha/alpha-1.0.json"), Path.Combine(source, "alpha/alpha-v1.0.json")));
            Reject("source-symlink", "store-path-invalid", source =>
            {
                string path = Path.Combine(source, "alpha/alpha-1.0.json");
                File.Move(path, source + "-outside.json");
                File.CreateSymbolicLink(path, source + "-outside.json");
            });
            Reject("central-curation-symlink", "store-path-invalid", source =>
            {
                string path = Path.Combine(source, "curation/alpha.json");
                File.Move(path, source + "-outside.json");
                File.CreateSymbolicLink(path, source + "-outside.json");
            });
            Reject("directory-symlink", "store-path-invalid", source =>
            {
                string path = Path.Combine(source, "alpha");
                Directory.Move(path, source + "-outside");
                Directory.CreateSymbolicLink(path, source + "-outside");
            });
            Reject("unknown-metadata", "store-metadata-invalid", source => Metadata(source, data => data["script"] = "ignored-hook"));
            Reject("contributor-cannot-select-baseline", "store-metadata-invalid", source => Metadata(source, data => data["baseline"] = "releases/2.json"));
            Reject("unsupported-curation-version", "store-metadata-invalid", source => Metadata(source, data => data["schemaVersion"] = "unsupported"));
            Reject("non-string-curation-version", "store-metadata-invalid", source => Metadata(source, data => data["schemaVersion"] = 1));
            Reject("duplicate-metadata-member", "store-metadata-invalid", source =>
            {
                string path = Path.Combine(source, "curation/alpha.json");
                File.WriteAllText(path, File.ReadAllText(path).Replace("\"schemaVersion\": \"0.0.1\",", "\"schemaVersion\": \"0.0.1\",\"schemaVersion\": \"0.0.1\",", StringComparison.Ordinal));
            });
            Reject("oversized-metadata", "store-metadata-limit", source => File.WriteAllText(Path.Combine(source, "curation/alpha.json"), new string(' ', 16 * 1024 + 1)));
            Reject("removed-slug-override", "store-metadata-invalid", source => Metadata(source, data => data["slug"] = "alpha"));
            Reject("unsafe-repository-url", "store-metadata-invalid", source => Source(source, data => data["project"]!["repository"] = "https://user:synthetic@example.invalid/repository"));
            Reject("missing-license", "store-metadata-invalid", source => Source(source, data => data["project"]!["definitionLicense"] = " "));
            Reject("omitted-license", "store-metadata-invalid", source => Source(source, data => data["project"]!.AsObject().Remove("definitionLicense")));
            Reject("source-expansion-limit", "document-limit", source => Source(source, data =>
            {
                var fields = new JsonObject();
                for (int field = 0; field < 1025; field++) fields.Add("field-" + field.ToString(CultureInfo.InvariantCulture),
                    new JsonObject { ["type"] = "string", ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" } });
                data["configuration"]!["properties"] = fields;
            }));
            Reject("conflicting-application-target", "store-version-conflict", source => SeedProject(source, "beta", "alpha"));
            Reject("family-mismatch", "store-identity-mismatch", source => AddDefinition(source, data => data["identity"]!["familyId"] = "ccdfc000-34f0-4d65-b07d-68d6b5f840ca"));
            Reject("application-mismatch", "store-identity-mismatch", source => AddDefinition(source, data => data["project"]!["id"] = "example.other"));
            Reject("conflicting-revision", "revision-conflict", source => AddDefinition(source, data => data["identity"]!["revision"] = 2));
            Reject("secret-default", "public-value-protected", source => Source(source, data =>
            {
                data["configuration"]!["properties"]!["mode"]!["x-configurator"]!["sensitivity"] = "secret";
                data["configuration"]!["properties"]!["mode"]!["default"] = "synthetic-public-canary";
            }));
            Reject("nested-secret-default", "public-value-protected", source => Source(source, data => data["configuration"]!["properties"] = JsonNode.Parse("""
                {"credentials":{"type":"object","additionalProperties":false,"title":"Credentials","x-configurator":{"sensitivity":"public","detail":"basic"},
                 "default":{"token":"synthetic-public-canary"},"properties":{"token":{"type":"string","title":"Token","x-configurator":{"sensitivity":"secret","detail":"basic"}}}}}
                """)));
            Reject("protected-choices", "store-public-data-invalid", source =>
            {
                Source(source, data => data["configuration"]!["properties"]!["mode"] = JsonNode.Parse("""
                    {"type":"string","title":"Mode","enum":["synthetic-public-canary"],"x-configurator":{"sensitivity":"secret","detail":"basic"}}
                    """));
            });
            Reject("protected-array-choices", "store-public-data-invalid", source =>
            {
                Source(source, data => data["configuration"]!["properties"]!["mode"] = JsonNode.Parse("""
                    {"type":"array","x-configurator":{"sensitivity":"public"},
                     "items":{"type":"string","enum":["synthetic-public-canary"],"x-configurator":{"sensitivity":"secret"}}}
                    """));
            });
            Reject("protected-map-choices", "store-public-data-invalid", source =>
            {
                Source(source, data => data["configuration"]!["properties"]!["mode"] = JsonNode.Parse("""
                    {"type":"object","x-configurator":{"sensitivity":"public"},
                     "additionalProperties":{"type":"string","enum":["synthetic-public-canary"],"x-configurator":{"sensitivity":"secret"}}}
                    """));
            });
            Reject("unlisted-answer-file", "store-layout-invalid", source => File.WriteAllText(Path.Combine(source, "alpha/answers.json"), "{}"));
            Reject("revision-count-limit", "store-revision-limit", source =>
            {
                for (int revision = 3; revision <= 67; revision++) File.WriteAllText(Path.Combine(source, "alpha/alpha-" + revision.ToString(CultureInfo.InvariantCulture) + ".json"), "{}");
            });
            Reject("project-count-limit", "store-project-limit", source =>
            {
                for (int number = 0; number < MaximumProjects; number++) Directory.CreateDirectory(Path.Combine(source, "project-" + number.ToString(CultureInfo.InvariantCulture)));
            });
            Reject("entry-count-limit", "store-entry-limit", source =>
            {
                for (int number = 0; number < 64; number++)
                {
                    string id = "project-" + number.ToString(CultureInfo.InvariantCulture);
                    SeedProject(source, id, id);
                    string first = Path.Combine(source, id, id + "-1.0.json");
                    for (int revision = 3; revision <= 65; revision++)
                    {
                        string path = Path.Combine(source, id, id + "-" + revision.ToString(CultureInfo.InvariantCulture) + ".json");
                        File.Copy(first, path);
                        Change(path, data =>
                        {
                            data["identity"]!["revision"] = revision;
                            data["applicationVersions"] = new JsonArray(revision.ToString(CultureInfo.InvariantCulture));
                            data["configuration"]!["properties"]!["mode"]!["title"] = "Schema " + revision.ToString(CultureInfo.InvariantCulture);
                        });
                    }
                }
            });
            Reject("source-size-limit", "document-limit", source => File.WriteAllText(Path.Combine(source, "alpha/alpha-1.0.json"), new string(' ', MaximumDefinitionBytes + 1)));
            Reject("index-size-limit", "store-index-limit", source =>
            {
                for (int number = 0; number < 350; number++)
                {
                    string id = "project-" + number.ToString(CultureInfo.InvariantCulture);
                    SeedProject(source, id, id);
                    Change(Path.Combine(source, id, id + "-1.0.json"), data => data["project"]!["description"] = new string('\u0627', 2048));
                }
            });
            Check("freshness-check-and-no-source-output", source =>
            {
                string output = source + "-output";
                string schema = source + "-schema.json";
                _ = Generate(source, output, schema, check: false);
                _ = Generate(source, output, schema, check: true);
                File.AppendAllText(Path.Combine(output, "index.json"), " ");
                try { _ = Generate(source, output, schema, check: true); }
                catch (StoreException exception) when (exception.Code == "store-output-stale")
                {
                    try { _ = Generate(source, source, schema, check: false); }
                    catch (StoreException overlap) when (overlap.Code == "store-output-overlap") { return; }
                }
                throw new InvalidOperationException("Output was not rejected.");
            });
            Check("output-symlink-no-write", source =>
            {
                string outside = source + "-outside";
                Directory.CreateDirectory(outside);
                string output = source + "-output";
                string schema = source + "-schema.json";
                Directory.CreateSymbolicLink(output, outside);
                try { _ = Generate(source, output, schema, check: false); }
                catch (StoreException exception) when (exception.Code == "store-path-invalid")
                {
                    if (!Directory.EnumerateFileSystemEntries(outside).Any() && !File.Exists(schema)) return;
                }
                throw new InvalidOperationException("Output was written.");
            });
            Check("unexpected-output-file", source =>
            {
                string output = source + "-output";
                string schema = source + "-schema.json";
                _ = Generate(source, output, schema, check: false);
                File.WriteAllText(Path.Combine(output, "unexpected.json"), "{}");
                try { _ = Generate(source, output, schema, check: true); }
                catch (StoreException exception) when (exception.Code == "store-output-stale") { return; }
                throw new InvalidOperationException("Unexpected output admitted.");
            });
            Check("empty-store", source =>
            {
                Directory.Delete(Path.Combine(source, "alpha"), recursive: true);
                File.Delete(Path.Combine(source, "curation/alpha.json"));
                using JsonDocument index = JsonDocument.Parse(Build(source)["index.json"]);
                if (index.RootElement.GetProperty("projects").GetArrayLength() != 0) throw new InvalidOperationException("Not empty.");
            });
            Check("pinned-history-cannot-be-removed", source =>
            {
                string baseline = source + "-baseline";
                foreach ((string relative, byte[] bytes) in Build(source))
                {
                    string path = Path.Combine(baseline, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllBytes(path, bytes);
                }
                Directory.Delete(Path.Combine(source, "alpha"), recursive: true);
                File.Delete(Path.Combine(source, "curation/alpha.json"));
                try { _ = Build(source, baseline); }
                catch (StoreException exception) when (exception.Code == "store-history-missing") { return; }
                throw new InvalidOperationException("Pinned history was removed.");
            });
            Check("same-source-and-store-canonical-bytes", source =>
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(source, "alpha/alpha-1.0.json"));
                Definition definition = DefinitionAuthoringCompiler.Compile(DefinitionAuthoringCodec.ParseJson(bytes));
                if (!Build(source)["definitions/alpha/alpha-1.0.json"].AsSpan().SequenceEqual(definition.CanonicalBytes.Span))
                    throw new InvalidOperationException("Compiler bytes differ.");
            });
            Check("invalid-write-keeps-prior-package", source =>
            {
                string output = source + "-output";
                string schema = source + "-schema.json";
                _ = Generate(source, output, schema, check: false);
                var previous = Build(source);
                Source(source, data => data["applicationVersions"] = new JsonArray("wrong"));
                if (Run(["--source", source, "--output", output, "--schema", schema, "--write"]) != 1)
                    throw new InvalidOperationException("Conflict admitted.");
                AssertInventory(output, previous);
                string rejected = source + "-rejected";
                if (Run(["--source", source, "--output", rejected, "--schema", schema, "--write"]) != 1
                    || Directory.Exists(rejected))
                    throw new InvalidOperationException("Rejected package appeared.");
            });
            Check("changed-package-needs-fresh-destination", source =>
            {
                string output = source + "-output";
                string schema = source + "-schema.json";
                _ = Generate(source, output, schema, check: false);
                var previous = Build(source);
                Source(source, data => data["identity"]!["revision"] = 3);
                try { _ = Generate(source, output, schema, check: false); }
                catch (StoreException exception) when (exception.Code == "store-output-requires-new-directory")
                {
                    AssertInventory(output, previous);
                    if (Directory.Exists(Path.Combine(source, "alpha/releases")))
                        throw new InvalidOperationException("Stale destination caused an auxiliary write.");
                    string blockedSchema = source + "-blocked-schema";
                    Directory.CreateDirectory(blockedSchema);
                    string candidate = source + "-candidate";
                    if (Run(["--source", source, "--output", candidate, "--schema", blockedSchema, "--write"]) != 1
                        || Directory.Exists(candidate))
                        throw new InvalidOperationException("Incomplete package appeared.");
                    AssertInventory(output, previous);
                    _ = Generate(source, candidate, schema, check: false);
                    _ = Generate(source, candidate, schema, check: true);
                    return;
                }
                throw new InvalidOperationException("Changed output was replaced.");
            });
            if (OperatingSystem.IsLinux())
            {
                Check("declared-project-canonical-parity", source =>
                {
                    var previous = Build(source);
                    _ = SplitSeed(source);
                    var candidate = Build(source);
                    if (!previous.Keys.SequenceEqual(candidate.Keys, StringComparer.Ordinal)
                        || previous.Any(pair => !pair.Value.AsSpan().SequenceEqual(candidate[pair.Key])))
                        throw new InvalidOperationException("Split source changed published bytes.");
                });
                Check("versioned-projects-can-share-declared-fragments", source =>
                {
                    _ = SplitSeed(source);
                    AddDefinition(source, data => data["outputs"]!["service.json"]!["id"] = "settings-new");
                    var built = Build(source);
                    if (built.Count != 3 || !built.ContainsKey("definitions/alpha/alpha-2.0.json"))
                        throw new InvalidOperationException("Shared include lost a release.");
                });
                Reject("undeclared-fragment-sibling", "store-layout-invalid", source =>
                {
                    string path = SplitSeed(source);
                    File.WriteAllText(Path.Combine(Path.GetDirectoryName(path)!, "extra.json"), "{}");
                });
                Reject("reserved-release-include", "store-path-invalid", source =>
                {
                    _ = SplitSeed(source);
                    Source(source, data => data["includes"]![0]!["path"] = "./releases/2.json");
                });
                Reject("reserved-curation-include", "store-path-invalid", source =>
                {
                    _ = SplitSeed(source);
                    Source(source, data => data["includes"]![0]!["path"] = "./Curation.json");
                });
                Reject("intervening-project-link", "store-path-invalid", source =>
                {
                    string directory = Path.GetDirectoryName(SplitSeed(source))!;
                    string outside = source + "-fragments";
                    Directory.Move(directory, outside);
                    Directory.CreateSymbolicLink(directory, outside);
                });
                Check("split-released-fragment-change-frozen", source =>
                {
                    string fragment = SplitSeed(source);
                    string baseline = source + "-baseline";
                    WriteInventory(baseline, Build(source));
                    Change(fragment, data => data["configuration"]!["properties"]!["mode"]!["title"] = "Changed mode");
                    ExpectHistoryRewritten(source, baseline);
                });
            }
            Reject("unchanged-release-must-be-alias", "store-schema-duplicate", source => AddDefinition(source, data =>
                data["applicationVersions"] = new JsonArray("2.0", "2.1")));
            Reject("development-slot-must-exist", "store-version-invalid", source => Metadata(source, data => data["developmentVersion"] = "v0.1"));
            Reject("alias-must-target-origin", "store-version-conflict", source => Metadata(source, data =>
                data["versionAliases"] = new JsonObject { ["1.1"] = "1.0", ["1.2"] = "1.1" }));
            Reject("alias-cannot-shadow-owner-declared-version", "store-version-conflict", source =>
            {
                Source(source, data => data["applicationVersions"] = new JsonArray("1.0", "v1.1"));
                Metadata(source, data => data["versionAliases"] = new JsonObject { ["V1.1"] = "1.0" });
            });
            Reject("mutable-development-cannot-promise-released-alias", "store-version-conflict", source => Metadata(source, data =>
            {
                data["developmentVersion"] = "1.0";
                data["versionAliases"] = new JsonObject { ["1.1"] = "1.0" };
            }));
            Reject("old-numeric-source-refused", "store-layout-invalid", source => File.Move(Path.Combine(source, "alpha/alpha-1.0.json"), Path.Combine(source, "alpha/2.json")));
            Reject("unsafe-version-token", "store-metadata-invalid", source => Metadata(source, data => data["versionAliases"] = new JsonObject { ["../1.0"] = "1.0" }));
            Reject("reserved-device-token", "store-metadata-invalid", source => Metadata(source, data => data["developmentVersion"] = "Nul.txt"));
            Reject("ambiguous-slug-prefix", "store-slug-invalid", source => SeedProject(source, "alpha-beta", "example.beta"));
            Reject("two-files-same-tag", "store-version-conflict", source =>
                File.Copy(Path.Combine(source, "alpha/alpha-1.0.json"), Path.Combine(source, "alpha/alpha-1.0.yaml")));
            Reject("mutable-development-cannot-promise-owner-compatibility", "store-version-conflict", source =>
            {
                Metadata(source, data => data["developmentVersion"] = "1.0");
                Source(source, data => data["applicationVersions"] = new JsonArray("1.0", "1.1"));
            });
            Check("development-can-change-then-freezes", source =>
            {
                Metadata(source, data => data["developmentVersion"] = "1.0");
                var dev = Build(source);
                string devBaseline = source + "-dev";
                WriteInventory(devBaseline, dev);
                Source(source, data => data["configuration"]!["properties"]!["mode"]!["title"] = "Improved mode");
                var updated = Build(source, devBaseline);
                string path = "definitions/alpha/alpha-1.0.json";
                if (updated[path].AsSpan().SequenceEqual(dev[path])) throw new InvalidOperationException("Development did not change.");
                Metadata(source, data => { data.Remove("developmentVersion"); data["versionAliases"] = new JsonObject { ["v1.1-rc1"] = "1.0" }; });
                var frozen = Build(source, devBaseline);
                if (frozen.Count != updated.Count || !updated[path].AsSpan().SequenceEqual(frozen[path]))
                    throw new InvalidOperationException("Freezing changed payload.");
                string releasedBaseline = source + "-frozen";
                WriteInventory(releasedBaseline, frozen);
                Source(source, data => data["configuration"]!["properties"]!["mode"]!["title"] = "Changed after freeze");
                ExpectHistoryRewritten(source, releasedBaseline);
            });
            Check("aliases-extend-index-only-and-cannot-be-rebound", source =>
            {
                Source(source, data => data["applicationVersions"] = new JsonArray("1.0", "1.0-hotfix"));
                var origin = Build(source);
                string baseline = source + "-origin";
                WriteInventory(baseline, origin);
                Metadata(source, data => data["versionAliases"] = new JsonObject { ["1.1"] = "1.0" });
                var aliases = Build(source, baseline);
                const string path = "definitions/alpha/alpha-1.0.json";
                using JsonDocument index = JsonDocument.Parse(aliases["index.json"]);
                JsonElement release = index.RootElement.GetProperty("projects")[0].GetProperty("revisions")[0];
                if (aliases.Count != origin.Count || !aliases[path].AsSpan().SequenceEqual(origin[path])
                    || !release.GetProperty("compatibleVersions").EnumerateArray().Select(v => v.GetString()).SequenceEqual(["1.0", "1.0-hotfix", "1.1"])
                    || release.GetProperty("development").GetBoolean() || release.GetProperty("softwareVersion").GetString() != "1.0"
                    || release.GetProperty("digest").GetString() != ArtifactDigest.Compute(origin[path]).Value)
                    throw new InvalidOperationException("Alias changed the schema or lost declared coverage.");
                string pinned = source + "-aliases";
                WriteInventory(pinned, aliases);
                AddDefinition(source, data => data["configuration"]!["properties"]!["mode"]!["title"] = "New schema");
                Metadata(source, data => data["versionAliases"]!["1.1"] = "2.0");
                ExpectHistoryRewritten(source, pinned);
            });
            Check("future-changed-release-preserves-origin", source =>
            {
                string baseline = source + "-baseline";
                var prior = Build(source);
                WriteInventory(baseline, prior);
                AddDefinition(source, data => data["configuration"]!["properties"]!["mode"]!["title"] = "Changed mode");
                var next = Build(source, baseline);
                if (next.Count != 3 || !next.ContainsKey("definitions/alpha/alpha-2.0.json")
                    || !next["definitions/alpha/alpha-1.0.json"].AsSpan().SequenceEqual(prior["definitions/alpha/alpha-1.0.json"]))
                    throw new InvalidOperationException("Frozen schema not retained.");
            });
            void HistoryReject(string name, string code, Action<string, string> mutate) => Check(name, source =>
            {
                string baseline = source + "-baseline";
                WriteInventory(baseline, Build(source));
                mutate(source, baseline);
                try { _ = Build(source, baseline); }
                catch (StoreException exception) when (exception.Code == code) { return; }
                catch (DefinitionException exception) when (exception.Code == code) { return; }
                throw new InvalidOperationException("Expected history rejection.");
            });
            HistoryReject("released-schema-rewrite", "store-history-rewritten", (source, _) =>
                Source(source, data => data["configuration"]!["properties"]!["mode"]!["title"] = "Changed history"));
            HistoryReject("released-cannot-become-development", "store-history-rewritten", (source, _) =>
                Metadata(source, data => data["developmentVersion"] = "1.0"));
            HistoryReject("history-release-removed", "store-history-missing", (source, _) =>
            {
                AddDefinition(source, data => data["configuration"]!["properties"]!["mode"]!["title"] = "Changed schema");
                File.Delete(Path.Combine(source, "alpha/alpha-1.0.json"));
            });
            HistoryReject("history-project-rebinding", "store-project-rebinding", (source, _) =>
                Source(source, data => data["identity"]!["familyId"] = Guid.NewGuid().ToString("D")));
            HistoryReject("legacy-numeric-index-rejected", "store-baseline-invalid", (_, baseline) =>
                Change(Path.Combine(baseline, "index.json"), data =>
                {
                    var old = data["projects"]![0]!["revisions"]![0]!.AsObject();
                    old.Remove("softwareVersion"); old.Remove("development"); old.Remove("compatibleVersions");
                    old["snapshotPath"] = "definitions/alpha/2.json";
                }));
            HistoryReject("baseline-path-escape", "store-baseline-invalid", (_, baseline) =>
                Change(Path.Combine(baseline, "index.json"), data => data["projects"]![0]!["revisions"]![0]!["snapshotPath"] = "../outside.json"));
            HistoryReject("baseline-digest-tamper", "store-baseline-invalid", (_, baseline) =>
                Change(Path.Combine(baseline, "index.json"), data => data["projects"]![0]!["revisions"]![0]!["digest"] = new string('0', 64)));
            HistoryReject("baseline-omitted-snapshot-inventory", "store-baseline-invalid", (_, baseline) =>
                Change(Path.Combine(baseline, "index.json"), data => data["projects"] = new JsonArray()));
            HistoryReject("baseline-symlink", "store-path-invalid", (_, baseline) =>
            {
                string path = Path.Combine(baseline, "definitions/alpha/alpha-1.0.json");
                string outside = baseline + "-outside.json";
                File.Move(path, outside);
                File.CreateSymbolicLink(path, outside);
            });
            Check("baseline-cannot-be-source", source =>
            {
                try { _ = Build(source, source); }
                catch (StoreException exception) when (exception.Code == "store-baseline-invalid") { return; }
                throw new InvalidOperationException("Contributor selected source baseline.");
            });
            Check("required-baseline-cannot-be-omitted", source =>
            {
                if (Run(["--source", source, "--output", source + "-output", "--require-baseline", "--write"]) != 1)
                    throw new InvalidOperationException("Required baseline omitted.");
            });
            Check("valid-curated-png-icon-emits-into-index-and-survives-baseline", source =>
            {
                string validUri = "data:image/png;base64," + Convert.ToBase64String(SyntheticPng(64, 64));
                Metadata(source, data =>
                {
                    data["iconDataUri"] = validUri;
                    data["iconLicense"] = "CC-BY-4.0";
                    data["iconAttribution"] = "Synthetic logo attribution.";
                });
                SortedDictionary<string, byte[]> built = Build(source);
                using JsonDocument index = JsonDocument.Parse(built["index.json"]);
                JsonElement project = index.RootElement.GetProperty("projects")[0];
                if (project.GetProperty("iconDataUri").GetString() != validUri
                    || project.GetProperty("iconLicense").GetString() != "CC-BY-4.0"
                    || project.GetProperty("iconAttribution").GetString() != "Synthetic logo attribution.")
                    throw new InvalidOperationException("Icon metadata missing from built index.");
                string baseline = source + "-baseline";
                WriteInventory(baseline, built);
                _ = Build(source, baseline);
            });
            Reject("icon-external-url", "store-metadata-invalid", source => Metadata(source, data =>
            {
                data["iconDataUri"] = "https://example.invalid/icon.png";
                data["iconLicense"] = "CC-BY-4.0";
                data["iconAttribution"] = "Attribution.";
            }));
            Reject("icon-svg-data-uri", "store-metadata-invalid", source => Metadata(source, data =>
            {
                data["iconDataUri"] = "data:image/svg+xml;base64," + Convert.ToBase64String("<svg/>"u8);
                data["iconLicense"] = "CC-BY-4.0";
                data["iconAttribution"] = "Attribution.";
            }));
            Reject("icon-oversized-png", "store-metadata-limit", source => Metadata(source, data =>
            {
                data["iconDataUri"] = "data:image/png;base64," + Convert.ToBase64String(new byte[12 * 1024 + 1]);
                data["iconLicense"] = "CC-BY-4.0";
                data["iconAttribution"] = "Attribution.";
            }));
            Reject("icon-whitespace-base64", "store-metadata-invalid", source => Metadata(source, data =>
            {
                data["iconDataUri"] = ("data:image/png;base64," + Convert.ToBase64String(SyntheticPng(32, 32))).Insert(26, " ");
                data["iconLicense"] = "CC-BY-4.0";
                data["iconAttribution"] = "Attribution.";
            }));
            Reject("icon-truncated-png", "store-metadata-invalid", source => Metadata(source, data =>
            {
                data["iconDataUri"] = "data:image/png;base64," + Convert.ToBase64String([0x89, (byte)'P', (byte)'N', (byte)'G']);
                data["iconLicense"] = "CC-BY-4.0";
                data["iconAttribution"] = "Attribution.";
            }));
            Reject("icon-non-png-magic", "store-metadata-invalid", source => Metadata(source, data =>
            {
                data["iconDataUri"] = "data:image/png;base64," + Convert.ToBase64String("GIF89a\x20\x00\x20\x00"u8);
                data["iconLicense"] = "CC-BY-4.0";
                data["iconAttribution"] = "Attribution.";
            }));
            Reject("icon-ihdr-exceeds-256", "store-metadata-invalid", source => Metadata(source, data =>
            {
                data["iconDataUri"] = "data:image/png;base64," + Convert.ToBase64String(SyntheticPng(257, 257));
                data["iconLicense"] = "CC-BY-4.0";
                data["iconAttribution"] = "Attribution.";
            }));
            Reject("icon-non-square-ihdr", "store-metadata-invalid", source => Metadata(source, data =>
            {
                data["iconDataUri"] = "data:image/png;base64," + Convert.ToBase64String(SyntheticPng(32, 64));
                data["iconLicense"] = "CC-BY-4.0";
                data["iconAttribution"] = "Attribution.";
            }));
            Reject("icon-missing-license-pair", "store-metadata-invalid", source => Metadata(source, data =>
            {
                data["iconDataUri"] = "data:image/png;base64," + Convert.ToBase64String(SyntheticPng(32, 32));
            }));
            Check("conformance-accepted", source =>
            {
                Definition current = DefinitionCodec.ParseJson(Build(source)["definitions/alpha/alpha-1.0.json"]);
                string fixtureDigest = new string('a', 64);
                Metadata(source, data => data["conformance"] = new JsonObject
                {
                    ["evidenceKind"] = "fixture-verified",
                    ["definitionDigest"] = current.Digest.Value,
                    ["fixtureDigest"] = fixtureDigest,
                    ["engineVersion"] = ConfiguratorVersion.Current,
                    ["recordedAt"] = "2026-11-24",
                    ["claimBoundary"] = "Exercises declared synthetic fixture cases offline only; grants no signature or target apply authority."
                });
                SortedDictionary<string, byte[]> outputs = Build(source);
                using JsonDocument index = JsonDocument.Parse(outputs["index.json"]);
                JsonElement conf = index.RootElement.GetProperty("projects")[0].GetProperty("conformance");
                if (conf.GetProperty("evidenceKind").GetString() != "fixture-verified"
                    || conf.GetProperty("definitionDigest").GetString() != current.Digest.Value
                    || conf.GetProperty("fixtureDigest").GetString() != fixtureDigest)
                    throw new InvalidOperationException("conformance-missing-from-index");
                string baseline = source + "-baseline";
                string output = source + "-output";
                string schema = source + "-schema.json";
                WriteInventory(baseline, outputs);
                string[] generate = ["--source", source, "--output", output, "--schema", schema,
                    "--baseline", baseline, "--require-baseline", "--write"];
                if (Run(generate) != 0) throw new InvalidOperationException("Emitted conformance was refused.");
                AssertInventory(output, outputs);
                string indexPath = Path.Combine(baseline, "index.json");
                foreach (Action<JsonObject> tamper in new Action<JsonObject>[]
                {
                    item => item["engineVersion"] = 1,
                    item => item["fixtureDigest"] = null,
                    item => item["unknown"] = "unexpected",
                    item => item["definitionDigest"] = new string('0', 64)
                })
                {
                    File.WriteAllBytes(indexPath, outputs["index.json"]);
                    Change(indexPath, data => tamper(data["projects"]![0]!["conformance"]!.AsObject()));
                    try { _ = Build(source, baseline); }
                    catch (StoreException exception) when (exception.Code == "store-baseline-invalid") { continue; }
                    throw new InvalidOperationException("Malformed baseline conformance was admitted.");
                }
                AssertInventory(output, outputs);
            });
            Reject("conformance-invalid-kind", "store-metadata-invalid", source =>
            {
                Definition current = DefinitionCodec.ParseJson(Build(source)["definitions/alpha/alpha-1.0.json"]);
                Metadata(source, data => data["conformance"] = new JsonObject
                {
                    ["evidenceKind"] = "signed-verified",
                    ["definitionDigest"] = current.Digest.Value,
                    ["engineVersion"] = ConfiguratorVersion.Current,
                    ["recordedAt"] = "2026-11-24",
                    ["claimBoundary"] = "Invalid evidence category."
                });
            });
            Reject("conformance-digest-mismatch", "store-conformance-digest-mismatch", source =>
            {
                Metadata(source, data => data["conformance"] = new JsonObject
                {
                    ["evidenceKind"] = "format-only",
                    ["definitionDigest"] = new string('0', 64),
                    ["engineVersion"] = ConfiguratorVersion.Current,
                    ["recordedAt"] = "2026-11-24",
                    ["claimBoundary"] = "Format admission only; grants no target runtime acceptance or apply permission."
                });
            });
            Reject("conformance-fixture-digest-invalid", "store-metadata-invalid", source =>
            {
                Definition current = DefinitionCodec.ParseJson(Build(source)["definitions/alpha/alpha-1.0.json"]);
                Metadata(source, data => data["conformance"] = new JsonObject
                {
                    ["evidenceKind"] = "fixture-verified",
                    ["definitionDigest"] = current.Digest.Value,
                    ["fixtureDigest"] = "NOT-HEX",
                    ["engineVersion"] = ConfiguratorVersion.Current,
                    ["recordedAt"] = "2026-11-24",
                    ["claimBoundary"] = "Fixture conformance only; grants no target apply authority."
                });
            });
            Reject("conformance-fixture-required", "store-metadata-invalid", source =>
            {
                Definition current = DefinitionCodec.ParseJson(Build(source)["definitions/alpha/alpha-1.0.json"]);
                Metadata(source, data => data["conformance"] = new JsonObject
                {
                    ["evidenceKind"] = "fixture-verified",
                    ["definitionDigest"] = current.Digest.Value,
                    ["engineVersion"] = ConfiguratorVersion.Current,
                    ["recordedAt"] = "2026-11-24",
                    ["claimBoundary"] = "Fixture conformance only; grants no target apply authority."
                });
            });
            Reject("conformance-forged-authority-member", "store-metadata-invalid", source =>
            {
                Definition current = DefinitionCodec.ParseJson(Build(source)["definitions/alpha/alpha-1.0.json"]);
                Metadata(source, data => data["conformance"] = new JsonObject
                {
                    ["evidenceKind"] = "format-only",
                    ["definitionDigest"] = current.Digest.Value,
                    ["engineVersion"] = ConfiguratorVersion.Current,
                    ["recordedAt"] = "2026-11-24",
                    ["claimBoundary"] = "Format admission only; grants no apply authority.",
                    ["signature"] = "forged"
                });
            });
            Reject("conformance-forged-authority-claim", "store-conformance-authority-forged", source =>
            {
                Definition current = DefinitionCodec.ParseJson(Build(source)["definitions/alpha/alpha-1.0.json"]);
                Metadata(source, data => data["conformance"] = new JsonObject
                {
                    ["evidenceKind"] = "format-only",
                    ["definitionDigest"] = current.Digest.Value,
                    ["engineVersion"] = ConfiguratorVersion.Current,
                    ["recordedAt"] = "2026-11-24",
                    ["claimBoundary"] = "This listing is cryptographically signed and grants apply permission."
                });
            });
            Console.WriteLine($"Definition store self-test: {passed} passed, {failed} failed.");
            return failed == 0 ? 0 : 1;
        }
        finally { Directory.Delete(temporary, recursive: true); }
    }

    private static void Seed(string source) => SeedProject(source, "alpha", "alpha");

    private static string SplitSeed(string source)
    {
        string fragments = Path.Combine(source, "alpha", "fragments");
        Directory.CreateDirectory(fragments);
        string fragment = Path.Combine(fragments, "configuration.json");
        Source(source, data =>
        {
            JsonObject configuration = data["configuration"]!.AsObject();
            var split = new JsonObject { ["configuration"] = new JsonObject { ["properties"] = configuration["properties"]!.DeepClone() } };
            configuration.Remove("properties");
            File.WriteAllText(fragment, split.ToJsonString(JsonOptions));
            data["includes"] = new JsonArray(new JsonObject { ["path"] = "./fragments/configuration.json" });
        });
        return fragment;
    }

    private static void AssertInventory(string path, SortedDictionary<string, byte[]> expected)
    {
        ValidateInventory(path, expected.Keys.ToHashSet(StringComparer.Ordinal), "store-output-stale");
        if (expected.Any(pair => !File.ReadAllBytes(Path.Combine(path, pair.Key)).AsSpan().SequenceEqual(pair.Value)))
            throw new InvalidOperationException("Published bytes changed.");
    }

    private static void SeedProject(string source, string folder, string projectId)
    {
        string directory = Path.Combine(source, folder);
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(Path.Combine(source, "curation"));
        File.WriteAllText(Path.Combine(source, "curation", folder + ".json"), new JsonObject
        {
            ["schemaVersion"] = ConfiguratorVersion.Current, ["tags"] = new JsonArray("example")
        }.ToJsonString(JsonOptions));
        var authoring = new JsonObject
        {
            ["$schema"] = DefinitionAuthoringCodec.SchemaId,
            ["identity"] = new JsonObject { ["familyId"] = Guid.NewGuid().ToString("D"), ["revision"] = 2 },
            ["project"] = new JsonObject { ["id"] = projectId, ["name"] = "Example service", ["publisher"] = "Example",
                ["description"] = "Synthetic public definition.", ["repository"] = "https://example.invalid/repository", ["definitionLicense"] = "MIT" },
            ["applicationVersions"] = new JsonArray("1.0"),
            ["configuration"] = new JsonObject
            {
                ["type"] = "object", ["additionalProperties"] = false,
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" },
                ["properties"] = new JsonObject
                {
                    ["mode"] = new JsonObject
                    {
                        ["type"] = "string", ["title"] = "Mode",
                        ["x-configurator"] = new JsonObject { ["sensitivity"] = "public", ["detail"] = "basic" }
                    }
                }
            },
            ["outputs"] = new JsonObject { ["service.json"] = new JsonObject { ["id"] = "settings", ["format"] = "json" } }
        };
        byte[] bytes = Encoding.UTF8.GetBytes(authoring.ToJsonString(JsonOptions));
        File.WriteAllBytes(Path.Combine(directory, folder + "-1.0.json"), bytes);
    }

    private static void Metadata(string source, Action<JsonObject> change) => Change(Path.Combine(source, "curation/alpha.json"), change);
    private static void Source(string source, Action<JsonObject> change) => Change(Path.Combine(source, "alpha/alpha-1.0.json"), change);
    private static void Change(string path, Action<JsonObject> change)
    {
        JsonObject value = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        change(value);
        File.WriteAllText(path, value.ToJsonString(JsonOptions));
    }

    private static void AddDefinition(string source, Action<JsonObject> change)
    {
        string first = Path.Combine(source, "alpha/alpha-1.0.json");
        string second = Path.Combine(source, "alpha/alpha-2.0.json");
        File.Copy(first, second);
        Change(second, data => { data["identity"]!["revision"] = 3; data["applicationVersions"] = new JsonArray("2.0"); change(data); });
    }

    private static void ExpectHistoryRewritten(string source, string baseline)
    {
        try { _ = Build(source, baseline); }
        catch (StoreException exception) when (exception.Code == "store-history-rewritten") { return; }
        throw new InvalidOperationException("Frozen history was rewritten.");
    }

    private static byte[] SyntheticPng(int width, int height)
    {
        byte[] png = new byte[8 + 4 + 4 + 13 + 4 + 12];
        byte[] signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];
        signature.CopyTo(png, 0);
        png[11] = 13;
        png[12] = (byte)'I';
        png[13] = (byte)'H';
        png[14] = (byte)'D';
        png[15] = (byte)'R';
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16, 4), width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20, 4), height);
        png[24] = 8;
        png[25] = 6;
        int iend = png.Length - 12;
        png[iend + 4] = (byte)'I';
        png[iend + 5] = (byte)'E';
        png[iend + 6] = (byte)'N';
        png[iend + 7] = (byte)'D';
        return png;
    }

    private static void WriteInventory(string directory, SortedDictionary<string, byte[]> files)
    {
        foreach ((string relative, byte[] bytes) in files)
        {
            string path = Path.Combine(directory, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
    }
}

internal sealed class StoreException : Exception
{
    public StoreException() : this("store-invalid") { }

    public StoreException(string code) : this(code, null) { }

    public StoreException(string code, Exception? innerException)
        : base("Definition store generation failed.", innerException) => Code = code;

    internal string Code { get; }
}
