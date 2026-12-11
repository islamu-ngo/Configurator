using System.Collections.Immutable;
using Configurator.CodeStyle.CodeFixes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Configurator.CodeStyle.Analyzers.Tests;

internal static class SemanticRuleSpec
{
    public static async Task<ImmutableArray<Diagnostic>> FindDiagnostics(RoslynTestDocument fixture, string id)
    {
        // A compiler failure must fail the test before a missing analyzer diagnostic can count as red.
        await ExpectCompiles(fixture.Document).ConfigureAwait(continueOnCapturedContext: false);
        var diagnostics = await fixture.AnalyzeAsync(new ConfiguratorCodeStyleAnalyzer())
            .ConfigureAwait(continueOnCapturedContext: false);
        await Assert.That(diagnostics.Where(diagnostic => diagnostic.Id == "AD0001")).IsEmpty();
        return [.. diagnostics.Where(diagnostic => diagnostic.Id == id)];
    }

    public static async Task<Diagnostic[]> CompilerErrors(Document document)
    {
        var compilation = await document.Project.GetCompilationAsync().ConfigureAwait(continueOnCapturedContext: false)
            ?? throw new InvalidOperationException("The fixture has no compilation.");
        return compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
    }

    public static async Task ExpectCompiles(Document document) =>
        await Assert.That(await CompilerErrors(document).ConfigureAwait(continueOnCapturedContext: false)).IsEmpty();

    public static async Task<SyntaxNode> Root(Document document) =>
        await document.GetSyntaxRootAsync().ConfigureAwait(continueOnCapturedContext: false)
        ?? throw new InvalidOperationException("The fixture has no syntax root.");

    public static async Task<ExpressionSyntax> ProbeCall(Document document) =>
        (await Root(document).ConfigureAwait(continueOnCapturedContext: false)).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "Probe").ExpressionBody?.Expression
        ?? throw new InvalidOperationException("Probe must have an expression body containing the call.");

    public static async Task ExpectReportOn(ImmutableArray<Diagnostic> diagnostics, SyntaxNode target, string id) =>
        await Assert.That(diagnostics.Any(diagnostic =>
                diagnostic.Location.SourceTree == target.SyntaxTree &&
                target.Span.IntersectsWith(diagnostic.Location.SourceSpan)))
            .IsTrue().Because($"{id} must report on the subject in this independently compiled fixture");

    public static async Task ExpectNoFix(RoslynTestDocument fixture, ImmutableArray<Diagnostic> diagnostics)
    {
        var provider = new ConfiguratorCodeStyleCodeFixProvider();
        foreach (var diagnostic in diagnostics)
        {
            await Assert.That(await fixture.CollectFixesAsync(provider, diagnostic)
                .ConfigureAwait(continueOnCapturedContext: false)).IsEmpty();
        }
    }

    public static async Task ExpectPreservingFix(string id, string source, string expectedNames)
    {
        using var fixture = new RoslynTestDocument(source);
        var diagnostics = await FindDiagnostics(fixture, id).ConfigureAwait(continueOnCapturedContext: false);
        var originalCall = await ProbeCall(fixture.Document).ConfigureAwait(continueOnCapturedContext: false);
        await ExpectReportOn(diagnostics, originalCall, id).ConfigureAwait(continueOnCapturedContext: false);

        var provider = new ConfiguratorCodeStyleCodeFixProvider();
        await Assert.That(provider.FixableDiagnosticIds).Contains(id);
        var actions = new List<CodeAction>();
        foreach (var diagnostic in diagnostics)
        {
            actions.AddRange(await fixture.CollectFixesAsync(provider, diagnostic).ConfigureAwait(continueOnCapturedContext: false));
        }

        await Assert.That(actions).IsNotEmpty().Because($"{id} must offer a names-only fix");
        var originalBinding = await BindProbe(fixture.Document).ConfigureAwait(continueOnCapturedContext: false);
        var originalArguments = Arguments(originalCall);
        foreach (var action in actions)
        {
            var operations = await action.GetOperationsAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: false);
            var changed = operations.OfType<ApplyChangesOperation>().Single().ChangedSolution.GetDocument(fixture.Document.Id)
                ?? throw new InvalidOperationException("The code fix removed the fixture instead of editing the call.");
            await ExpectCompiles(changed).ConfigureAwait(continueOnCapturedContext: false);
            await Assert.That(await BindProbe(changed).ConfigureAwait(continueOnCapturedContext: false)).IsEqualTo(originalBinding);

            var arguments = Arguments(await ProbeCall(changed).ConfigureAwait(continueOnCapturedContext: false));
            await Assert.That(arguments.Count).IsEqualTo(originalArguments.Count);
            await Assert.That(string.Join("|", arguments.Select(argument => argument.NameColon?.Name.Identifier.ValueText)))
                .IsEqualTo(expectedNames);
            await Assert.That(originalArguments.Select(argument => argument.Expression)
                .Zip(arguments.Select(argument => argument.Expression),
                    (before, after) => SyntaxFactory.AreEquivalent(before, after))
                .All(equivalent => equivalent)).IsTrue().Because("the fix must preserve each expression in source evaluation order");
        }
    }

    public static async Task<(string Target, string ParameterOrdinals)> BindProbe(Document document)
    {
        var call = await ProbeCall(document).ConfigureAwait(continueOnCapturedContext: false);
        var model = await document.GetSemanticModelAsync().ConfigureAwait(continueOnCapturedContext: false)
            ?? throw new InvalidOperationException("The fixture has no semantic model.");
        var (symbol, arguments) = model.GetOperation(call) switch
        {
            IInvocationOperation invocation => (invocation.TargetMethod, invocation.Arguments),
            IObjectCreationOperation creation => (creation.Constructor, creation.Arguments),
            _ => throw new InvalidOperationException("Probe does not bind to a call or object creation.")
        };
        var target = symbol?.GetDocumentationCommentId()
            ?? throw new InvalidOperationException("The bound target has no declaration ID.");
        return (target, string.Join("|", arguments.Select(argument => argument.Parameter?.Ordinal)));
    }

    private static SeparatedSyntaxList<ArgumentSyntax> Arguments(ExpressionSyntax call) => call switch
    {
        InvocationExpressionSyntax invocation => invocation.ArgumentList.Arguments,
        ImplicitObjectCreationExpressionSyntax creation => creation.ArgumentList.Arguments,
        _ => throw new InvalidOperationException("This fixture must use a call or target-typed creation.")
    };
}
