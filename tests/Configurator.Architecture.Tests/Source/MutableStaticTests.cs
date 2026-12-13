using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Configurator.Architecture.Tests;

internal sealed class MutableStaticTests
{
    private static readonly Dictionary<string, string> ApprovedFields = new(StringComparer.Ordinal)
    {
        ["Configurator.Browser.Interop.Workers.ProfileWorkerAdmission._admittedOperation"] =
            "One admission permit spans Browser clients until the active worker operation physically releases it.",
        ["Configurator.Browser.Worker.Profiles.BrowserProfileContainerCodec._active"] =
            "One permit in the worker protects the shared crypto adapter and its cleanup across codecs.",
        ["Configurator.Presentation.DefinitionFieldState.s_nextVersion"] =
            "Render-state versions remain monotonic across restored fields and independent editing-state instances."
    };

    [Test]
    public async Task MaintainedProductHasNoMutableStaticFields()
    {
        string[] findings = ProductConventionSources.Findings(FindMutableFields);

        await Assert.That(findings).IsEmpty().Because($"\n{string.Join('\n', findings)}");
    }

    [Test]
    public async Task StaticFieldsReportEveryWritableDeclaratorButNotConstantsOrReadonlyFields()
    {
        const string source = """
            class Samples
            {
                static int Counter, Other;
                [ThreadStatic] static int PerThread;
                static readonly int SharedConstant = 42;
                const int Limit = 42;
                int instance;
                static int Computed => 42;
                static int Value { get; set; }
                static int ReadOnly { get; } = 42;
            }
            """;

        string[] findings = ProductConventionSources.Canary(source, FindMutableFields);

        await Assert.That(findings).IsEquivalentTo([
            "Canary.cs:3:16: mutable static field 'Counter'",
            "Canary.cs:3:25: mutable static field 'Other'",
            "Canary.cs:4:31: mutable static field 'PerThread'",
            "Canary.cs:9:16: mutable static auto-property 'Value'"
        ]);
    }

    private static IEnumerable<string> FindMutableFields(SyntaxNode root, SemanticModel model) =>
        root.DescendantNodes().OfType<MemberDeclarationSyntax>().SelectMany(member => member switch
        {
            FieldDeclarationSyntax field when field.Modifiers.Any(SyntaxKind.StaticKeyword)
                && !field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword) && !field.Modifiers.Any(SyntaxKind.ConstKeyword) =>
                field.Declaration.Variables.Where(variable => !IsApproved(variable, model)).Select(variable =>
                    ProductConventionSources.At(variable.Identifier, $"mutable static field '{variable.Identifier.ValueText}'")),
            EventFieldDeclarationSyntax field when field.Modifiers.Any(SyntaxKind.StaticKeyword)
                && field.Parent is not InterfaceDeclarationSyntax && !field.Modifiers.Any(SyntaxKind.ExternKeyword) =>
                field.Declaration.Variables.Select(variable =>
                    ProductConventionSources.At(variable.Identifier, $"mutable static field-like event '{variable.Identifier.ValueText}'")),
            PropertyDeclarationSyntax property when property.Modifiers.Any(SyntaxKind.StaticKeyword)
                && !property.Modifiers.Any(SyntaxKind.AbstractKeyword) && !property.Modifiers.Any(SyntaxKind.ExternKeyword)
                && property.AccessorList is { } accessors && accessors.Accessors.All(IsAutoAccessor)
                && accessors.Accessors.Any(accessor => accessor.IsKind(SyntaxKind.SetAccessorDeclaration)) =>
                [ProductConventionSources.At(property.Identifier, $"mutable static auto-property '{property.Identifier.ValueText}'")],
            _ => []
        });

    private static bool IsApproved(VariableDeclaratorSyntax variable, SemanticModel model)
    {
        if (model.GetDeclaredSymbol(variable) is not IFieldSymbol field)
            return false;
        string identity = $"{field.ContainingType.ToDisplayString()}.{field.Name}";
        return ApprovedFields.ContainsKey(identity);
    }

    private static bool IsAutoAccessor(AccessorDeclarationSyntax accessor) =>
        accessor.Body is null && accessor.ExpressionBody is null;
}
