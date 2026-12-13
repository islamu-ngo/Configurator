using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Configurator.CodeStyle.Analyzers.Tests;

internal sealed class RoslynTestDocument : IDisposable
{
    private static readonly ImmutableArray<MetadataReference> FrameworkReferences =
        [.. Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "compiler-fixture-refs"), "*.dll")
            .Order(StringComparer.Ordinal)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))];

    private readonly AdhocWorkspace workspace = new();

    public RoslynTestDocument(
        string source, string fileName = "Fixture.cs", string? analyzerConfig = null, string assemblyName = "Fixture")
    {
        var project = workspace.AddProject(ProjectInfo.Create(
            ProjectId.CreateNewId(),
            VersionStamp.Create(),
            assemblyName,
            assemblyName,
            LanguageNames.CSharp,
            parseOptions: new CSharpParseOptions(LanguageVersion.CSharp13),
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
            metadataReferences: FrameworkReferences));
        Document = workspace.AddDocument(DocumentInfo.Create(
            DocumentId.CreateNewId(project.Id),
            fileName,
            loader: TextLoader.From(TextAndVersion.Create(SourceText.From(source), VersionStamp.Create())),
            filePath: Path.Combine(Path.GetTempPath(), "ConfiguratorRoslynFixture", fileName)));

        if (analyzerConfig is not null)
        {
            var config = Document.Project.AddAnalyzerConfigDocument(
                ".globalconfig",
                SourceText.From(analyzerConfig),
                filePath: Path.Combine(Path.GetTempPath(), "ConfiguratorRoslynFixture", ".globalconfig"));
            Document = config.Project.GetDocument(Document.Id)
                ?? throw new InvalidOperationException("The configured project lost its fixture document.");
        }
    }

    public Document Document { get; }

    public async Task<Compilation> GetCompilationAsync(CancellationToken cancellationToken = default) =>
        await Document.Project.GetCompilationAsync(cancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException("The C# workspace did not produce a compilation.");

    public async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(
        DiagnosticAnalyzer analyzer, CancellationToken cancellationToken = default)
    {
        var compilation = await GetCompilationAsync(cancellationToken).ConfigureAwait(false);
        return await compilation.WithAnalyzers([analyzer], Document.Project.AnalyzerOptions)
            .GetAnalyzerDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ImmutableArray<CodeAction>> CollectFixesAsync(
        CodeFixProvider provider, Diagnostic diagnostic, CancellationToken cancellationToken = default)
    {
        var actions = ImmutableArray.CreateBuilder<CodeAction>();
        await provider.RegisterCodeFixesAsync(new CodeFixContext(
            Document, diagnostic, (action, _) => actions.Add(action), cancellationToken)).ConfigureAwait(false);
        return actions.ToImmutable();
    }

    public void Dispose() => workspace.Dispose();
}
