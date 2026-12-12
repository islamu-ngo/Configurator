using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Presentation.Store;

namespace Configurator.Architecture.Tests;

[Category("Packaging")]
internal sealed class BrowserStorePackageTests
{
    // Both generator invocations build Core in the same SDK output directory.
    private const string StoreBuild = "definition-store-build";

    [Test]
    public async Task PublishedBrowserPackageOmitsLegacyStaticStoreAndEmbedsPresentationStore()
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

        string stylesheet = ReleaseTestPaths.WorkspaceStylesheet(directory);
        await Assert.That(inventory.Keys.Where(path =>
            path.StartsWith(ReleaseTestPaths.WorkspaceStylesDirectory, StringComparison.Ordinal)
            && path.EndsWith(".bundle.scp.css", StringComparison.Ordinal))).IsEquivalentTo([stylesheet]);
        foreach (string relative in new[]
        {
            "Configurator.Browser.styles.css",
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
    public async Task EmbeddedStoreProviderMatchesGeneratedCheckedInStoreCatalog()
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

            IReadOnlyList<DefinitionStoreProject> expected =
                DefinitionStoreIndexParser.ParseIndex(await File.ReadAllBytesAsync(Path.Combine(path1: package, path2: "index.json")).ConfigureAwait(continueOnCapturedContext: true));

            using var provider = new EmbeddedDefinitionStoreProvider();
            IReadOnlyList<DefinitionStoreProject> embedded = await provider.LoadAsync().ConfigureAwait(continueOnCapturedContext: true);

            await Assert.That(embedded.Count).IsEqualTo(expected.Count);
            await Assert.That(embedded.Select(project => project.ProjectId).Order(StringComparer.Ordinal).ToArray())
                .IsEquivalentTo(["grafana-oss", "islamu-event", "minimal-self-hosted"]);
            foreach (DefinitionStoreProject project in expected)
            {
                DefinitionStoreProject? match = embedded.SingleOrDefault(candidate => candidate.ProjectId == project.ProjectId);
                await Assert.That(match).IsNotNull().Because(project.ProjectId);
                await Assert.That(match!.FamilyId).IsEqualTo(project.FamilyId);
                await Assert.That(match.Conformance).IsEqualTo(project.Conformance);
                await Assert.That(match.Revisions.Count).IsEqualTo(project.Revisions.Count);
                foreach (DefinitionStoreRevision revision in project.Revisions)
                {
                    DefinitionStoreResult opened = await provider.OpenAsync(project.ProjectId, revision.Revision).ConfigureAwait(continueOnCapturedContext: true);
                    await Assert.That(opened).IsTypeOf<DefinitionStoreSuccess>().Because($"{project.ProjectId}@{revision.Revision}");
                    var success = (DefinitionStoreSuccess)opened;
                    await Assert.That(success.Definition.Digest.Value).IsEqualTo(revision.Digest);
                }
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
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
