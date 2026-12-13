using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Configurator.Architecture.Tests;

internal static class ProductConventionSources
{
    private static readonly Lazy<MetadataReference[]> References = new(() =>
        ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")
            ?? throw new InvalidOperationException("Runtime metadata references unavailable."))
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToArray());

    private static readonly Lazy<CSharpCompilation[]> Product = new(ReadProduct);

    internal static string[] ProductOwners() =>
        Product.Value.Select(compilation => compilation.AssemblyName![..^".ConventionScan".Length]).ToArray();

    // A standalone source check, not an evaluated build graph. Generated Razor/XAML
    // bodies, generated SDK inputs and opt-in instrumentation are not scanned.
    private static CSharpCompilation[] ReadProduct()
    {
        string root = ReleaseTestPaths.Root;
        string[] owners = Directory.GetDirectories(path: Path.Combine(path1: root, path2: "src"), searchPattern: "Configurator.*")
            .Where(directory => File.Exists(Path.Combine(path1: directory, path2: $"{Path.GetFileName(directory)}.csproj")))
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (owners.Length == 0)
            throw new InvalidOperationException("No maintained Configurator product projects found.");

        return owners.Select(owner =>
        {
            string[] paths = EnumerateSources(owner).Order(StringComparer.Ordinal).ToArray();
            if (paths.Length == 0)
                throw new InvalidOperationException($"No maintained C# sources found for {Path.GetFileName(owner)}.");

            var trees = paths.Select(path => Parse(source: File.ReadAllText(path), path: Path.GetRelativePath(relativeTo: root, path: path).Replace(oldChar: '\\', newChar: '/')));
            return Compile($"{Path.GetFileName(owner)}.ConventionScan", trees);
        }).ToArray();
    }

    private static IEnumerable<string> EnumerateSources(string directory) =>
        Directory.EnumerateFiles(path: directory, searchPattern: "*.cs").Concat(
            Directory.EnumerateDirectories(directory)
                .Where(child => Path.GetFileName(child) is not ("obj" or "bin"))
                .SelectMany(EnumerateSources));

    internal static string[] Findings(Func<SyntaxNode, SemanticModel, IEnumerable<string>> inspect) =>
        Product.Value.SelectMany(compilation => Inspect(compilation, inspect)).ToArray();

    internal static string[] CoreTestFindings(Func<SyntaxNode, SemanticModel, IEnumerable<string>> inspect)
    {
        string root = ReleaseTestPaths.Root;
        var trees = EnumerateSources(Path.Combine(path1: root, path2: "tests", path3: "Configurator.Core.Tests"))
            .Order(StringComparer.Ordinal)
            .Select(path => Parse(source: File.ReadAllText(path), path: Path.GetRelativePath(relativeTo: root, path: path).Replace(oldChar: '\\', newChar: '/')));
        return Inspect(Compile("CoreTests.ConventionScan", trees), inspect).ToArray();
    }

    internal static string[] Canary(string source, Func<SyntaxNode, SemanticModel, IEnumerable<string>> inspect)
    {
        CSharpCompilation compilation = Compile("ConventionCanary", [Parse(source: source, path: "Canary.cs")], OutputKind.DynamicallyLinkedLibrary);
        string[] errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.ToString()).ToArray();
        if (errors.Length != 0)
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        return Inspect(compilation, inspect).ToArray();
    }

    private static IEnumerable<string> Inspect(CSharpCompilation compilation,
        Func<SyntaxNode, SemanticModel, IEnumerable<string>> inspect) =>
        compilation.SyntaxTrees.Where(tree => tree.FilePath.Length != 0)
            .SelectMany(tree => inspect(tree.GetRoot(), compilation.GetSemanticModel(tree)));

    // Analysis binds BCL and available runtime references without building SDK
    // projects or depending on generated sources. Product binding can be partial.
    private static CSharpCompilation Compile(string name, IEnumerable<SyntaxTree> trees,
        OutputKind outputKind = OutputKind.ConsoleApplication) =>
        CSharpCompilation.Create(name, trees.Prepend(Parse(source: """
            global using System;
            global using System.Collections.Generic;
            global using System.IO;
            global using System.Linq;
            global using System.Net.Http;
            global using System.Threading;
            global using System.Threading.Tasks;
            """, path: string.Empty)), References.Value, new CSharpCompilationOptions(outputKind, allowUnsafe: true));

    private static SyntaxTree Parse(string source, string path) =>
        CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview), path);

    internal static string At(SyntaxToken token, string reason)
    {
        FileLinePositionSpan span = token.GetLocation().GetLineSpan();
        return $"{span.Path}:{span.StartLinePosition.Line + 1}:{span.StartLinePosition.Character + 1}: {reason}";
    }

    internal static bool IsBroadCatch(CatchClauseSyntax clause, SemanticModel model) =>
        clause.Declaration is null ||
        SymbolEqualityComparer.Default.Equals(x: model.GetTypeInfo(clause.Declaration.Type).Type,
            y: model.Compilation.GetTypeByMetadataName("System.Exception"));
}
