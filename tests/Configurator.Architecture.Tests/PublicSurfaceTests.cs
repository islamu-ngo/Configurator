using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Configurator.Architecture.Tests;

public sealed class PublicSurfaceTests
{
    private const string Generator = "eng/configurator/GeneratePublicApiInventory.cs";

    [Test]
    public async Task ReleasePublicTypesMatchReviewedOwnerInventoriesWithinCombinedBudget()
    {
        var result = await ReleaseTestPaths.Run("dotnet", "run", "--file", Generator, "--", "--check");
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
    }

    [Test]
    public async Task InventoryUsesPublicEnclosingChainsAndRejectsMissingOrStaleInputs()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("configurator-public-api-");
        try
        {
            string root = temp.FullName;
            File.WriteAllText(Path.Combine(root, "Configurator.slnx"), "<Solution />");
            File.Copy(Path.Combine(ReleaseTestPaths.Root, "global.json"), Path.Combine(root, "global.json"));
            EmitOwner(root, "Configurator.Core", """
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
            EmitOwner(root, "Configurator.Presentation", "namespace Canary; public class Presenter;");
            string artifacts = EmitOwner(root, "Configurator.Artifacts", "namespace Canary; public class Artifact;");
            string log = Path.Combine(root, "src", "Configurator.Core", "PublicAPI.Unshipped.txt");

            var written = await RunInventory(root, "--write");
            await Assert.That(written.ExitCode).IsEqualTo(0).Because(written.Output + written.StandardError);
            await Assert.That(File.ReadAllText(log)).IsEqualTo(
                "Canary.Alpha`1\nCanary.Alpha`1+Nested\nCanary.Alpha`1+Nested+Leaf\nCanary.Zebra\n");

            var checkedInventory = await RunInventory(root, "--check");
            await Assert.That(checkedInventory.ExitCode).IsEqualTo(0)
                .Because(checkedInventory.Output + checkedInventory.StandardError);

            // Same number of lines, different types: a budget/count-only check would pass.
            File.WriteAllText(log, File.ReadAllText(log).Replace("Canary.Zebra", "Canary.Zulu", StringComparison.Ordinal));
            var stale = await RunInventory(root, "--check");
            await Assert.That(stale.ExitCode).IsEqualTo(1).Because(stale.Output + stale.StandardError);
            await Assert.That(stale.StandardError).Contains("Stale public-type inventory");

            File.Delete(log);
            var missingLog = await RunInventory(root, "--check");
            await Assert.That(missingLog.ExitCode).IsEqualTo(1).Because(missingLog.Output + missingLog.StandardError);
            await Assert.That(missingLog.StandardError).Contains("Cannot read public-type inventory");

            File.Delete(artifacts);
            var missingAssembly = await RunInventory(root, "--write");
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
        ReleaseTestPaths.RunInDirectory(root, "dotnet", "run", "--file",
            Path.Combine(ReleaseTestPaths.Root, Generator), "--", mode);

    private static string EmitOwner(string root, string name, string source)
    {
        string directory = Path.Combine(root, "src", name, "bin", "Release", "net10.0");
        Directory.CreateDirectory(directory);
        string assembly = Path.Combine(directory, name + ".dll");
        var compilation = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        var result = compilation.Emit(assembly);
        if (!result.Success)
            throw new InvalidOperationException(string.Join(Environment.NewLine, result.Diagnostics));
        return assembly;
    }
}
