using System;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Configurator.CodeStyle.Analyzers;

internal static class ArgumentPatterns
{
    internal static bool CanName(BoundCall call, int index) =>
        call.IsInPosition(index) && call.SyntaxAt(index).NameColon is null &&
        call.ParameterAt(index) is { RefKind: RefKind.None } parameter && CanWriteName(parameter.Name);

    internal static bool IsBooleanLiteral(BoundCall call, int index) =>
        ExpressionAt(call, index).Kind() is SyntaxKind.TrueLiteralExpression or SyntaxKind.FalseLiteralExpression;

    internal static bool ArePositionalPlaceholders(BoundCall call, int first, int second) =>
        ArePlaceholders(call, first, second) && CanName(call, first) && CanName(call, second);

    internal static bool AreSameTypePositionals(BoundCall call, int first, int second) =>
        HaveSameParameterType(call, first, second) && CanName(call, first) && CanName(call, second);

    internal static bool IsInRun(BoundCall call, int index, Func<BoundCall, int, int, bool> match) =>
        (index > 0 && match(call, index - 1, index)) || (index + 1 < call.Count && match(call, index, index + 1));

    internal static bool IsRemovalCandidate(BoundCall call, int index) =>
        call.IsInPosition(index) && call.SyntaxAt(index).NameColon is not null &&
        call.ParameterAt(index) is { RefKind: RefKind.None } &&
        !IsBooleanLiteral(call, index) && !IsInRun(call, index, HaveSameParameterType) &&
        !IsInRun(call, index, ArePlaceholders);

    internal static bool HasReciprocalMismatch(BoundCall call)
    {
        if (call.Count < 2)
        {
            return false;
        }

        for (var first = 0; first < call.Count - 1; first++)
        {
            if (PositionalIdentifier(call, first) is not { } firstName ||
                call.ParameterAt(first) is not { } firstParameter ||
                string.Equals(firstName, firstParameter.Name, StringComparison.Ordinal))
            {
                continue;
            }

            for (var second = first + 1; second < call.Count; second++)
            {
                if (string.Equals(firstName, call.ParameterAt(second)?.Name, StringComparison.Ordinal) &&
                    string.Equals(PositionalIdentifier(call, second), firstParameter.Name, StringComparison.Ordinal) &&
                    HaveSameParameterType(call, first, second))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string? PositionalIdentifier(BoundCall call, int index) =>
        call.SyntaxAt(index).NameColon is null && call.ParameterAt(index) is { RefKind: RefKind.None } &&
        ExpressionAt(call, index) is IdentifierNameSyntax identifier ? identifier.Identifier.ValueText : null;

    private static bool HaveSameParameterType(BoundCall call, int first, int second) =>
        call.ParameterAt(first) is { } left && call.ParameterAt(second) is { } right &&
        SymbolEqualityComparer.Default.Equals(left.Type, right.Type);

    private static bool ArePlaceholders(BoundCall call, int first, int second) =>
        call.ParameterAt(first) is not null && call.ParameterAt(second) is not null &&
        IsPlaceholder(ExpressionAt(call, first)) && IsPlaceholder(ExpressionAt(call, second));

    private static bool IsPlaceholder(ExpressionSyntax expression) =>
        expression.Kind() is SyntaxKind.NullLiteralExpression or SyntaxKind.DefaultLiteralExpression or SyntaxKind.DefaultExpression;

    private static ExpressionSyntax ExpressionAt(BoundCall call, int index)
    {
        var expression = call.SyntaxAt(index).Expression;
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression;
    }

    // Reserved names are legal when escaped by the code fix.
    private static bool CanWriteName(string name) =>
        SyntaxFacts.IsValidIdentifier(name) || SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None;
}
