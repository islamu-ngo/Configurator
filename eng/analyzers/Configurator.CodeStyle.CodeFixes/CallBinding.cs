using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Configurator.CodeStyle.CodeFixes;

internal sealed class CallBinding
{
    private readonly string _target;
    private readonly ImmutableArray<IArgumentOperation> _arguments;

    private CallBinding(string target, ImmutableArray<IArgumentOperation> arguments)
    {
        _target = target;
        _arguments = arguments;
    }

    internal static CallBinding? Read(SemanticModel model, SyntaxNode call, CancellationToken cancellationToken)
    {
        (IMethodSymbol? target, ImmutableArray<IArgumentOperation> arguments) = model.GetOperation(call, cancellationToken) switch
        {
            IInvocationOperation invocation => (invocation.TargetMethod, invocation.Arguments),
            IObjectCreationOperation creation => (creation.Constructor, creation.Arguments),
            _ => (null, default)
        };
        IMethodSymbol? definition = (target?.ReducedFrom ?? target)?.OriginalDefinition;
        if (target is null || definition?.GetDocumentationCommentId() is not { } id)
            return null;

        string constructedTarget = string.Join("|", new[]
        {
            definition.ContainingAssembly.Identity.ToString(),
            id,
            TypeIdentity(target.ContainingType),
            string.Join(",", target.TypeArguments.Select(TypeIdentity))
        });
        return new CallBinding(constructedTarget, arguments);
    }

    internal string? ExplicitParameterName(ArgumentSyntax syntax) =>
        _arguments.FirstOrDefault(argument =>
            argument.ArgumentKind == ArgumentKind.Explicit && !argument.IsImplicit &&
            argument.Syntax is ArgumentSyntax bound && bound.Span == syntax.Span)?.Parameter?.Name;

    internal bool Matches(CallBinding other) =>
        string.Equals(_target, other._target, StringComparison.Ordinal) &&
        _arguments.Length == other._arguments.Length &&
        _arguments.Select(ToBindingKey).SequenceEqual(other._arguments.Select(ToBindingKey));

    private static string TypeIdentity(ITypeSymbol? type) => type is null
        ? string.Empty
        : $"{type.ContainingAssembly?.Identity}|{type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}";

    private static (int?, RefKind?, ArgumentKind, string, string, string?) ToBindingKey(IArgumentOperation argument) =>
        (argument.Parameter?.Ordinal, argument.Parameter?.RefKind, argument.ArgumentKind,
            TypeIdentity(argument.Parameter?.Type), TypeIdentity(argument.Value.Type),
            argument.InConversion.MethodSymbol?.GetDocumentationCommentId());
}
