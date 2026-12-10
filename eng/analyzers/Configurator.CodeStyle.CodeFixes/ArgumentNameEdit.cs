using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;

namespace Configurator.CodeStyle.CodeFixes;

internal sealed class ArgumentNameEdit
{
    private ArgumentNameEdit(Document document) => Document = document;

    internal Document Document { get; }

    internal static async Task<ArgumentNameEdit?> TryCreateAsync(
        Document document, Diagnostic diagnostic, CancellationToken cancellationToken)
    {
        if (!diagnostic.Properties.TryGetValue("argument_indices", out string? encoded) || encoded is null)
            return null;

        SyntaxNode? root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        SemanticModel? model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        SyntaxNode? call = root?.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
        if (root is null || model is null || call is null || call.ContainsDirectives ||
            ArgList(call) is not { } list || ParseIndices(encoded, list.Arguments.Count) is not { } indices ||
            CallBinding.Read(model, call, cancellationToken) is not { } before)
            return null;

        SeparatedSyntaxList<ArgumentSyntax> changedArgs = list.Arguments;
        bool remove = diagnostic.Id == "CG0004";
        foreach (int index in indices)
        {
            ArgumentSyntax original = list.Arguments[index];
            ArgumentSyntax? updated = remove ? RemoveName(original) : AddName(original, before);
            if (updated is null)
                return null;
            changedArgs = changedArgs.Replace(changedArgs[index], updated);
        }

        var tracked = new SyntaxAnnotation();
        SyntaxNode replacement = call.ReplaceNode(list, list.WithArguments(changedArgs))
            .WithAdditionalAnnotations(tracked, Formatter.Annotation);
        Document candidate = document.WithSyntaxRoot(root.ReplaceNode(call, replacement));
        if (!await BindsIdenticallyAsync(candidate, tracked, before, cancellationToken).ConfigureAwait(false))
            return null;

        return new ArgumentNameEdit(candidate);
    }

    private static async Task<bool> BindsIdenticallyAsync(
        Document document, SyntaxAnnotation tracked, CallBinding before, CancellationToken cancellationToken)
    {
        SyntaxNode? root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        SemanticModel? model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        SyntaxNode? call = root?.GetAnnotatedNodes(tracked).SingleOrDefault();
        return model is not null && call is not null &&
            !model.GetDiagnostics(call.Span, cancellationToken).Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error) &&
            CallBinding.Read(model, call, cancellationToken) is { } after && before.Matches(after);
    }

    private static ArgumentListSyntax? ArgList(SyntaxNode call) => call switch
    {
        InvocationExpressionSyntax invocation => invocation.ArgumentList,
        ObjectCreationExpressionSyntax creation => creation.ArgumentList,
        ImplicitObjectCreationExpressionSyntax creation => creation.ArgumentList,
        _ => null
    };

    private static HashSet<int>? ParseIndices(string encoded, int length)
    {
        var values = new HashSet<int>();
        foreach (string part in encoded.Split(','))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int index) ||
                index >= length || !values.Add(index))
                return null;
        }
        return values;
    }

    private static ArgumentSyntax? AddName(ArgumentSyntax original, CallBinding binding)
    {
        if (original.NameColon is not null || binding.ExplicitParameterName(original) is not { } name)
            return null;

        string token = SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ||
            SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None ? "@" + name : name;
        return original.WithoutLeadingTrivia()
            .WithNameColon(SyntaxFactory.NameColon(SyntaxFactory.IdentifierName(SyntaxFactory.ParseToken(token))))
            .WithLeadingTrivia(original.GetLeadingTrivia());
    }

    private static ArgumentSyntax? RemoveName(ArgumentSyntax original)
    {
        if (original.NameColon is not { } name || name.DescendantTrivia().Any(
            trivia => !trivia.IsKind(SyntaxKind.WhitespaceTrivia) && !trivia.IsKind(SyntaxKind.EndOfLineTrivia)))
            return null;

        return original.WithNameColon(null).WithLeadingTrivia(original.GetLeadingTrivia());
    }
}
