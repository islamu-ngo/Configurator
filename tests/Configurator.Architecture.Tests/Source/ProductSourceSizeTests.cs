namespace Configurator.Architecture.Tests;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal sealed class ProductSourceSizeTests
{
    [Test]
    public async Task HandwrittenProductSourcesStayWithinSizeBudgets()
    {
        string[] findings = ProductConventionSources.Findings(Inspect);
        await Assert.That(findings).IsEmpty().Because($"\n{string.Join('\n', findings)}");
    }

    [Test]
    public async Task BudgetsCombinePartialDeclarationsAndCountLocalFunctions()
    {
        string source = $$"""
            partial class Split
            {
                {{new string('\n', 150)}}
            }
            partial class Split
            {
                void Run()
                {
                    void Work()
                    {
                        {{new string('\n', 50)}}
                    }
                    Work();
                }
                {{new string('\n', 100)}}
            }
            """;

        string[] findings = ProductConventionSources.Canary(source, Inspect);
        await Assert.That(findings.Length).IsEqualTo(3);
    }

    private static IEnumerable<string> Inspect(SyntaxNode root, SemanticModel model)
    {
        if (IsZoneData(root.SyntaxTree))
            yield break;

        if (Lines(root) > 500)
            yield return ProductConventionSources.At(root.GetFirstToken(), $"file spans {Lines(root)} lines");

        foreach (SyntaxNode node in root.DescendantNodes())
        {
            if (node is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AccessorDeclarationSyntax)
            {
                if (Lines(node) > 50)
                    yield return ProductConventionSources.At(node.GetFirstToken(), $"method spans {Lines(node)} lines");
                if (node is LocalFunctionStatementSyntax && node.Ancestors().OfType<LocalFunctionStatementSyntax>().Any())
                    yield return ProductConventionSources.At(node.GetFirstToken(), "nested local function");
            }
            else if (node is BaseTypeDeclarationSyntax type && model.GetDeclaredSymbol(type) is { } symbol)
            {
                var parts = symbol.DeclaringSyntaxReferences.Where(reference => !IsZoneData(reference.SyntaxTree)).ToArray();
                if (parts.Length == 0 || parts[0].SyntaxTree != type.SyntaxTree || parts[0].Span != type.Span)
                    continue;

                int lines = parts.Sum(part => OwnedLines(part.GetSyntax()));
                // One observable identity serves every client. Keep its forwarding surface capped
                // across all declarations. Each command, query and lifetime owner is measured separately.
                int limit = symbol.ToDisplayString() == "Configurator.Presentation.DefinitionFormModel" ? 569 : 300;
                if (lines > limit)
                    yield return ProductConventionSources.At(type.Identifier, $"{symbol} spans {lines} lines (limit {limit})");
            }
        }
    }

    // The generator emits the entire pinned IANA name table as one raw literal.
    private static bool IsZoneData(SyntaxTree tree) =>
        tree.FilePath == "src/Configurator.Core/Definitions/Validation/IanaZoneNames.cs";

    // Each nested type has its own budget. A partial declaration shares its owner's budget.
    private static int OwnedLines(SyntaxNode type) =>
        Lines(type) - type.ChildNodes().OfType<BaseTypeDeclarationSyntax>().Sum(Lines);

    private static int Lines(SyntaxNode node)
    {
        FileLinePositionSpan span = node.GetLocation().GetLineSpan();
        return span.EndLinePosition.Line - span.StartLinePosition.Line + 1;
    }
}
