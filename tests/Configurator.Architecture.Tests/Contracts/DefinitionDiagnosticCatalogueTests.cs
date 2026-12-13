using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Configurator.Architecture.Tests;

internal sealed class DefinitionDiagnosticCatalogueTests
{
    private const string Definitions = "Configurator.Core.Definitions.";
    private const string Catalogue = Definitions + "DefinitionDiagnosticCodes";
    private const string Diagnostic = Definitions + "DefinitionDiagnostic";

    [Test]
    public async Task CoreDefinitionCodeProducersUseTheCatalogue()
    {
        string[] findings = ProductConventionSources.Findings((root, model) =>
            model.Compilation.AssemblyName == "Configurator.Core.ConventionScan" ? FindUnregistered(root, model) : []);

        await Assert.That(findings).IsEmpty().Because($"\n{string.Join('\n', findings)}");
    }

    [Test]
    public async Task GuardRejectsUnregisteredCodeSourcesWithoutBlockingProjections()
    {
        const string source = """
            namespace Configurator.Core.Definitions
            {
                static class DefinitionDiagnosticCodes { public const string Registered = "registered"; }
                class DefinitionException(string code) : Exception(code)
                {
                    public string Code => Message;
                    public static DefinitionException AtLocation(string code, string path) => new(code);
                    public static DefinitionException Factory() => new("factory");
                }
                record DefinitionDiagnostic(string Code, string FieldId);
                static class DefinitionImport
                {
                    static DefinitionDiagnostic ConflictDiagnostic(string path, string code) => new(code, path);
                    static void Validate(bool condition, DefinitionException exception, Action<DefinitionDiagnostic> observer)
                    {
                        _ = DefinitionException.AtLocation(path: "path", code: "location");
                        _ = ConflictDiagnostic("field", condition ? "conflict" : exception.Code);
                        _ = new Authoring.DefinitionAuthoringDiagnostic("authoring");
                        observer(new("callback", "field"));
                        DefinitionDiagnostic[] results = [new("result", "field")];
                        _ = results[0] with { Code = "replacement", FieldId = "other field" };
                        string[] codes = condition ? ["fallback"] : [exception.Code];
                        foreach (string code in codes) observer(new(code, "field"));
                        observer(new(DefinitionDiagnosticCodes.Registered, "field"));
                        observer(new(exception.Code, "field"));
                        _ = new Authoring.DefinitionAuthoringDiagnostic(exception.Code);
                        _ = new ArgumentException("unrelated");
                    }
                }
            }
            namespace Configurator.Core.Definitions.Authoring
            {
                record DefinitionAuthoringDiagnostic(string Code);
            }
            """;

        string[] findings = ProductConventionSources.Canary(source, FindUnregistered);

        await Assert.That(findings.Select(finding => finding[(finding.LastIndexOf(": ", StringComparison.Ordinal) + 2)..]))
            .IsEquivalentTo(["factory", "location", "conflict", "authoring", "callback", "result", "replacement", "fallback"]);
    }

    private static IEnumerable<string> FindUnregistered(SyntaxNode root, SemanticModel model) =>
        root.DescendantNodes()
            .Select(node => CodeArgument(node, model))
            .OfType<ExpressionSyntax>()
            .SelectMany(expression => UnregisteredSources(expression, model))
            .Distinct()
            .Select(expression => ProductConventionSources.At(expression.GetFirstToken(),
                $"register Core definition code in {Catalogue}: {model.GetConstantValue(expression).Value}"));

    private static ExpressionSyntax? CodeArgument(SyntaxNode node, SemanticModel model)
    {
        if (node is AssignmentExpressionSyntax assignment
            && model.GetSymbolInfo(assignment.Left).Symbol is IPropertySymbol { Name: "Code" } property
            && property.ContainingType.ToDisplayString() == Diagnostic)
            return assignment.Right;

        SeparatedSyntaxList<ArgumentSyntax> arguments = node switch
        {
            BaseObjectCreationExpressionSyntax { ArgumentList: { } list } => list.Arguments,
            InvocationExpressionSyntax invocation => invocation.ArgumentList.Arguments,
            ConstructorInitializerSyntax initializer => initializer.ArgumentList.Arguments,
            _ => default
        };
        if (arguments.Count == 0) return null;

        SymbolInfo info = model.GetSymbolInfo(node);
        var method = info.Symbol as IMethodSymbol ?? info.CandidateSymbols.OfType<IMethodSymbol>().FirstOrDefault();
        if (method is null) return null;
        string type = method.ContainingType.ToDisplayString();
        bool isCodeSink = method.MethodKind == MethodKind.Constructor
            ? type is Diagnostic or Definitions + "DefinitionException" or Definitions + "Authoring.DefinitionAuthoringDiagnostic"
            : (type, method.Name) is (Definitions + "DefinitionException", "AtLocation")
                or (Definitions + "DefinitionImport", "ConflictDiagnostic" or "Failed");
        if (!isCodeSink) return null;

        var code = method.Parameters.First(parameter => parameter.Name.Equals("code", StringComparison.OrdinalIgnoreCase));
        return arguments.FirstOrDefault(argument => argument.NameColon?.Name.Identifier.ValueText == code.Name)?.Expression
            ?? (code.Ordinal < arguments.Count && arguments[code.Ordinal].NameColon is null
                ? arguments[code.Ordinal].Expression : null);
    }

    // Trace only value arms and simple local origins, not tests/keys used to select them.
    // Arbitrary computations and provider/exception code relays are not a closed vocabulary.
    private static IEnumerable<ExpressionSyntax> UnregisteredSources(ExpressionSyntax expression, SemanticModel model)
    {
        ISymbol? symbol = model.GetSymbolInfo(expression).Symbol;
        if (symbol is IFieldSymbol { IsConst: true } field && field.ContainingType.ToDisplayString() == Catalogue)
            yield break;

        IEnumerable<ExpressionSyntax>? sources = expression switch
        {
            ParenthesizedExpressionSyntax parenthesized => [parenthesized.Expression],
            ConditionalExpressionSyntax conditional => [conditional.WhenTrue, conditional.WhenFalse],
            SwitchExpressionSyntax choice => choice.Arms.Select(arm => arm.Expression),
            BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.CoalesceExpression) => [binary.Left, binary.Right],
            CollectionExpressionSyntax collection => collection.Elements.OfType<ExpressionElementSyntax>().Select(item => item.Expression),
            ArrayCreationExpressionSyntax { Initializer: { } initializer } => initializer.Expressions,
            ImplicitArrayCreationExpressionSyntax array => array.Initializer.Expressions,
            IdentifierNameSyntax when symbol is ILocalSymbol local => local.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax())
                .SelectMany(declaration => declaration switch
                {
                    VariableDeclaratorSyntax { Initializer.Value: { } value } => new[] { value },
                    ForEachStatementSyntax loop => [loop.Expression],
                    _ => []
                }),
            _ => null
        };
        if (sources is not null)
        {
            foreach (var source in sources.SelectMany(source => UnregisteredSources(source, model)))
                yield return source;
        }
        else if (model.GetConstantValue(expression) is { HasValue: true, Value: string })
        {
            yield return expression;
        }
    }
}
