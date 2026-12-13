using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Configurator.CodeStyle.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RoleDependencyAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor ForbiddenDependency = new(
        "CG0007", "Reject forbidden role dependencies",
        "The '{0}' role cannot depend on '{1}'", "Architecture", DiagnosticSeverity.Error, isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [ForbiddenDependency];

    public override void Initialize(AnalysisContext context)
    {
        if (context is null) throw new ArgumentNullException(nameof(context));
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (RoleDependencies.AppliesTo(start.Compilation.AssemblyName))
            {
                start.RegisterSyntaxNodeAction(Analyze, SyntaxKind.IdentifierName, SyntaxKind.GenericName,
                    SyntaxKind.ImplicitObjectCreationExpression);
            }
        });
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        if (context.ContainingSymbol is not { ContainingNamespace: { } owner } origin || origin is INamespaceSymbol) return;

        var symbol = context.SemanticModel.GetSymbolInfo(context.Node, context.CancellationToken).Symbol;
        if (symbol is not (ITypeSymbol or IMethodSymbol or IPropertySymbol or IFieldSymbol or IEventSymbol)) return;

        // Report a static call once, on its resolved member.
        var receiver = context.Node.Parent is MemberAccessExpressionSyntax qualifier && qualifier.Name == context.Node
            ? qualifier : context.Node;
        if (symbol is INamedTypeSymbol && receiver.Parent is MemberAccessExpressionSyntax access &&
            access.Expression == receiver && context.SemanticModel.GetSymbolInfo(access, context.CancellationToken)
                .Symbol is IMethodSymbol or IPropertySymbol or IFieldSymbol) return;

        var type = symbol as ITypeSymbol ?? symbol.ContainingType;
        if (type is null) return;
        var source = owner.ToDisplayString();
        var dependency = new RoleDependencies(context.Compilation.AssemblyName!, source, origin, symbol,
            IsCreation(context.Node));
        var target = dependency.ForbiddenType(type, context.Node is IdentifierNameSyntax && symbol is ITypeSymbol);
        if (target is null) return;
        var location = context.Node is SimpleNameSyntax name ? name.Identifier.GetLocation() : context.Node.GetLocation();
        context.ReportDiagnostic(Diagnostic.Create(ForbiddenDependency, location, source, target.ToDisplayString()));
    }

    private static bool IsCreation(SyntaxNode node)
    {
        if (node is ImplicitObjectCreationExpressionSyntax) return true;
        var type = node.Parent is QualifiedNameSyntax or AliasQualifiedNameSyntax ? node.Parent : node;
        return type.Parent is ObjectCreationExpressionSyntax creation && creation.Type == type;
    }
}
