using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Presentation.Store;

namespace Configurator.Architecture.Tests;

[Category("Packaging")]
public sealed class BrowserStorePackageTests
{
    [Test]
    public async Task PublishedBrowserPackageOmitsLegacyStaticStoreAndEmbedsPresentationStore()
    {
        string directory = Path.Combine(ReleaseTestPaths.PackageRoot, "browser/wwwroot");
        await Assert.That(Directory.Exists(Path.Combine(directory, "definition-store"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(directory, "js/browser-store.js"))).IsFalse();

        string workerAssets = await File.ReadAllTextAsync(Path.Combine(directory, "service-worker-assets.js"));
        using JsonDocument assets = JsonDocument.Parse(workerAssets[workerAssets.IndexOf('{')..(workerAssets.LastIndexOf('}') + 1)]);
        Dictionary<string, string> inventory = assets.RootElement.GetProperty("assets").EnumerateArray()
            .ToDictionary(asset => asset.GetProperty("url").GetString()!, asset => asset.GetProperty("hash").GetString()!,
                StringComparer.Ordinal);

        await Assert.That(inventory.Keys.Any(url => url.StartsWith("definition-store/", StringComparison.Ordinal))).IsFalse();
        await Assert.That(inventory.ContainsKey("js/browser-store.js")).IsFalse();
        await Assert.That(inventory.Keys.Any(url => url.StartsWith("_framework/Configurator.Presentation.", StringComparison.Ordinal))).IsTrue();

        foreach (string relative in new[]
        {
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
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(directory, relative));
            await Assert.That(inventory[relative]).IsEqualTo("sha256-" + Convert.ToBase64String(SHA256.HashData(bytes)));
        }

        string serviceWorker = await File.ReadAllTextAsync(Path.Combine(directory, "service-worker.js"));
        await Assert.That(serviceWorker).DoesNotContain("browser-store.js");
        await Assert.That(serviceWorker).DoesNotContain("definition-store/");
    }

    [Test]
    public async Task EmbeddedStoreProviderMatchesGeneratedCheckedInStoreCatalog()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "configurator-store-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempRoot);
            string package = Path.Combine(tempRoot, "candidate");
            var build = await ReleaseTestPaths.Run("dotnet", "run", "--file",
                "eng/configurator/BuildDefinitionStore.cs", "--",
                "--source", Path.Combine(ReleaseTestPaths.Root, "store"),
                "--output", package,
                "--schema", Path.Combine(tempRoot, "curation.schema.json"),
                "--write");
            await Assert.That(build.ExitCode).IsEqualTo(0).Because(build.Output);

            IReadOnlyList<DefinitionStoreProject> expected =
                DefinitionStoreIndexParser.ParseIndex(await File.ReadAllBytesAsync(Path.Combine(package, "index.json")));

            using var provider = new EmbeddedDefinitionStoreProvider();
            IReadOnlyList<DefinitionStoreProject> embedded = await provider.LoadAsync();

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
                    DefinitionStoreResult opened = await provider.OpenAsync(project.ProjectId, revision.Revision);
                    await Assert.That(opened).IsTypeOf<DefinitionStoreResult.Success>().Because($"{project.ProjectId}@{revision.Revision}");
                    var success = (DefinitionStoreResult.Success)opened;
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
    public async Task StorePublishesOnlyCanonicalBytesAndKeepsPreviousPackageOnRefusedProject()
    {
        if (!OperatingSystem.IsLinux()) return; // Declared-project capture is a Linux-native feature.
        string temp = Directory.CreateTempSubdirectory("configurator-store-candidate-").FullName;
        try
        {
            string source = Path.Combine(temp, "source");
            string project = Directory.CreateDirectory(Path.Combine(source, "alpha")).FullName;
            string previous = Path.Combine(temp, "previous");
            string candidate = Path.Combine(temp, "candidate");
            string schema = Path.Combine(temp, "curation.schema.json");
            string entry = Path.Combine(project, "alpha-1.0.json");
            async Task<(int ExitCode, string Output)> Write(string target) =>
                await ReleaseTestPaths.Run("dotnet", "run", "--file", "eng/configurator/BuildDefinitionStore.cs", "--",
                    "--source", source, "--output", target, "--schema", schema, "--write");
            static Dictionary<string, string> Inventory(string root) => Directory
                .EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .ToDictionary(path => Path.GetRelativePath(root, path).Replace('\\', '/'),
                    path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), StringComparer.Ordinal);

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
            await File.WriteAllTextAsync(entry, root.ToJsonString());
            (int exit, string output) = await Write(previous);
            await Assert.That(exit).IsEqualTo(0).Because(output);
            Dictionary<string, string> frozen = Inventory(previous);
            await Assert.That(frozen.Keys).IsEquivalentTo(["index.json", "definitions/alpha/alpha-1.0.json"]);

            string fragments = Directory.CreateDirectory(Path.Combine(project, "fragments")).FullName;
            string fragment = Path.Combine(fragments, "configuration.json");
            var fields = root["configuration"]!.AsObject();
            var split = new JsonObject { ["configuration"] = new JsonObject { ["properties"] = fields["properties"]!.DeepClone() } };
            fields.Remove("properties");
            root["includes"] = new JsonArray(new JsonObject { ["path"] = "./fragments/configuration.json" });
            await File.WriteAllTextAsync(entry, root.ToJsonString());
            await File.WriteAllTextAsync(fragment, split.ToJsonString());
            (exit, output) = await Write(candidate);
            await Assert.That(exit).IsEqualTo(0).Because(output);
            await Assert.That(Inventory(candidate)).IsEquivalentTo(frozen);

            await File.WriteAllTextAsync(Path.Combine(fragments, "undeclared.json"), "{}");
            (exit, output) = await Write(previous);
            await Assert.That(exit).IsEqualTo(1).Because(output);
            await Assert.That(output).Contains("store-layout-invalid");
            await Assert.That(Inventory(previous)).IsEquivalentTo(frozen);
            string rejected = Path.Combine(temp, "rejected");
            (exit, output) = await Write(rejected);
            await Assert.That(exit).IsEqualTo(1).Because(output);
            await Assert.That(Directory.Exists(rejected)).IsFalse();
        }
        finally { Directory.Delete(temp, recursive: true); }
    }
}
