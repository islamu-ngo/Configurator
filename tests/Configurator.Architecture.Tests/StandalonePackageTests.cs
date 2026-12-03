using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Configurator.Architecture.Tests;

[Category("Packaging")]
public sealed class StandalonePackageTests
{
    [Test]
    [Arguments("cli", "islamu-configurator")]
    [Arguments("terminal", "islamu-configurator-terminal")]
    [Arguments("desktop", "islamu-configurator-desktop")]
    public async Task NativePackageIncludesStandaloneExecutableAndOwnership(string surface, string executable)
    {
        string directory = Path.Combine(ReleaseTestPaths.PackageRoot, surface, "linux-x64");
        await Assert.That(File.Exists(Path.Combine(directory, executable))).IsTrue();
        foreach (string path in new[] { "LICENSE", "THIRD-PARTY-NOTICES.md",
            "schemas/setup-definition.schema.json", "schemas/configurator-cli.schema.json",
            "contracts/package.json", "contracts/native-release-capabilities.json" })
            await Assert.That(File.Exists(Path.Combine(directory, path))).IsTrue().Because(path);
        await AssertPackagedDefinitionContracts(directory);
        using JsonDocument contract = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "contracts/package.json")));
        await Assert.That(contract.RootElement.GetProperty("surface").GetString()).IsEqualTo(surface);
        await Assert.That(contract.RootElement.GetProperty("executableName").GetString()).IsEqualTo(executable);
        await Assert.That(Directory.GetFiles(Path.Combine(directory, "dependency-notices"), "*.nuspec", SearchOption.AllDirectories).Length)
            .IsGreaterThan(0);
        using JsonDocument dependencies = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "dependency-notices/packages.json")));
        await Assert.That(dependencies.RootElement.EnumerateArray().Any(item =>
            item.GetString()!.StartsWith("Microsoft.NETCore.App.Runtime.linux-x64/", StringComparison.Ordinal))).IsTrue();
        await Assert.That(dependencies.RootElement.EnumerateArray().Select(item => item.GetString()!)
            .Where(name => name.StartsWith("Avalonia.Headless/", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Avalonia.Fonts.Inter/", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("TUnit", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Event.", StringComparison.Ordinal))).IsEmpty();
        await AssertTerminalDependencyNotices(directory, surface == "terminal");
        foreach (string notice in new[] { "LICENSE", "THIRD-PARTY-NOTICES.md" })
            await Assert.That(ReleaseTestPaths.Hash(File.ReadAllBytes(Path.Combine(directory, notice))))
                .IsEqualTo(ReleaseTestPaths.Hash(File.ReadAllBytes(Path.Combine(ReleaseTestPaths.Root, notice))));
        string[] files = Directory.GetFiles(directory, "*", SearchOption.AllDirectories);
        await Assert.That(files.Where(path => Path.GetExtension(path) is ".dll" or ".pdb"
            || Path.GetFileName(path).StartsWith("Event.", StringComparison.Ordinal)
            || Path.GetFileName(path).Contains("Tests", StringComparison.Ordinal))).IsEmpty();
    }

    [Test]
    public async Task NativeCliPackageExecutesClosedMachineContractsOnCurrentHost()
    {
        var result = await ReleaseTestPaths.RunInDirectory(ReleaseTestPaths.Root, "dotnet", "run",
            ".ci/scripts/validate-cli-package.cs", "--",
            "--package-directory", ReleaseTestPaths.NativeCliPackage,
            "--expected-rid", ReleaseTestPaths.NativeCliRid);
        Console.WriteLine(result.Output);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        await Assert.That(result.StandardError).IsEmpty();
        await Assert.That(result.Output).Contains("CLI_PACKAGE_RESULT passed failedCohorts=0");
    }

    [Test]
    public async Task BrowserPackageIsCompleteStaticWasmWithoutNativeOrTestAssemblies()
    {
        string directory = Path.Combine(ReleaseTestPaths.PackageRoot, "browser/wwwroot");
        foreach (string path in new[] { "index.html", "manifest.webmanifest", "service-worker.js", "service-worker-assets.js",
            "pwa-lifecycle.js", "LICENSE", "THIRD-PARTY-NOTICES.md",
            "css/layers.css", "css/reset.css", "css/base.css", "css/tokens.css", "css/mudblazor-overrides.css",
            "css/components.css", "css/utilities.css", "js/browser-appearance.js", "js/workspace-interactions.js",
            "js/browser-artifacts.js", "js/browser-definition-source.js", "js/configuration-rendering.js",
            "_content/MudBlazor/MudBlazor.min.css", "_content/MudBlazor/MudBlazor.min.js",
            "contracts/browser-release-capabilities.json", "schemas/setup-definition.schema.json" })
            await Assert.That(File.Exists(Path.Combine(directory, path))).IsTrue().Because(path);
        await AssertPackagedDefinitionContracts(directory);
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "manifest.webmanifest")));
        JsonElement icons = manifest.RootElement.GetProperty("icons");
        await Assert.That(icons.GetArrayLength()).IsGreaterThan(0);
        foreach (JsonElement icon in icons.EnumerateArray())
        {
            string relative = icon.GetProperty("src").GetString()!;
            await Assert.That(Uri.TryCreate(relative, UriKind.Relative, out _) && !relative.Contains("..", StringComparison.Ordinal)).IsTrue();
            await Assert.That(File.Exists(Path.Combine(directory, relative))).IsTrue().Because(relative);
        }
        string[] frameworkFiles = Directory.GetFiles(Path.Combine(directory, "_framework"));
        await Assert.That(frameworkFiles.Any(path => Path.GetFileName(path).StartsWith("dotnet", StringComparison.Ordinal)
            && Path.GetExtension(path) == ".js")).IsTrue();
        await Assert.That(frameworkFiles.Any(path => Path.GetFileName(path).StartsWith("Configurator.Browser", StringComparison.Ordinal)
            && Path.GetExtension(path) == ".wasm")).IsTrue();
        foreach (string owner in new[] { "Core", "Presentation" })
            await Assert.That(frameworkFiles.Any(path => Path.GetFileName(path).StartsWith($"Configurator.{owner}", StringComparison.Ordinal)
                && Path.GetExtension(path) == ".wasm")).IsTrue().Because($"Browser-safe {owner} must be packaged.");
        await Assert.That(Directory.GetFiles(Path.Combine(directory, "dependency-notices"), "*.nuspec", SearchOption.AllDirectories).Length)
            .IsGreaterThan(0);
        using JsonDocument dependencies = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "dependency-notices/packages.json")));
        await Assert.That(dependencies.RootElement.EnumerateArray().Any(item =>
            item.GetString()!.StartsWith("Microsoft.NETCore.App.Runtime.Mono.browser-wasm/", StringComparison.Ordinal))).IsTrue();
        await AssertTerminalDependencyNotices(directory, expected: false);
        await Assert.That(frameworkFiles.Where(path => Path.GetFileName(path).StartsWith("Configurator.Artifacts", StringComparison.Ordinal)
            || Path.GetFileName(path).StartsWith("Configurator.Browser.Worker", StringComparison.Ordinal)
            || Path.GetFileName(path).StartsWith("Configurator.Cli", StringComparison.Ordinal)
            || Path.GetFileName(path).StartsWith("Configurator.Terminal", StringComparison.Ordinal)
            || Path.GetFileName(path).StartsWith("Configurator.Desktop", StringComparison.Ordinal)
            || Path.GetFileName(path).StartsWith("Avalonia", StringComparison.Ordinal)
            || Path.GetFileName(path).StartsWith("Terminal.Gui", StringComparison.Ordinal)
            || Path.GetFileName(path).StartsWith("Spectre.Console", StringComparison.Ordinal)
            || Path.GetFileName(path).StartsWith("Event.", StringComparison.Ordinal)
            || Path.GetFileName(path).StartsWith("Explore.", StringComparison.Ordinal)
            || Path.GetFileName(path).Contains("TUnit", StringComparison.Ordinal)
            || Path.GetFileName(path).Contains("Tests", StringComparison.Ordinal))).IsEmpty();
        using JsonDocument contract = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "contracts/browser-release-capabilities.json")));
        JsonElement capabilities = contract.RootElement.GetProperty("capabilities");
        foreach (string enabled in new[] { "secretEntry", "secretEntryRequiresWorkspaceConsent", "privateExport",
            "privateExportRequiresUserAction", "publicAssetCache", "explicitPublicDefinitionCache" })
            await Assert.That(capabilities.GetProperty(enabled).GetBoolean()).IsTrue().Because(enabled);
        foreach (string disabled in new[] { "persistence", "answerPersistence", "nativeProtectedSave", "targetAuthentication", "targetApply", "telemetry" })
            await Assert.That(capabilities.GetProperty(disabled).GetBoolean()).IsFalse().Because(disabled);
    }

    [Test]
    public async Task BrowserDiscoveryResolvesOnlyDeclaredPublicBytesOffline()
    {
        string webRoot = Path.Combine(ReleaseTestPaths.PackageRoot, "browser/wwwroot");
        const string prefix = ".well-known/agent-skills/";
        string indexPath = prefix + "index.json";
        byte[] Read(string path) => File.ReadAllBytes(Path.Combine(webRoot, path));
        using JsonDocument index = JsonDocument.Parse(Read(indexPath));
        await Assert.That(index.RootElement.GetProperty("$schema").GetString())
            .IsEqualTo("https://schemas.agentskills.io/discovery/0.2.0/schema.json");
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllBytes(
            Path.Combine(ReleaseTestPaths.Root, "eng/configurator/browser-discovery.json")));
        var assets = new HashSet<string>(StringComparer.Ordinal) { "llms.txt", indexPath };
        var texts = new List<string> { "llms.txt" };
        var llmsTargets = new HashSet<string>(StringComparer.Ordinal) { indexPath };
        foreach (JsonElement doc in manifest.RootElement.GetProperty("documents").EnumerateArray())
            await AddText(doc.GetProperty("path").GetString()!);
        JsonElement[] skills = index.RootElement.GetProperty("skills").EnumerateArray().ToArray();
        await Assert.That(skills).IsNotEmpty();
        var declarations = manifest.RootElement.GetProperty("skills").EnumerateArray()
            .ToDictionary(skill => skill.GetProperty("name").GetString()!, StringComparer.Ordinal);
        await Assert.That(skills.Select(skill => skill.GetProperty("name").GetString()!)).IsEquivalentTo(declarations.Keys);
        foreach (JsonElement skill in skills)
        {
            string name = skill.GetProperty("name").GetString()!;
            string directory = $"skills/{name}/";
            string[] entries = declarations[name].GetProperty("files").EnumerateArray()
                .Select(file => file.GetString()!).ToArray();
            await Assert.That(entries).Contains("SKILL.md");
            string skillText = directory + "SKILL.md";
            foreach (string entry in entries)
                await AddText(directory + entry, entry == "SKILL.md");
            string url = skill.GetProperty("url").GetString()!;
            string type = skill.GetProperty("type").GetString()!;
            await Assert.That(type).IsEqualTo(entries.Length == 1 ? "skill-md" : "skill-zip");
            await Assert.That(url).IsEqualTo(entries.Length == 1 ? skillText : $"skills/{name}.zip");
            await Assert.That(string.IsNullOrWhiteSpace(skill.GetProperty("description").GetString())).IsFalse();
            byte[] payload = Read(prefix + url);
            await Assert.That(skill.GetProperty("digest").GetString()).IsEqualTo("sha256:" + ReleaseTestPaths.Hash(payload));
            if (type != "skill-zip") continue;
            assets.Add(prefix + url);
            using ZipArchive zip = new(new MemoryStream(payload), ZipArchiveMode.Read);
            await Assert.That(zip.Entries.Select(entry => entry.FullName)).IsEquivalentTo(entries);
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                using Stream stream = entry.Open();
                using MemoryStream extracted = new();
                stream.CopyTo(extracted);
                await Assert.That(extracted.ToArray().SequenceEqual(Read(prefix + directory + entry.FullName)))
                    .IsTrue().Because(entry.FullName);
                foreach (string target in MarkdownTargets(Encoding.UTF8.GetString(extracted.ToArray())))
                    await Assert.That(entries).Contains(Resolve(entry.FullName, target));
            }
        }

        await Assert.That(Directory.EnumerateFiles(Path.Combine(webRoot, prefix), "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(webRoot, path).Replace('\\', '/'))
            .Where(path => !path.EndsWith(".gz", StringComparison.Ordinal) && !path.EndsWith(".br", StringComparison.Ordinal)))
            .IsEquivalentTo(assets.Where(path => path.StartsWith(prefix, StringComparison.Ordinal)));
        await Assert.That(MarkdownTargets(Encoding.UTF8.GetString(Read("llms.txt")))).IsEquivalentTo(llmsTargets);
        foreach (string path in texts)
        {
            string text = Encoding.UTF8.GetString(Read(path));
            await Assert.That(Regex.IsMatch(text, @"(?i)\.agents/|docs/internal/|(?:^|[\s`])(?:src|dev|eng|tests)/|-----BEGIN [A-Z ]*PRIVATE KEY-----"))
                .IsFalse().Because(path);
            foreach (string target in MarkdownTargets(text))
                await Assert.That(assets).Contains(Resolve(path, target));
        }

        async Task AddText(string path, bool listed = true)
        {
            string publicPath = prefix + path;
            await Assert.That(Read(publicPath).SequenceEqual(File.ReadAllBytes(Path.Combine(ReleaseTestPaths.Root, path))))
                .IsTrue().Because(publicPath);
            assets.Add(publicPath);
            texts.Add(publicPath);
            if (listed) llmsTargets.Add(publicPath);
        }

        static IEnumerable<string> MarkdownTargets(string text) => Regex.Matches(text, @"\[[^]\r\n]+\]\(([^)\r\n]+)\)")
            .Select(match => match.Groups[1].Value);

        static string Resolve(string source, string target)
        {
            if (!Regex.IsMatch(target, @"\A(?:[a-zA-Z0-9_.-]+/)*[a-zA-Z0-9_.-]+\z"))
                throw new InvalidDataException($"Non-local discovery link in {source}");
            var parts = source.Split('/').SkipLast(1).ToList();
            foreach (string part in target.Split('/'))
            {
                if (part == "..")
                {
                    if (parts.Count == 0) throw new InvalidDataException($"Escaping discovery link in {source}");
                    parts.RemoveAt(parts.Count - 1);
                }
                else if (part != ".") parts.Add(part);
            }
            return string.Join('/', parts);
        }
    }

    private static async Task AssertPackagedDefinitionContracts(string directory)
    {
        byte[] baselineBytes = File.ReadAllBytes(Path.Combine(directory, "contracts/frozen-contract-baseline.json"));
        await Assert.That(ReleaseTestPaths.Hash(baselineBytes)).IsEqualTo(ReleaseTestPaths.Hash(
            File.ReadAllBytes(Path.Combine(ReleaseTestPaths.Root, "eng/configurator/generated/frozen-contract-baseline.json"))));
        using JsonDocument baseline = JsonDocument.Parse(baselineBytes);
        foreach ((string fileName, string? digestProperty) in new (string, string?)[]
        {
            ("setup-definition.schema.json", "definitionSchemaSha256"),
            ("configurator-authoring.schema.json", "authoringSchemaSha256"),
            ("configurator-cli.schema.json", "commandSchemaSha256"),
            ("configurator-answers.schema.json", null)
        })
        {
            byte[] distributed = File.ReadAllBytes(Path.Combine(directory, "schemas", fileName));
            string digest = ReleaseTestPaths.Hash(distributed);
            await Assert.That(digest).IsEqualTo(ReleaseTestPaths.Hash(
                File.ReadAllBytes(Path.Combine(ReleaseTestPaths.Root, "schemas", fileName)))).Because(fileName);
            if (digestProperty is not null)
                await Assert.That(digest).IsEqualTo(baseline.RootElement.GetProperty(digestProperty).GetString()).Because(fileName);
        }
        await Assert.That(Directory.GetFiles(Path.Combine(directory, "schemas"), "*.schema.json", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(Path.Combine(directory, "schemas"), path)))
            .IsEquivalentTo(["configurator-authoring.schema.json", "setup-definition.schema.json",
                "configurator-answers.schema.json", "configurator-cli.schema.json", "definition-store-curation.schema.json"]);
        await Assert.That(baseline.RootElement.GetProperty("targetApply").GetBoolean()).IsFalse();
        await Assert.That(baseline.RootElement.GetProperty("signedPublicationEnabled").GetBoolean()).IsFalse();
    }

    private static async Task AssertTerminalDependencyNotices(string directory, bool expected)
    {
        string notices = Path.Combine(directory, "dependency-notices");
        using JsonDocument inventory = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(notices, "packages.json")));
        string[] packages = inventory.RootElement.EnumerateArray().Select(item => item.GetString()!).ToArray();
        await Assert.That(packages.Where(item => item.StartsWith("ISLAMU.Terminal.Gui/", StringComparison.OrdinalIgnoreCase))).IsEmpty();
        await Assert.That(Directory.Exists(Path.Combine(notices, "islamu.terminal.gui"))).IsFalse();
        foreach (string id in new[] { "Terminal.Gui", "TextMateSharp", "TextMateSharp.Grammars", "Onigwrap" })
        {
            string? package = packages.SingleOrDefault(item => item.StartsWith(id + "/", StringComparison.OrdinalIgnoreCase));
            await Assert.That(package is not null).IsEqualTo(expected).Because(id);
            string packageDirectory = Path.Combine(notices, id.ToLowerInvariant());
            await Assert.That(Directory.Exists(packageDirectory)).IsEqualTo(expected).Because(id);
            if (package is null) continue;
            string[] identity = package.Split('/');
            string versionDirectory = Path.Combine(packageDirectory, identity[1].ToLowerInvariant());
            await Assert.That(Directory.GetFiles(versionDirectory, "*.nuspec")).IsNotEmpty().Because(id);
            if (id != "Onigwrap")
            {
                string filename = id == "TextMateSharp.Grammars" ? "THIRD-PARTY-NOTICES.txt" : "LICENSE";
                string supplemental = Path.Combine(identity[0].ToLowerInvariant(), identity[1].ToLowerInvariant());
                await Assert.That(ReleaseTestPaths.Hash(File.ReadAllBytes(Path.Combine(notices, supplemental,
                    "supplemental", filename))))
                    .IsEqualTo(ReleaseTestPaths.Hash(File.ReadAllBytes(Path.Combine(ReleaseTestPaths.Root,
                        "eng/configurator/dependency-notices", supplemental, filename))));
            }
            if (id == "Onigwrap")
                await Assert.That(Directory.GetFiles(versionDirectory, "*", SearchOption.AllDirectories).Any(path =>
                    Path.GetFileName(path).Contains("license", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(path).Contains("notice", StringComparison.OrdinalIgnoreCase))).IsTrue();
        }
    }
}
