using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Configurator.Architecture.Tests;

internal sealed class PublicSurfaceTests
{
    private const string Generator = "eng/configurator/GeneratePublicApiInventory.cs";

    [Test]
    public async Task ReleasePublicTypesMatchReviewedOwnerInventoriesWithinCombinedBudget()
    {
        var result = await ReleaseTestPaths.Run("dotnet", "run", "--file", Generator, "--", "--check").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
    }

    [Test]
    public async Task InventoryUsesPublicEnclosingChainsAndRejectsMissingOrStaleInputs()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("configurator-public-api-");
        try
        {
            string root = temp.FullName;
            await File.WriteAllTextAsync(path: Path.Combine(path1: root, path2: "Configurator.slnx"), contents: "<Solution />").ConfigureAwait(continueOnCapturedContext: true);
            File.Copy(sourceFileName: Path.Combine(path1: ReleaseTestPaths.Root, path2: "global.json"), destFileName: Path.Combine(path1: root, path2: "global.json"));
            EmitOwner(root: root, name: "Configurator.Core", source: """
                namespace Canary;

                public class Zebra;
                internal class InternalOwner
                {
                    public class Hidden;
                }

                public class Alpha<T>
                {
                    private class PrivateOwner
                    {
                        public class Hidden;
                    }

                    public class Nested
                    {
                        public class Leaf;
                    }
                }
                """);
            EmitOwner(root: root, name: "Configurator.Presentation", source: "namespace Canary; public class Presenter;");
            EmitOwner(root: root, name: "Configurator.Artifacts", source: "namespace Canary; public class Artifact;");
            string catalog = EmitOwner(root: root, name: "Configurator.Catalog.Embedded", source: "namespace Canary; public class Provider;");
            string log = Path.Combine(path1: root, path2: "src", path3: "Configurator.Core", path4: "PublicAPI.Unshipped.txt");

            var written = await RunInventory(root: root, mode: "--write").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(written.ExitCode).IsEqualTo(0).Because(written.Output + written.StandardError);
            string catalogLog = Path.Combine(path1: root, path2: "src", path3: "Configurator.Catalog.Embedded", path4: "PublicAPI.Unshipped.txt");
            await Assert.That(await File.ReadAllTextAsync(catalogLog).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("Canary.Provider\n");
            await Assert.That(await File.ReadAllTextAsync(log).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(
                "Canary.Alpha`1\nCanary.Alpha`1+Nested\nCanary.Alpha`1+Nested+Leaf\nCanary.Zebra\n");

            var checkedInventory = await RunInventory(root: root, mode: "--check").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(checkedInventory.ExitCode).IsEqualTo(0)
                .Because(checkedInventory.Output + checkedInventory.StandardError);

            // Same number of lines, different types: a budget/count-only check would pass.
            await File.WriteAllTextAsync(path: log, contents: (await File.ReadAllTextAsync(log).ConfigureAwait(continueOnCapturedContext: true)).Replace(oldValue: "Canary.Zebra", newValue: "Canary.Zulu", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
            var stale = await RunInventory(root: root, mode: "--check").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(stale.ExitCode).IsEqualTo(1).Because(stale.Output + stale.StandardError);
            await Assert.That(stale.StandardError).Contains("Stale public-type inventory");

            File.Delete(log);
            var missingLog = await RunInventory(root: root, mode: "--check").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(missingLog.ExitCode).IsEqualTo(1).Because(missingLog.Output + missingLog.StandardError);
            await Assert.That(missingLog.StandardError).Contains("Cannot read public-type inventory");

            File.Delete(catalog);
            var missingAssembly = await RunInventory(root: root, mode: "--write").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(missingAssembly.ExitCode).IsEqualTo(1)
                .Because(missingAssembly.Output + missingAssembly.StandardError);
            await Assert.That(missingAssembly.StandardError).Contains("Cannot read the expected Release assembly");
            await Assert.That(File.Exists(log)).IsFalse();
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static Task<(int ExitCode, string Output, string StandardError)> RunInventory(string root, string mode) =>
        ReleaseTestPaths.RunInDirectory(workingDirectory: root, executable: "dotnet", "run", "--file",
            Path.Combine(path1: ReleaseTestPaths.Root, path2: Generator), "--", mode);

    private static string EmitOwner(string root, string name, string source)
    {
        string directory = Path.Combine(root, "src", name, "bin", "Release", "net10.0");
        Directory.CreateDirectory(directory);
        string assembly = Path.Combine(path1: directory, path2: name + ".dll");
        var compilation = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        var result = compilation.Emit(assembly);
        if (!result.Success)
            throw new InvalidOperationException(string.Join(Environment.NewLine, result.Diagnostics));
        return assembly;
    }
}
