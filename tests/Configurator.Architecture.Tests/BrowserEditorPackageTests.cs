using System.Security.Cryptography;
using System.Text.Json;

namespace Configurator.Architecture.Tests;

[Category("Packaging")]
internal sealed class BrowserEditorPackageTests
{
    [Test]
    public async Task NativeEditorAssetOwnerRejectsTamperingOffline()
    {
        var result = await ReleaseTestPaths.Run("dotnet", "run", "--file",
            "eng/configurator/BuildBrowser.cs", "--", "editor", "--self-test").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
    }

    [Test]
    public async Task CheckedInEditorBindsApprovedInputsClosureAndOutputs()
    {
        var result = await ReleaseTestPaths.Run("dotnet", "run", "--file",
            "eng/configurator/BuildBrowser.cs", "--", "editor", "--check", ReleaseTestPaths.Root).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
    }

    [Test]
    public async Task PublishedEditorRetainsExactAssetsAndOfflineInventory()
    {
        string directory = Path.Combine(path1: ReleaseTestPaths.PackageRoot, path2: "browser/wwwroot");
        string source = Path.Combine(path1: ReleaseTestPaths.Root, path2: "src/Configurator.Browser/wwwroot");
        string worker = await File.ReadAllTextAsync(Path.Combine(path1: directory, path2: "service-worker-assets.js")).ConfigureAwait(continueOnCapturedContext: true);
        using JsonDocument assets = JsonDocument.Parse(worker[worker.IndexOf('{', StringComparison.Ordinal)..(worker.LastIndexOf('}') + 1)]);
        Dictionary<string, string> inventory = assets.RootElement.GetProperty("assets").EnumerateArray()
            .ToDictionary(keySelector: asset => asset.GetProperty("url").GetString()!, elementSelector: asset => asset.GetProperty("hash").GetString()!,
                StringComparer.Ordinal);
        string[] paths =
        [
            "js/configuration-developer.js",
            "vendor/configuration-editor.js",
            "vendor/configuration-editor.manifest.json",
            "vendor/configuration-editor.LICENSE.txt"
        ];
        foreach (string relative in paths)
        {
            byte[] published = await File.ReadAllBytesAsync(Path.Combine(path1: directory, path2: relative)).ConfigureAwait(continueOnCapturedContext: true);
            byte[] owned = await File.ReadAllBytesAsync(Path.Combine(path1: source, path2: relative)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(published.AsSpan().SequenceEqual(owned)).IsTrue().Because(relative);
            await Assert.That(inventory.ContainsKey(relative)).IsTrue().Because(relative);
            await Assert.That(inventory[relative]).IsEqualTo("sha256-" + Convert.ToBase64String(SHA256.HashData(published)));
        }
        using JsonDocument manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(
            Path.Combine(path1: directory, path2: "vendor/configuration-editor.manifest.json")).ConfigureAwait(continueOnCapturedContext: true));
        foreach (JsonProperty output in manifest.RootElement.GetProperty("outputs").EnumerateObject())
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(path1: directory, path2: "vendor", path3: output.Name)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(ReleaseTestPaths.Hash(bytes)).IsEqualTo(output.Value.GetProperty("sha256").GetString());
            await Assert.That(bytes.LongLength).IsEqualTo(output.Value.GetProperty("bytes").GetInt64());
        }
    }
}
