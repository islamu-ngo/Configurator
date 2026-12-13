using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Presentation.Store;

namespace Configurator.Architecture.Tests;

[Category("Packaging")]
internal sealed class BrowserStorePackageTests
{
    // The generator and the adapter's file-based build tool share SDK inputs.
    private const string StoreBuild = "definition-store-build";

    [Test]
    public async Task PublishedBrowserCachesTheCatalogAssemblyWithoutLooseSnapshots()
    {
        string directory = Path.Combine(path1: ReleaseTestPaths.PackageRoot, path2: "browser/wwwroot");
        await Assert.That(Directory.Exists(Path.Combine(path1: directory, path2: "definition-store"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(path1: directory, path2: "js/browser-store.js"))).IsFalse();

        string workerAssets = await File.ReadAllTextAsync(Path.Combine(path1: directory, path2: "service-worker-assets.js")).ConfigureAwait(continueOnCapturedContext: true);
        using JsonDocument assets = JsonDocument.Parse(workerAssets[workerAssets.IndexOf('{', StringComparison.Ordinal)..(workerAssets.LastIndexOf('}') + 1)]);
        Dictionary<string, string> inventory = assets.RootElement.GetProperty("assets").EnumerateArray()
            .ToDictionary(keySelector: asset => asset.GetProperty("url").GetString()!, elementSelector: asset => asset.GetProperty("hash").GetString()!,
                StringComparer.Ordinal);

        await Assert.That(inventory.Keys.Any(url => url.StartsWith("definition-store/", StringComparison.Ordinal))).IsFalse();
        await Assert.That(inventory.ContainsKey("js/browser-store.js")).IsFalse();
        await Assert.That(inventory.Keys.Any(url => url.StartsWith("_framework/Configurator.Presentation.", StringComparison.Ordinal))).IsTrue();
        string catalog = inventory.Keys.Single(url => url.StartsWith("_framework/Configurator.Catalog.Embedded.", StringComparison.Ordinal)
            && url.EndsWith(".wasm", StringComparison.Ordinal));

        string stylesheet = ReleaseTestPaths.WorkspaceStylesheet(directory);
        await Assert.That(inventory.Keys.Where(path =>
            path.StartsWith(ReleaseTestPaths.WorkspaceStylesDirectory, StringComparison.Ordinal)
            && path.EndsWith(".bundle.scp.css", StringComparison.Ordinal))).IsEquivalentTo([stylesheet]);
        foreach (string relative in new[]
        {
            "Configurator.Browser.styles.css",
            catalog,
            stylesheet,
            "_content/MudBlazor/MudBlazor.min.css",
            "_content/MudBlazor/MudBlazor.min.js",
            "js/browser-appearance.js",
            "js/browser-definition-source.js",
            "js/browser-artifacts.js",
            "js/workspace-interactions.js",
            "js/configuration-rendering.js"
        })
        {
            await Assert.That(inventory.ContainsKey(relative)).IsTrue().Because(relative);
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(path1: directory, path2: relative)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(bytes).IsNotEmpty().Because(relative);
            await Assert.That(inventory[relative]).IsEqualTo("sha256-" + Convert.ToBase64String(SHA256.HashData(bytes)));
        }

        string serviceWorker = await File.ReadAllTextAsync(Path.Combine(path1: directory, path2: "service-worker.js")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(serviceWorker).DoesNotContain("browser-store.js");
        await Assert.That(serviceWorker).DoesNotContain("definition-store/");
    }

    [Test]
    [NotInParallel(StoreBuild)]
    public async Task PublishedCatalogContainsTheGeneratedIndexAndEveryCanonicalSnapshot()
    {
        string tempRoot = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-store-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempRoot);
            string package = Path.Combine(path1: tempRoot, path2: "candidate");
            var build = await ReleaseTestPaths.Run("dotnet", "run", "--file",
                "eng/configurator/BuildDefinitionStore.cs", "--",
                "--source", Path.Combine(path1: ReleaseTestPaths.Root, path2: "store"),
                "--output", package,
                "--schema", Path.Combine(path1: tempRoot, path2: "curation.schema.json"),
                "--write").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(build.ExitCode).IsEqualTo(0).Because(build.Output);

            string framework = Path.Combine(path1: ReleaseTestPaths.PackageRoot, path2: "browser/wwwroot/_framework");
            byte[] catalog = await File.ReadAllBytesAsync(Directory.GetFiles(path: framework, searchPattern: "Configurator.Catalog.Embedded.*.wasm").Single())
                .ConfigureAwait(continueOnCapturedContext: true);
            byte[] presentation = await File.ReadAllBytesAsync(Directory.GetFiles(path: framework, searchPattern: "Configurator.Presentation.*.wasm").Single())
                .ConfigureAwait(continueOnCapturedContext: true);
            foreach (string file in Directory.EnumerateFiles(path: package, searchPattern: "*.json", SearchOption.AllDirectories))
            {
                string path = Path.GetRelativePath(relativeTo: package, path: file).Replace(oldChar: '\\', newChar: '/');
                byte[] logicalName = Encoding.UTF8.GetBytes("Configurator.Store." + path);
                byte[] expected = await File.ReadAllBytesAsync(file).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(catalog.AsSpan().IndexOf(logicalName)).IsGreaterThanOrEqualTo(0).Because(path);
                await Assert.That(catalog.AsSpan().IndexOf(expected)).IsGreaterThanOrEqualTo(0).Because(path);
                await Assert.That(presentation.AsSpan().IndexOf(logicalName)).IsEqualTo(-1);
                await Assert.That(presentation.AsSpan().IndexOf(expected)).IsEqualTo(-1);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Test]
    [NotInParallel(StoreBuild)]
    public async Task IncrementalBuildReflectsOnlyCurrentInputsAndRecoversAfterRejectedGeneration()
    {
        string root = Directory.CreateTempSubdirectory("configurator-catalog-build-").FullName;
        try
        {
            string source = Directory.CreateDirectory(Path.Combine(path1: root, path2: "source")).FullName;
            string other = Directory.CreateDirectory(Path.Combine(path1: root, path2: "other")).FullName;
            string first = Directory.CreateDirectory(Path.Combine(path1: source, path2: "alpha")).FullName;
            string second = Directory.CreateDirectory(Path.Combine(path1: other, path2: "alpha")).FullName;
            string artifacts = Path.Combine(path1: root, path2: "build");
            string isolated = Path.Combine(path1: root, path2: "independent");
            string entry = Path.Combine(path1: first, path2: "alpha-1.0.json");
            string added = Path.Combine(path1: first, path2: "alpha-2.0.json");
            Definition original = WriteRevision(entry, 1, "original");
            Definition independent = WriteRevision(Path.Combine(path1: second, path2: "alpha-1.0.json"), 1, "isolated");
            await Task.WhenAll(
                BuildCatalogAsync(output: artifacts, source: source, restore: true),
                BuildCatalogAsync(output: isolated, source: other, restore: true)).ConfigureAwait(continueOnCapturedContext: true);
            await CheckSnapshotsAsync(artifacts, original).ConfigureAwait(continueOnCapturedContext: true);
            await CheckSnapshotsAsync(isolated, independent).ConfigureAwait(continueOnCapturedContext: true);

            Definition extra = WriteRevision(added, 2, "extra");
            await BuildCatalogAsync(output: artifacts, source: source).ConfigureAwait(continueOnCapturedContext: true);
            await CheckSnapshotsAsync(artifacts, original, extra).ConfigureAwait(continueOnCapturedContext: true);
            File.Delete(added);
            await BuildCatalogAsync(output: artifacts, source: source).ConfigureAwait(continueOnCapturedContext: true);
            await CheckSnapshotsAsync(artifacts, original).ConfigureAwait(continueOnCapturedContext: true);

            DateTime stamp = File.GetLastWriteTimeUtc(entry);
            Definition replacement = WriteRevision(entry, 1, "replaced");
            File.SetLastWriteTimeUtc(entry, stamp);
            await BuildCatalogAsync(output: artifacts, source: source).ConfigureAwait(continueOnCapturedContext: true);
            await CheckSnapshotsAsync(artifacts, replacement).ConfigureAwait(continueOnCapturedContext: true);
            // Stop after generation, leaving a fully populated stage that a later build must ignore.
            await BuildCatalogAsync(output: artifacts, source: other, stageOnly: true).ConfigureAwait(continueOnCapturedContext: true);
            await CheckSnapshotsAsync(artifacts, replacement).ConfigureAwait(continueOnCapturedContext: true);
            await File.WriteAllTextAsync(path: entry, contents: "{}").ConfigureAwait(continueOnCapturedContext: true);
            await BuildCatalogAsync(output: artifacts, source: source, reject: true).ConfigureAwait(continueOnCapturedContext: true);
            await CheckSnapshotsAsync(artifacts, replacement).ConfigureAwait(continueOnCapturedContext: true);
            await BuildCatalogAsync(output: artifacts, source: null).ConfigureAwait(continueOnCapturedContext: true);
            var restored = ReadCatalog(artifacts);
            await Assert.That(restored.GetManifestResourceNames()).IsEquivalentTo([
                "Configurator.Store.index.json",
                "Configurator.Store.definitions/grafana-oss/grafana-oss-13.2.2.json",
                "Configurator.Store.definitions/islamu-event/islamu-event-v0.1.json",
                "Configurator.Store.definitions/minimal-self-hosted/minimal-self-hosted-1.0.json"]);
            await CheckSnapshotsAsync(isolated, independent).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static Definition WriteRevision(string entry, int revision, string property)
    {
        string json = $$$"""
            {
              "$schema":"urn:islamu:configurator:authoring:v0.0.1",
              "identity":{"familyId":"12345678-1234-4234-8234-1234567890ab","revision":{{{revision}}}},
              "project":{"id":"alpha","name":"Example","description":"Example service.","repository":"https://example.invalid/repo","definitionLicense":"MIT"},
              "applicationVersions":["{{{revision}}}.0"],
              "configuration":{"type":"object","additionalProperties":false,
                "properties":{"{{{property}}}":{"type":"string","x-configurator":{"sensitivity":"public"} } } },
              "outputs":{"service.json":{"id":"settings","format":"json"} }
            }
            """;
        File.WriteAllText(path: entry, contents: json);
        return DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(json));
    }

    private static async Task BuildCatalogAsync(string output, string? source, bool restore = false, bool reject = false, bool stageOnly = false)
    {
        var arguments = new List<string> { "build", "src/Configurator.Catalog.Embedded/Configurator.Catalog.Embedded.csproj",
            "--configuration", "Release", "--artifacts-path", output, "-m:2", "--verbosity", "quiet" };
        if (!restore) arguments.AddRange(["--no-restore", "--no-dependencies"]);
        if (stageOnly) arguments.Add("-target:GenerateStoreAssets");
        if (source is not null) arguments.Add("-p:DefinitionStoreSourceRoot=" + source);
        var result = await ReleaseTestPaths.Run("dotnet", [.. arguments]).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(reject ? 1 : 0).Because(result.Output);
    }

    private static System.Reflection.Assembly ReadCatalog(string output)
    {
        string directory = Path.Combine(path1: output, path2: "bin", path3: "Configurator.Catalog.Embedded");
        string path = Directory.GetFiles(path: directory, searchPattern: "Configurator.Catalog.Embedded.dll", SearchOption.AllDirectories).Single();
        return System.Reflection.Assembly.Load(File.ReadAllBytes(path));
    }

    private static async Task CheckSnapshotsAsync(string output, params Definition[] expected)
    {
        var assembly = ReadCatalog(output);
        byte[] Read(string name)
        {
            using Stream stream = assembly.GetManifestResourceStream(name)!;
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            return bytes.ToArray();
        }
        const string index = "Configurator.Store.index.json";
        var project = DefinitionStoreIndexParser.ParseIndex(Read(index)).Single();
        await Assert.That(project.ProjectId).IsEqualTo("alpha");
        await Assert.That(project.Revisions.Count).IsEqualTo(expected.Length);
        var names = new List<string> { index };
        foreach (var definition in expected)
        {
            var revision = project.Revisions.Single(item => item.Revision == definition.Revision);
            string path = $"definitions/alpha/alpha-{definition.Revision}.0.json";
            await Assert.That(revision.SnapshotPath).IsEqualTo(path);
            await Assert.That(revision.Digest).IsEqualTo(definition.Digest.Value);
            string name = "Configurator.Store." + path;
            names.Add(name);
            await Assert.That(Read(name).AsSpan().SequenceEqual(definition.CanonicalBytes.Span)).IsTrue();
        }
        await Assert.That(assembly.GetManifestResourceNames()).IsEquivalentTo(names);
    }

    [Test]
    [NotInParallel(StoreBuild)]
    public async Task StorePublishesOnlyCanonicalBytesAndKeepsPreviousPackageOnRefusedProject()
    {
        if (!OperatingSystem.IsLinux()) return; // Declared-project capture is a Linux-native feature.
        string temp = Directory.CreateTempSubdirectory("configurator-store-candidate-").FullName;
        try
        {
            string source = Path.Combine(path1: temp, path2: "source");
            string project = Directory.CreateDirectory(Path.Combine(path1: source, path2: "alpha")).FullName;
            string previous = Path.Combine(path1: temp, path2: "previous");
            string candidate = Path.Combine(path1: temp, path2: "candidate");
            string schema = Path.Combine(path1: temp, path2: "curation.schema.json");
            string entry = Path.Combine(path1: project, path2: "alpha-1.0.json");
            async Task<(int ExitCode, string Output)> Write(string target) =>
                await ReleaseTestPaths.Run("dotnet", "run", "--file", "eng/configurator/BuildDefinitionStore.cs", "--",
                    "--source", source, "--output", target, "--schema", schema, "--write").ConfigureAwait(continueOnCapturedContext: true);
            static Dictionary<string, string> Inventory(string root) => Directory
                .EnumerateFiles(path: root, searchPattern: "*", SearchOption.AllDirectories)
                .ToDictionary(keySelector: path => Path.GetRelativePath(relativeTo: root, path: path).Replace(oldChar: '\\', newChar: '/'),
                    elementSelector: path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), StringComparer.Ordinal);

            var root = JsonNode.Parse("""
                {
                  "$schema":"urn:islamu:configurator:authoring:v0.0.1",
                  "identity":{"familyId":"12345678-1234-4234-8234-1234567890ab","revision":2},
                  "project":{"id":"alpha","name":"Example","description":"Example service.","repository":"https://example.invalid/repo","definitionLicense":"MIT"},
                  "applicationVersions":["1.0"],
                  "configuration":{"type":"object","additionalProperties":false,"properties":{"mode":{"type":"string","x-configurator":{"sensitivity":"public"}}}},
                  "outputs":{"service.json":{"id":"settings","format":"json"}}
                }
                """)!.AsObject();
            await File.WriteAllTextAsync(path: entry, contents: root.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
            (int exit, string output) = await Write(previous).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(exit).IsEqualTo(0).Because(output);
            Dictionary<string, string> frozen = Inventory(previous);
            await Assert.That(frozen.Keys).IsEquivalentTo(["index.json", "definitions/alpha/alpha-1.0.json"]);

            string fragments = Directory.CreateDirectory(Path.Combine(path1: project, path2: "fragments")).FullName;
            string fragment = Path.Combine(path1: fragments, path2: "configuration.json");
            var fields = root["configuration"]!.AsObject();
            var split = new JsonObject { ["configuration"] = new JsonObject { ["properties"] = fields["properties"]!.DeepClone() } };
            fields.Remove("properties");
            root["includes"] = new JsonArray(new JsonObject { ["path"] = "./fragments/configuration.json" });
            await File.WriteAllTextAsync(path: entry, contents: root.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
            await File.WriteAllTextAsync(path: fragment, contents: split.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
            (exit, output) = await Write(candidate).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(exit).IsEqualTo(0).Because(output);
            await Assert.That(Inventory(candidate)).IsEquivalentTo(frozen);

            await File.WriteAllTextAsync(path: Path.Combine(path1: fragments, path2: "undeclared.json"), contents: "{}").ConfigureAwait(continueOnCapturedContext: true);
            (exit, output) = await Write(previous).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(exit).IsEqualTo(1).Because(output);
            await Assert.That(output).Contains("store-layout-invalid");
            await Assert.That(Inventory(previous)).IsEquivalentTo(frozen);
            string rejected = Path.Combine(path1: temp, path2: "rejected");
            (exit, output) = await Write(rejected).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(exit).IsEqualTo(1).Because(output);
            await Assert.That(Directory.Exists(rejected)).IsFalse();
        }
        finally { Directory.Delete(temp, recursive: true); }
    }
}
