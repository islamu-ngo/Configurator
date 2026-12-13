using System.Text.Json;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Configurator.Architecture.Tests;

[NotInParallel]
internal sealed class ReleaseContractTests
{
    private static readonly string[] OperatorSchemas =
    [
        "setup-definition.schema.json", "configurator-authoring.schema.json",
        "configurator-answers.schema.json", "configurator-cli.schema.json",
        "definition-store-curation.schema.json"
    ];

    [Test]
    [Arguments("PublishConfigurator", "ConfiguratorImportComparisonMemoryProbe")]
    [Arguments("PublishConfigurator", "ConfiguratorImportComparisonOwnershipProbe")]
    [Arguments("PublishConfigurator", "ConfiguratorNativeImportComparisonProbe")]
    [Arguments("PublishConfiguratorBrowser", "ConfiguratorImportComparisonMemoryProbe")]
    [Arguments("PublishConfiguratorBrowser", "ConfiguratorImportComparisonOwnershipProbe")]
    [Arguments("PublishConfiguratorBrowser", "ConfiguratorNativeImportComparisonProbe")]
    public async Task ProductionPackagingRejectsMeasurementCandidatesBeforeTouchingOutput(string target, string probe)
    {
        string output = Path.Combine(path1: Path.GetTempPath(), path2: $"configurator-probe-release-{Guid.NewGuid():N}");
        string existing = Path.Combine(path1: output, path2: "browser", path3: "existing.txt");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(existing)!);
            await File.WriteAllTextAsync(path: existing, contents: "existing package").ConfigureAwait(continueOnCapturedContext: true);
            var result = await ReleaseTestPaths.Run("dotnet", "msbuild", "eng/configurator/Configurator.Release.proj",
                "-nologo", "-verbosity:quiet", $"-t:{target}", $"-p:{probe}=true",
                "-p:ConfiguratorRid=linux-x64", $"-p:ConfiguratorOutputRoot={output}").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(result.ExitCode).IsNotEqualTo(0);
            await Assert.That(result.Output).Contains("CONFIGURATOR_PROBE_RELEASE_FORBIDDEN");
            await Assert.That(await File.ReadAllTextAsync(existing).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("existing package");
            await Assert.That(Directory.GetFiles(path: output, searchPattern: "*", SearchOption.AllDirectories)).IsEquivalentTo([existing]);
        }
        finally { Directory.Delete(output, recursive: true); }
    }

    [Test]
    [Arguments("cli", "islamu-configurator", 7)]
    [Arguments("terminal", "islamu-configurator-terminal", 4)]
    [Arguments("desktop", "islamu-configurator-desktop", 1)]
    public async Task EvaluatedReleaseContractPreservesStandaloneAndSupportedHosts(string surface, string executable, int ridCount)
    {
        string path = Path.Combine(path1: Path.GetTempPath(), path2: $"configurator-release-test-{Guid.NewGuid():N}.json");
        try
        {
            var result = await ReleaseTestPaths.Run("dotnet", "msbuild", "eng/configurator/Configurator.Release.proj",
                "-nologo", "-verbosity:quiet", "-t:WriteConfiguratorReleaseContract",
                $"-p:ConfiguratorSurface={surface}", $"-p:ConfiguratorContractOutput={path}").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
            using JsonDocument contract = JsonDocument.Parse(await File.ReadAllBytesAsync(path).ConfigureAwait(continueOnCapturedContext: true));
            JsonElement root = contract.RootElement;
            await Assert.That(root.GetProperty("executableName").GetString()).IsEqualTo(executable);
            await Assert.That(root.GetProperty("runtimeIdentifiers").GetArrayLength()).IsEqualTo(ridCount);
            if (surface == "cli")
            {
                await Assert.That(root.GetProperty("runtimeIdentifiers").EnumerateArray().Select(item => item.GetString()!))
                    .IsEquivalentTo(["linux-x64", "linux-arm64", "linux-musl-x64", "linux-musl-arm64", "osx-x64", "osx-arm64", "win-x64"]);
            }
            await Assert.That(root.GetProperty("selfContained").GetBoolean()).IsTrue();
            await Assert.That(root.GetProperty("publishSingleFile").GetBoolean()).IsTrue();
            await Assert.That(root.GetProperty("publishTrimmed").GetBoolean()).IsFalse();
            await Assert.That(root.GetProperty("includeNativeLibrariesForSelfExtract").GetBoolean()).IsTrue();
            await Assert.That(root.GetProperty("protectedExportHosts").EnumerateArray().Select(item => item.GetString()!)).IsEquivalentTo(["linux"]);
        }
        finally { File.Delete(path); }
    }

    [Test]
    [Arguments("linux-x64")]
    [Arguments("linux-arm64")]
    [Arguments("linux-musl-x64")]
    [Arguments("linux-musl-arm64")]
    [Arguments("osx-x64")]
    [Arguments("osx-arm64")]
    [Arguments("win-x64")]
    public async Task CliAdmitsEachDeclaredModernRuntime(string rid)
    {
        var result = await ReleaseTestPaths.Run("dotnet", "msbuild", "eng/configurator/Configurator.Release.proj",
            "-nologo", "-verbosity:quiet", "-t:ValidateConfiguratorRelease",
            "-p:ConfiguratorSurface=cli", $"-p:ConfiguratorRid={rid}").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
    }

    [Test]
    [Arguments("cli")]
    [Arguments("terminal")]
    [Arguments("desktop")]
    public async Task SchemaRefreshRemovesRetiredSchemasAndPreservesUnrelatedPackageContent(string surface)
    {
        string outputRoot = Path.Combine(path1: Path.GetTempPath(), path2: $"configurator-schema-refresh-{Guid.NewGuid():N}");
        string package = Path.Combine(path1: outputRoot, path2: surface, path3: "linux-x64");
        string schemas = Path.Combine(path1: package, path2: "schemas");
        string[] currentSchemas = OperatorSchemas.Select(name => Path.Combine(path1: ReleaseTestPaths.Root, path2: "schemas", path3: name)).ToArray();
        try
        {
            Directory.CreateDirectory(schemas);
            Directory.CreateDirectory(Path.Combine(path1: package, path2: "contracts"));
            await File.WriteAllTextAsync(path: Path.Combine(path1: schemas, path2: "retired.schema.json"), contents: "retired schema").ConfigureAwait(continueOnCapturedContext: true);
            await File.WriteAllTextAsync(path: Path.Combine(path1: package, path2: "keep.txt"), contents: "unrelated package content").ConfigureAwait(continueOnCapturedContext: true);
            await File.WriteAllTextAsync(path: Path.Combine(path1: package, path2: "contracts", path3: "keep.json"), contents: "{}").ConfigureAwait(continueOnCapturedContext: true);

            var result = await ReleaseTestPaths.Run("dotnet", "msbuild", "eng/configurator/Configurator.Release.proj",
                "-nologo", "-verbosity:quiet", "-t:RefreshConfiguratorSchemas",
                $"-p:ConfiguratorSurface={surface}", "-p:ConfiguratorRid=linux-x64", $"-p:ConfiguratorOutputRoot={outputRoot}").ConfigureAwait(continueOnCapturedContext: true);

            await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
            await Assert.That(currentSchemas).IsNotEmpty();
            await Assert.That(Directory.GetFiles(path: schemas, searchPattern: "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(relativeTo: schemas, path: path)))
                .IsEquivalentTo(currentSchemas.Select(Path.GetFileName));
            foreach (string source in currentSchemas)
            {
                await Assert.That(ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(Path.Combine(path1: schemas, path2: Path.GetFileName(source))).ConfigureAwait(continueOnCapturedContext: true)))
                    .IsEqualTo(ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)));
            }
            await Assert.That(File.Exists(Path.Combine(path1: schemas, path2: "retired.schema.json"))).IsFalse();
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(path1: package, path2: "keep.txt")).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("unrelated package content");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(path1: package, path2: "contracts", path3: "keep.json")).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("{}");
        }
        finally { Directory.Delete(outputRoot, recursive: true); }
    }

    [Test]
    [Arguments("-p:ConfiguratorSurface=unknown")]
    [Arguments("-p:ConfiguratorRid=win7-x64")]
    [Arguments("-p:ConfiguratorRid=win-x86")]
    [Arguments("-p:ConfiguratorRid=osx-arm32")]
    [Arguments("-p:SelfContained=false")]
    [Arguments("-p:PublishTrimmed=true")]
    [Arguments("-p:PublishSingleFile=false")]
    [Arguments("-p:ConfiguratorExecutableName=event-setup")]
    public async Task UnsupportedReleaseContractFailsClosed(string property)
    {
        var result = await ReleaseTestPaths.Run("dotnet", "msbuild", "eng/configurator/Configurator.Release.proj",
            "-nologo", "-verbosity:quiet", "-t:ValidateConfiguratorRelease", property).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
    }

    [Test]
    [Arguments("linux-musl-x64")]
    [Arguments("linux-musl-arm64")]
    [Arguments("osx-x64")]
    public async Task CliRuntimeExpansionDoesNotExpandTerminalAdmission(string rid)
    {
        var result = await ReleaseTestPaths.Run("dotnet", "msbuild", "eng/configurator/Configurator.Release.proj",
            "-nologo", "-verbosity:quiet", "-t:ValidateConfiguratorRelease",
            "-p:ConfiguratorSurface=terminal", $"-p:ConfiguratorRid={rid}").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
    }

    [Test]
    public async Task DesktopCannotClaimUnverifiedRuntime()
    {
        var result = await ReleaseTestPaths.Run("dotnet", "msbuild", "eng/configurator/Configurator.Release.proj",
            "-nologo", "-verbosity:quiet", "-t:ValidateConfiguratorRelease",
            "-p:ConfiguratorSurface=desktop", "-p:ConfiguratorRid=win-x64").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
    }
}
