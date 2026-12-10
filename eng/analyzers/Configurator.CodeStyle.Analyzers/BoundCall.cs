using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Configurator.CodeStyle.Analyzers;

internal sealed class BoundCall(
    ExpressionSyntax expression,
    ArgumentListSyntax argumentList,
    IMethodSymbol target,
    IParameterSymbol?[] parameters,
    int receiverOffset)
{
    internal ExpressionSyntax Expression { get; } = expression;
    internal ArgumentListSyntax ArgumentList { get; } = argumentList;
    internal IMethodSymbol Target { get; } = target;
    internal int Count => parameters.Length;

    internal ArgumentSyntax SyntaxAt(int index) => ArgumentList.Arguments[index];
    internal IParameterSymbol? ParameterAt(int index) => parameters[index];

    internal bool IsInPosition(int index) => ParameterAt(index)?.Ordinal == index + receiverOffset;

    internal static BoundCall? From(IOperation operation)
    {
        if (operation.IsImplicit || operation.Syntax.ContainsDiagnostics)
        {
            return null;
        }

        return (operation, operation.Syntax) switch
        {
            (IInvocationOperation invocation, InvocationExpressionSyntax syntax) =>
                Bind(syntax, syntax.ArgumentList, invocation.TargetMethod, invocation.Arguments),
            (IObjectCreationOperation { Constructor: { } constructor } creation,
                BaseObjectCreationExpressionSyntax { ArgumentList: { } arguments } syntax) =>
                Bind(syntax, arguments, constructor, creation.Arguments),
            _ => null
        };
    }

    private static BoundCall? Bind(ExpressionSyntax expression, ArgumentListSyntax list, IMethodSymbol target,
        ImmutableArray<IArgumentOperation> arguments)
    {
        if (list.Arguments.Count == 0 || target.ContainingType?.TypeKind == TypeKind.Error)
        {
            return null;
        }

        var parameters = new IParameterSymbol?[list.Arguments.Count];
        var index = 0;
        var receiverOffset = 0;
        foreach (var argument in arguments)
        {
            if (argument.IsImplicit || argument.ArgumentKind != ArgumentKind.Explicit)
            {
                // A reduced extension receiver may appear as an implicit explicit-kind argument.
                if (target.IsExtensionMethod && argument is { ArgumentKind: ArgumentKind.Explicit, Parameter.Ordinal: 0 })
                {
                    receiverOffset = 1;
                }

                continue;
            }

            if (argument.Syntax is not ArgumentSyntax syntax || argument.Parameter is not { } parameter ||
                parameter.Type.TypeKind == TypeKind.Error || argument.Value.Kind == OperationKind.Invalid ||
                argument.Value.Type?.TypeKind == TypeKind.Error)
            {
                return null;
            }

            // Advance in syntax order, retaining gaps for any expanded arguments.
            while (index < list.Arguments.Count && list.Arguments[index].SpanStart < syntax.SpanStart)
            {
                index++;
            }

            if (index >= list.Arguments.Count || list.Arguments[index].Span != syntax.Span)
            {
                return null;
            }

            parameters[index++] = parameter;
        }

        return new BoundCall(expression, list, target, parameters, receiverOffset);
    }
}
