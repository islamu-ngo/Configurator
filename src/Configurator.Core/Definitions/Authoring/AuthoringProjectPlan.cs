namespace Configurator.Core.Definitions.Authoring;

using System.Collections.Immutable;
using Configurator.Core.Composition;

internal enum AuthoringProjectKind { Json, Yaml, EnvSpec }

internal sealed record AuthoringProjectSelection(
    string? Output, ImmutableArray<string> Pick, ImmutableArray<string> Omit, string OnUnsupported)
{
    internal static AuthoringProjectSelection Default { get; } = new(null, ["*"], [], "fail");

    internal bool Equivalent(AuthoringProjectSelection other) =>
        Output == other.Output && OnUnsupported == other.OnUnsupported &&
        Pick.AsSpan().SequenceEqual(other.Pick.AsSpan()) && Omit.AsSpan().SequenceEqual(other.Omit.AsSpan());
}

internal sealed record AuthoringProjectSource(
    int Ordinal, AuthoringProjectKind Kind, ImmutableArray<byte> Bytes, CompositionMap? Body);

internal sealed record AuthoringProjectEdge(
    int From, int Slot, int To, AuthoringProjectSelection Selection, DefinitionSourceSpan Span);

internal sealed record AuthoringProjectPlan(
    ImmutableArray<AuthoringProjectSource> Sources, ImmutableArray<AuthoringProjectEdge> Edges);

internal sealed class AuthoringProjectException(CompositionFailureCode code, DefinitionSourceSpan? span = null)
    : Exception("Authoring project refused.")
{
    internal CompositionFailureCode Code { get; } = code;
    internal DefinitionSourceSpan? Span { get; } = span;
}
