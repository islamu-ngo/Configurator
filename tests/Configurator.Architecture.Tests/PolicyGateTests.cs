using System.Text.Json;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Configurator.Architecture.Tests;

[NotInParallel]
internal sealed class PolicyGateTests
{
    [Test]
    public async Task SafeEvidenceRejectsContradictionsAndRetrievesCopiedArchives()
    {
        var result = await ReleaseTestPaths.Run("dotnet", "run",
            ".ci/scripts/prepare-test-evidence.cs", "-p:PublishAot=false", "--", "--self-test").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        var schema = await ReleaseTestPaths.Run("dotnet", "run",
            ".ci/scripts/prepare-test-evidence.cs", "-p:PublishAot=false", "--", "--schema-check").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(schema.ExitCode).IsEqualTo(0).Because(schema.Output);
    }

    [Test]
    public async Task DependencyGateRejectsCopyleftUnreviewedAndMissingMetadata()
    {
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: $"configurator-license-{Guid.NewGuid():N}");
        string cache = Path.Combine(path1: directory, path2: "cache");
        string metadata = Path.Combine(path1: cache, path2: "fixture.package/1.0.0/fixture.package.nuspec");
        foreach (string child in new[] { "src", "tests", "eng", ".ci/policy", "cache/fixture.package/1.0.0" })
            Directory.CreateDirectory(Path.Combine(path1: directory, path2: child));
        try
        {
            File.Copy(sourceFileName: Path.Combine(path1: ReleaseTestPaths.Root, path2: ".ci/policy/dependency-licenses.json"),
                destFileName: Path.Combine(path1: directory, path2: ".ci/policy/dependency-licenses.json"));
            await File.WriteAllTextAsync(path: Path.Combine(path1: directory, path2: "src/packages.lock.json"),
                contents: """{"version":2,"dependencies":{"net10.0":{"Fixture.Package":{"type":"Direct","resolved":"1.0.0"}}}}""").ConfigureAwait(continueOnCapturedContext: true);
            foreach ((string expression, int exitCode) in new[]
            {
                ("GPL-3.0-only", 1), ("LicenseRef-Proprietary", 1), ("MIT", 0)
            })
            {
                await File.WriteAllTextAsync(path: metadata,
                    contents: $"<package><metadata><license type=\"expression\">{expression}</license></metadata></package>").ConfigureAwait(continueOnCapturedContext: true);
                var result = await ReleaseTestPaths.Run("dotnet", "run",
                    ".ci/scripts/validate-dependency-license-policy.cs", "--", directory, cache).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(result.ExitCode).IsEqualTo(exitCode).Because(result.Output);
            }
            File.Delete(metadata);
            var missing = await ReleaseTestPaths.Run("dotnet", "run",
                ".ci/scripts/validate-dependency-license-policy.cs", "--", directory, cache).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(missing.ExitCode).IsEqualTo(1).Because(missing.Output);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    public async Task NugetAuditRejectsVulnerabilitiesAndEmptyReports()
    {
        string path = Path.Combine(path1: Path.GetTempPath(), path2: $"configurator-audit-{Guid.NewGuid():N}.json");
        try
        {
            foreach (string report in new[]
            {
                """{"version":1,"projects":[{"path":"sample.csproj","frameworks":[{"framework":"net10.0","transitivePackages":[{"id":"unsafe","vulnerabilities":[{"severity":"High","advisoryUrl":"https://example.invalid/advisory"}]}]}]}]}""",
                """{"version":1,"projects":[]}""",
                """{"version":1,"projects":[{}]}""",
                """{"version":1,"projects":[{"path":"sample.csproj","frameworks":[{"framework":"net10.0"}]}],"problems":[{"severity":"warning","message":"audit-source-unavailable"}]}"""
            })
            {
                await File.WriteAllTextAsync(path: path, contents: report).ConfigureAwait(continueOnCapturedContext: true);
                var rejected = await ReleaseTestPaths.Run("dotnet", "run", ".ci/scripts/validate-nuget-vulnerabilities.cs", "--", path).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(rejected.ExitCode).IsEqualTo(1).Because(rejected.Output);
            }
            foreach (string report in new[]
            {
                """{"version":1,"projects":[{"path":"sample.csproj","frameworks":[{"framework":"net10.0","topLevelPackages":[]}]}]}""",
                """{"version":1,"projects":[{"path":"sample.csproj"}]}"""
            })
            {
                await File.WriteAllTextAsync(path: path, contents: report).ConfigureAwait(continueOnCapturedContext: true);
                var accepted = await ReleaseTestPaths.Run("dotnet", "run", ".ci/scripts/validate-nuget-vulnerabilities.cs", "--", path).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(accepted.ExitCode).IsEqualTo(0).Because(accepted.Output);
            }
        }
        finally { File.Delete(path); }
    }

    [Test]
    public async Task ActionGateRejectsInlineUnpinnedUses()
    {
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: $"configurator-action-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(path1: directory, path2: "gate.yml");
            await File.WriteAllTextAsync(path: path, contents: "steps:\n  - uses: actions/checkout@v7\n").ConfigureAwait(continueOnCapturedContext: true);
            var rejected = await ReleaseTestPaths.Run("dotnet", "run", ".ci/scripts/validate-action-pins.cs", "--", directory).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(rejected.ExitCode).IsEqualTo(1).Because(rejected.Output);
            await File.WriteAllTextAsync(path: path, contents: "steps:\n  - uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1\n").ConfigureAwait(continueOnCapturedContext: true);
            var accepted = await ReleaseTestPaths.Run("dotnet", "run", ".ci/scripts/validate-action-pins.cs", "--", directory).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(accepted.ExitCode).IsEqualTo(0).Because(accepted.Output);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    public async Task ChecksumsCoverActualBytesAndRejectLinkedInputs()
    {
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: $"configurator-checksum-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            string input = Path.Combine(path1: directory, path2: "package.json");
            byte[] content = JsonSerializer.SerializeToUtf8Bytes(new { version = 1 });
            await File.WriteAllBytesAsync(input, content).ConfigureAwait(continueOnCapturedContext: true);
            string output = Path.Combine(path1: directory, path2: "checksums.sha256");
            var result = await ReleaseTestPaths.Run("dotnet", "run", ".ci/scripts/write-artifact-checksums.cs", "--", directory, output).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
            await Assert.That(await File.ReadAllTextAsync(output).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(ReleaseTestPaths.Hash(content) + "  package.json\n");
            File.CreateSymbolicLink(path: Path.Combine(path1: directory, path2: "alias.json"), pathToTarget: input);
            var linked = await ReleaseTestPaths.Run("dotnet", "run", ".ci/scripts/write-artifact-checksums.cs", "--", directory, output).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(linked.ExitCode).IsNotEqualTo(0);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
