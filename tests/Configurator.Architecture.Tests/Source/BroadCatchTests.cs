using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Configurator.Architecture.Tests;

internal sealed class BroadCatchTests
{
    private const string ContainmentMarker = "// Containment reason:";

    [Test]
    public async Task MaintainedProductDocumentsEveryBroadCatch()
    {
        string[] findings = ProductConventionSources.Findings(FindUndocumentedCatches);

        await Assert.That(findings).IsEmpty().Because($"\n{string.Join('\n', findings)}");
    }

    [Test]
    public async Task BroadCatchesRequireTheirOwnNonemptyReasonEvenWhenFiltered()
    {
        const string source = """
            using BaseError = global::System.Exception;
            class Samples
            {
                sealed class Exception : BaseError { }
                void Contain()
                {
                    try { throw new Exception(); } catch (Exception) { }
                    try { throw new Exception(); } catch (BaseError) when (Environment.ExitCode == 0) { }
                    try { throw new Exception(); } catch { }
                    try { throw new Exception(); } catch (global::System.Exception)
                    {
                        // Containment reason: translate a callback failure at the host boundary.
                    }
                    try { throw new IOException(); } catch (global::System.Exception)
                    {
                        // Containment reason:
                    }
                    try { throw new IOException(); } catch
                    {
                        Console.WriteLine("// Containment reason: not a comment");
                        // Containment reason: too late; the handler has already begun.
                    }
                }
            }
            """;

        string[] findings = ProductConventionSources.Canary(source, FindUndocumentedCatches);

        await Assert.That(findings).IsEquivalentTo([
            "Canary.cs:8:40: broad catch requires a nonempty '// Containment reason:' comment at the start of its body",
            "Canary.cs:9:40: broad catch requires a nonempty '// Containment reason:' comment at the start of its body",
            "Canary.cs:14:42: broad catch requires a nonempty '// Containment reason:' comment at the start of its body",
            "Canary.cs:18:42: broad catch requires a nonempty '// Containment reason:' comment at the start of its body"
        ]);
    }

    private static IEnumerable<string> FindUndocumentedCatches(SyntaxNode root, SemanticModel model) =>
        root.DescendantNodes().OfType<CatchClauseSyntax>()
            .Where(clause => ProductConventionSources.IsBroadCatch(clause, model) && !HasContainmentReason(clause))
            .Select(clause => ProductConventionSources.At(clause.CatchKeyword,
                $"broad catch requires a nonempty '{ContainmentMarker}' comment at the start of its body"));

    private static bool HasContainmentReason(CatchClauseSyntax clause)
    {
        SyntaxToken brace = clause.Block.OpenBraceToken;
        var firstTrivia = brace.TrailingTrivia.Concat(brace.GetNextToken().LeadingTrivia)
            .FirstOrDefault(trivia => !trivia.IsKind(SyntaxKind.WhitespaceTrivia) && !trivia.IsKind(SyntaxKind.EndOfLineTrivia));
        string comment = firstTrivia.ToString();
        return firstTrivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
            && comment.StartsWith(ContainmentMarker, StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(comment[ContainmentMarker.Length..]);
    }
}
