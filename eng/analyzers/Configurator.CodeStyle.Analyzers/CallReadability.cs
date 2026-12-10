using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Configurator.CodeStyle.Analyzers;

internal static class CallReadability
{
    private const string IndexProperty = "argument_indices";

    internal static void Analyze(OperationAnalysisContext context, INamedTypeSymbol? expressionTree)
    {
        if (BoundCall.From(context.Operation) is not { } call ||
            context.Operation.SemanticModel is not { } model || IsExempt(context, call))
        {
            return;
        }

        var swap = ArgumentPatterns.HasReciprocalMismatch(call);
        if (swap)
        {
            context.ReportDiagnostic(Diagnostic.Create(ReadabilityDiagnostics.PossibleSwap, call.Expression.GetLocation()));
        }

        var canAddNames = model.SyntaxTree.Options is CSharpParseOptions { LanguageVersion: >= LanguageVersion.CSharp7_2 };
        var booleans = canAddNames
            ? FindIndices(call, i => ArgumentPatterns.IsBooleanLiteral(call, i) && ArgumentPatterns.CanName(call, i))
            : null;
        var placeholders = canAddNames
            ? FindIndices(call, i => ArgumentPatterns.IsInRun(call, i, ArgumentPatterns.ArePositionalPlaceholders))
            : null;
        var sameTypes = canAddNames && !swap
            ? FindIndices(call, i => ArgumentPatterns.IsInRun(call, i, ArgumentPatterns.AreSameTypePositionals))
            : null;
        var redundant = FindIndices(call, i => ArgumentPatterns.IsRemovalCandidate(call, i));
        if ((booleans is null && placeholders is null && sameTypes is null && redundant is null) ||
            IsInsideExpressionTree(context, call, model, expressionTree))
        {
            return;
        }

        ReportGroup(context, call, ReadabilityDiagnostics.BooleanLiteral, booleans);
        ReportGroup(context, call, ReadabilityDiagnostics.NullOrDefaultRun, placeholders);
        ReportGroup(context, call, ReadabilityDiagnostics.SameTypeRun, sameTypes);
        if (redundant is not null && NameRemoval.PreservesTarget(call, model, redundant, context.CancellationToken))
        {
            ReportGroup(context, call, ReadabilityDiagnostics.RedundantName, redundant);
        }
    }

    private static bool IsExempt(OperationAnalysisContext context, BoundCall call)
    {
        const string key = "configurator_code_style_exempt_symbols";
        var configs = context.Options.AnalyzerConfigOptionsProvider;
        if (!configs.GetOptions(call.Expression.SyntaxTree).TryGetValue(key, out var exemptions) &&
            !configs.GlobalOptions.TryGetValue(key, out exemptions))
        {
            return false;
        }

        var target = (call.Target.ReducedFrom ?? call.Target).OriginalDefinition;
        var id = target.GetDocumentationCommentId();
        // Semicolons can start inline AnalyzerConfig comments; commas belong to signatures.
        return id is not null && exemptions.Split('|').Any(entry => string.Equals(entry.Trim(), id, StringComparison.Ordinal));
    }

    private static bool IsInsideExpressionTree(OperationAnalysisContext context, BoundCall call,
        SemanticModel model, INamedTypeSymbol? expressionTree)
    {
        if (expressionTree is null)
        {
            return false;
        }

        for (var operation = context.Operation.Parent; operation is not null; operation = operation.Parent)
        {
            if (operation.Kind is OperationKind.Conversion or OperationKind.DelegateCreation &&
                IsExpressionTree(operation.Type, expressionTree))
            {
                return true;
            }
        }

        foreach (var ancestor in call.Expression.Ancestors())
        {
            if (ancestor is AnonymousFunctionExpressionSyntax lambda &&
                IsExpressionTree(model.GetTypeInfo(lambda, context.CancellationToken).ConvertedType, expressionTree))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsExpressionTree(ITypeSymbol? type, INamedTypeSymbol expressionTree) =>
        type is INamedTypeSymbol named && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, expressionTree);

    private static List<int>? FindIndices(BoundCall call, Func<int, bool> matches)
    {
        List<int>? result = null;
        for (var i = 0; i < call.Count; i++)
        {
            if (matches(i))
            {
                (result ??= []).Add(i);
            }
        }

        return result;
    }

    private static void ReportGroup(OperationAnalysisContext context, BoundCall call,
        DiagnosticDescriptor descriptor, List<int>? indices)
    {
        if (indices is not null)
        {
            var value = string.Join(",", indices.Select(index => index.ToString(CultureInfo.InvariantCulture)));
            var properties = ImmutableDictionary<string, string?>.Empty.Add(IndexProperty, value);
            context.ReportDiagnostic(Diagnostic.Create(descriptor, call.Expression.GetLocation(), properties));
        }
    }
}
