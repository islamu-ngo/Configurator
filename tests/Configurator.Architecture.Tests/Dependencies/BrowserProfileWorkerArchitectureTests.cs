namespace Configurator.Architecture.Tests;

using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;

internal sealed class BrowserProfileWorkerArchitectureTests
{
    private const string BrowserProject = "src/Configurator.Browser/Configurator.Browser.csproj";
    private const string WorkspaceProject = "src/Configurator.Browser.Workspace/Configurator.Browser.Workspace.csproj";
    private const string WorkerProject = "src/Configurator.Browser.Worker/Configurator.Browser.Worker.csproj";

    [Test]
    public async Task BrowserAndWorkerCompileTheSameWireSource()
    {
        var browser = await EvaluateWireSource(WorkspaceProject).ConfigureAwait(continueOnCapturedContext: true);
        var worker = await EvaluateWireSource(WorkerProject).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(browser.Sha256).IsEqualTo(worker.Sha256);
        await Assert.That(browser.Path).IsEqualTo(worker.Path);
    }

    [Test]
    public async Task EvaluatedWireHashDetectsBrowserCompilingADriftedCopy()
    {
        var worker = await EvaluateWireSource(WorkerProject).ConfigureAwait(continueOnCapturedContext: true);
        DirectoryInfo temp = Directory.CreateTempSubdirectory("configurator-wire-drift-");
        try
        {
            string copy = Path.Combine(path1: temp.FullName, path2: "ProfileWorkerContracts.cs");
            File.Copy(sourceFileName: worker.Path, destFileName: copy);
            await File.AppendAllTextAsync(path: copy, contents: "\n// Wire source drift canary.\n").ConfigureAwait(continueOnCapturedContext: true);
            string imports = Path.Combine(path1: temp.FullName, path2: "Drift.targets");
            await File.WriteAllTextAsync(path: imports, contents: """
                <Project>
                  <ItemGroup>
                    <Compile Remove="../Configurator.Browser.Worker/Contracts/ProfileWorkerContracts.cs" />
                    <Compile Include="$(MSBuildThisFileDirectory)ProfileWorkerContracts.cs" Link="Profiles/ProfileWorkerContracts.cs" />
                  </ItemGroup>
                </Project>
                """).ConfigureAwait(continueOnCapturedContext: true);

            var browser = await EvaluateWireSource(WorkspaceProject, "-p:CustomBeforeMicrosoftCommonTargets=" + imports).ConfigureAwait(continueOnCapturedContext: true);

            await Assert.That(browser.Path).IsEqualTo(copy);
            await Assert.That(browser.Sha256).IsNotEqualTo(worker.Sha256);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static async Task<(string Path, string Sha256)> EvaluateWireSource(string project, params string[] properties)
    {
        string[] arguments = ["msbuild", project, "-nologo", "-verbosity:quiet", "-p:Configuration=Release",
            "-getItem:Compile", .. properties];
        var result = await ReleaseTestPaths.Run("dotnet", arguments).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        using JsonDocument evaluation = JsonDocument.Parse(result.Output);
        string[] paths = evaluation.RootElement.GetProperty("Items").GetProperty("Compile").EnumerateArray()
            .Select(item => item.GetProperty("FullPath").GetString()!)
            .Where(path => Path.GetFileName(path) == "ProfileWorkerContracts.cs")
            .ToArray();
        await Assert.That(paths.Length).IsEqualTo(1).Because(project);
        return (paths[0], ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(paths[0]).ConfigureAwait(continueOnCapturedContext: true)));
    }

    [Test]
    public async Task ExecutableGraphsKeepBrowserAndWorkerRuntimeDependenciesSeparate()
    {
        var worker = await ReleaseTestPaths.Run("dotnet", "msbuild",
            WorkerProject, "-nologo",
            "-verbosity:quiet", "-p:Configuration=Release",
            "-getProperty:OutputType,RunAOTCompilation,PublishTrimmed", "-getItem:ProjectReference").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(worker.ExitCode).IsEqualTo(0).Because(worker.Output);
        using JsonDocument workerGraph = JsonDocument.Parse(worker.Output);
        JsonElement workerProperties = workerGraph.RootElement.GetProperty("Properties");
        await Assert.That(workerProperties.GetProperty("OutputType").GetString()).IsEqualTo("Exe");
        await Assert.That(workerProperties.GetProperty("RunAOTCompilation").GetString()).IsEqualTo("true");
        await Assert.That(workerProperties.GetProperty("PublishTrimmed").GetString()).IsEqualTo("true");
        string[] dependencies = workerGraph.RootElement.GetProperty("Items").GetProperty("ProjectReference")
            .EnumerateArray().Where(item => !StandaloneArchitectureTests.IsCodeStyleCompilerInput(item))
            .Select(item => Path.GetFileName(item.GetProperty("FullPath").GetString())).ToArray()!;
        await Assert.That(dependencies).IsEquivalentTo(["Configurator.Core.csproj"]);

        var browser = await ReleaseTestPaths.Run("dotnet", "msbuild",
            BrowserProject, "-nologo",
            "-verbosity:quiet", "-p:Configuration=Release",
            "-getProperty:OutputType,RunAOTCompilation", "-getItem:ProjectReference").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(browser.ExitCode).IsEqualTo(0).Because(browser.Output);
        using JsonDocument browserGraph = JsonDocument.Parse(browser.Output);
        JsonElement browserProperties = browserGraph.RootElement.GetProperty("Properties");
        await Assert.That(browserProperties.GetProperty("OutputType").GetString()).IsEqualTo("Exe");
        await Assert.That(browserProperties.GetProperty("RunAOTCompilation").GetString()).IsEqualTo("true");
        string[] browserDependencies = browserGraph.RootElement.GetProperty("Items").GetProperty("ProjectReference")
            .EnumerateArray().Where(item => !StandaloneArchitectureTests.IsCodeStyleCompilerInput(item))
            .Select(item => Path.GetFileName(item.GetProperty("FullPath").GetString())).ToArray()!;
        await Assert.That(browserDependencies).IsEquivalentTo(["Configurator.Browser.Workspace.csproj"]);

        var workspace = await ReleaseTestPaths.Run("dotnet", "msbuild",
            WorkspaceProject, "-nologo", "-verbosity:quiet", "-p:Configuration=Release",
            "-getProperty:OutputType", "-getItem:ProjectReference").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspace.ExitCode).IsEqualTo(0).Because(workspace.Output);
        using JsonDocument workspaceGraph = JsonDocument.Parse(workspace.Output);
        await Assert.That(workspaceGraph.RootElement.GetProperty("Properties").GetProperty("OutputType").GetString())
            .IsEqualTo("Library");
        string[] workspaceDependencies = workspaceGraph.RootElement.GetProperty("Items").GetProperty("ProjectReference")
            .EnumerateArray().Where(item => !StandaloneArchitectureTests.IsCodeStyleCompilerInput(item))
            .Select(item => Path.GetFileName(item.GetProperty("FullPath").GetString())).ToArray()!;
        await Assert.That(workspaceDependencies).IsEquivalentTo(
            ["Configurator.Core.csproj", "Configurator.Presentation.csproj", "Configurator.Catalog.Embedded.csproj"]);
    }

    [Test]
    public async Task BuiltBrowserTreatsPublishedWorkerFilesAsOrdinaryStaticContent()
    {
        using JsonDocument manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(path1: ReleaseTestPaths.Root,
            path2: "src/Configurator.Browser/obj/Release/net10.0/staticwebassets.build.json")).ConfigureAwait(continueOnCapturedContext: true));
        JsonElement[] assets = manifest.RootElement.GetProperty("Assets").EnumerateArray().ToArray();
        JsonElement[] workerAssets = assets.Where(asset => asset.GetProperty("RelativePath").GetString()!
            .StartsWith("profile-worker/", StringComparison.Ordinal)).ToArray();
        await Assert.That(workerAssets).IsNotEmpty();
        await Assert.That(workerAssets.Any(asset => asset.GetProperty("RelativePath").GetString()!
            .StartsWith("profile-worker/_framework/Configurator.Browser.Worker.", StringComparison.Ordinal))).IsTrue();
        foreach (JsonElement asset in workerAssets)
        {
            await Assert.That(asset.GetProperty("AssetTraitName").GetString()).IsNotEqualTo("WasmResource");
            await Assert.That(asset.GetProperty("SourceId").GetString()).IsEqualTo("Configurator.Browser");
        }
        await Assert.That(assets.Where(asset => asset.GetProperty("AssetTraitName").GetString() == "WasmResource"
            && asset.GetProperty("SourceId").GetString() != "Configurator.Browser")).IsEmpty();
    }

    [Test]
    public async Task PublishedWorkerPublicFilesHaveMatchingOfflineManifestHashes()
    {
        string directory = Path.Combine(path1: ReleaseTestPaths.PackageRoot, path2: "browser/wwwroot");
        string text = await File.ReadAllTextAsync(Path.Combine(path1: directory, path2: "service-worker-assets.js")).ConfigureAwait(continueOnCapturedContext: true);
        using JsonDocument manifest = JsonDocument.Parse(text[text.IndexOf('{', StringComparison.Ordinal)..(text.LastIndexOf('}') + 1)]);
        Dictionary<string, string> inventory = manifest.RootElement.GetProperty("assets").EnumerateArray()
            .ToDictionary(keySelector: asset => asset.GetProperty("url").GetString()!, elementSelector: asset => asset.GetProperty("hash").GetString()!,
                StringComparer.Ordinal);
        string[] publicFiles = Directory.GetFiles(path: Path.Combine(path1: directory, path2: "profile-worker"), searchPattern: "*", SearchOption.AllDirectories)
            .Where(path => Path.GetExtension(path) is not (".br" or ".gz")).ToArray();
        await Assert.That(publicFiles).IsNotEmpty();
        foreach (string path in publicFiles)
        {
            string relative = Path.GetRelativePath(relativeTo: directory, path: path).Replace(oldChar: '\\', newChar: '/');
            await Assert.That(inventory.ContainsKey(relative)).IsTrue().Because(relative);
            await Assert.That(inventory[relative])
                .IsEqualTo("sha256-" + Convert.ToBase64String(SHA256.HashData(await File.ReadAllBytesAsync(path).ConfigureAwait(continueOnCapturedContext: true))))
                .Because(relative);
        }
    }

    [Test]
    public async Task CompiledBrowserNeverLoadsTheWorkerCustodyAssembly()
    {
        foreach (string owner in new[] { "Browser", "Browser.Workspace" })
        {
            using var stream = File.OpenRead(await ReleaseTestPaths.ProductAssemblyAsync(owner).ConfigureAwait(continueOnCapturedContext: true));
            using var pe = new PEReader(stream);
            MetadataReader metadata = pe.GetMetadataReader();
            await Assert.That(metadata.AssemblyReferences.Select(reference =>
                metadata.GetString(metadata.GetAssemblyReference(reference).Name)))
                .DoesNotContain("Configurator.Browser.Worker");
        }
    }

    [Test]
    public async Task GeneratedCryptoOutputRetainsTheReviewedOriginalLicenseAndResolvedIdentity()
    {
        string vendor = Path.Combine(path1: ReleaseTestPaths.Root, path2: "src/Configurator.Browser.Worker/wwwroot/vendor");
        using JsonDocument manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(
            Path.Combine(path1: vendor, path2: "profile-crypto.manifest.json")).ConfigureAwait(continueOnCapturedContext: true));
        JsonElement metadata = manifest.RootElement;
        await Assert.That(metadata.GetProperty("name").GetString()).IsEqualTo("jose");
        await Assert.That(metadata.GetProperty("version").GetString()).IsEqualTo("6.2.17");
        foreach (string name in new[] { "profile-crypto.js", "profile-crypto.LICENSE.txt" })
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(path1: vendor, path2: name)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(Convert.ToHexStringLower(SHA256.HashData(bytes)))
                .IsEqualTo(metadata.GetProperty("outputs").GetProperty(name).GetProperty("sha256").GetString());
        }
        byte[] originalTerms = await File.ReadAllBytesAsync(Path.Combine(path1: vendor, path2: "profile-crypto.LICENSE.txt")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(Convert.ToHexStringLower(SHA256.HashData(originalTerms)))
            .IsEqualTo("8078b0829d6c3e9ecde2f003e1966e4cad3efc6e7a640efbab0313cc166b1af1");
    }
}
