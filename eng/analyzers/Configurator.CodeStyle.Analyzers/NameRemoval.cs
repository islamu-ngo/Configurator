using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Configurator.CodeStyle.Analyzers;

internal static class NameRemoval
{
    internal static bool PreservesTarget(BoundCall call, SemanticModel model, List<int> indices,
        CancellationToken cancellationToken)
    {
        if (model.GetSymbolInfo(call.Expression, cancellationToken).Symbol is not IMethodSymbol original)
        {
            return false;
        }

        var arguments = call.ArgumentList.Arguments;
        foreach (var index in indices)
        {
            var argument = arguments[index];
            arguments = arguments.Replace(argument, argument.WithNameColon(null));
        }

        var list = call.ArgumentList.WithArguments(arguments);
        ExpressionSyntax? candidate = call.Expression switch
        {
            InvocationExpressionSyntax invocation when invocation.Expression is not MemberBindingExpressionSyntax =>
                invocation.WithArgumentList(list),
            ObjectCreationExpressionSyntax creation => creation.WithArgumentList(list),
            // A standalone speculative expression lacks the target type of an implicit creation.
            _ => null
        };
        if (candidate is null)
        {
            return false;
        }

        var changed = model.GetSpeculativeSymbolInfo(call.Expression.SpanStart, candidate,
            SpeculativeBindingOption.BindAsExpression);
        return SymbolEqualityComparer.Default.Equals(original, changed.Symbol);
    }
}
