using System.Text.Json;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Configurator.Architecture.Tests;

[NotInParallel]
internal sealed class DependencyNoticeTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SupplementalReviewRejectsMissingVersionAndDifferentPackageHash(bool matchingVersion)
    {
        string root = Path.Combine(path1: Path.GetTempPath(), path2: $"configurator-notices-{Guid.NewGuid():N}");
        string cache = Path.Combine(path1: root, path2: "cache");
        string package = Path.Combine(path1: cache, path2: "fixture.package/1.0.0");
        string review = Path.Combine(path1: root, path2: "eng/configurator/dependency-notices/fixture.package",
            path3: matchingVersion ? "1.0.0" : "2.0.0");
        Directory.CreateDirectory(package);
        Directory.CreateDirectory(review);
        try
        {
            await File.WriteAllTextAsync(path: Path.Combine(path1: root, path2: "Configurator.slnx"), contents: "<Solution />").ConfigureAwait(continueOnCapturedContext: true);
            string project = Path.Combine(path1: root, path2: "Fixture.csproj");
            await File.WriteAllTextAsync(path: project,
                contents: """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>""").ConfigureAwait(continueOnCapturedContext: true);
            await File.WriteAllTextAsync(path: Path.Combine(path1: package, path2: "fixture.package.nuspec"),
                contents: "<package><metadata><id>Fixture.Package</id><version>1.0.0</version></metadata></package>").ConfigureAwait(continueOnCapturedContext: true);
            string restoredHash = Convert.ToBase64String(new byte[64]);
            await File.WriteAllTextAsync(path: Path.Combine(path1: package, path2: ".nupkg.metadata"),
                contents: JsonSerializer.Serialize(new { contentHash = restoredHash })).ConfigureAwait(continueOnCapturedContext: true);
            string reviewedHash = matchingVersion
                ? Convert.ToBase64String(Enumerable.Repeat((byte)1, 64).ToArray()) : restoredHash;
            await File.WriteAllTextAsync(path: Path.Combine(path1: review, path2: "manifest.json"),
                contents: JsonSerializer.Serialize(new { contentHash = reviewedHash })).ConfigureAwait(continueOnCapturedContext: true);
            await File.WriteAllTextAsync(path: Path.Combine(path1: review, path2: "NOTICE"), contents: "Synthetic component notice.").ConfigureAwait(continueOnCapturedContext: true);
            string assets = Path.Combine(path1: root, path2: "project.assets.json");
            await File.WriteAllTextAsync(path: assets, contents: JsonSerializer.Serialize(new
            {
                packageFolders = new Dictionary<string, object> { [cache] = new { } },
                libraries = new Dictionary<string, object>
                {
                    ["Fixture.Package/1.0.0"] = new
                    {
                        type = "package",
                        path = "fixture.package/1.0.0",
                        sha512 = restoredHash,
                        files = Array.Empty<string>()
                    }
                }
            })).ConfigureAwait(continueOnCapturedContext: true);
            string output = Path.Combine(path1: root, path2: "output");
            var rejected = await ReleaseTestPaths.Run("dotnet", "run", ".ci/scripts/write-dependency-notices.cs", "--",
                assets, output, project, "linux-x64").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(rejected.ExitCode).IsEqualTo(65).Because(rejected.Output);
            await Assert.That(File.Exists(Path.Combine(path1: output, path2: "fixture.package/1.0.0/supplemental/NOTICE"))).IsFalse();
            await Assert.That(File.Exists(Path.Combine(path1: output, path2: "packages.json"))).IsFalse();
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
