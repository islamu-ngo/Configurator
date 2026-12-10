namespace Configurator.Core.Definitions.Authoring;

using System.Collections.Immutable;
using Configurator.Core.Composition;

internal sealed record AuthoringProjectInclude(
    string Path, AuthoringProjectKind Kind, AuthoringProjectSelection Selection, DefinitionSourceSpan Span);

internal sealed record AuthoringProjectDeclarations(
    AuthoringProjectSource Source, ImmutableArray<AuthoringProjectInclude> Includes)
{
    internal static AuthoringProjectDeclarations Discover(int ordinal, AuthoringProjectKind kind,
        ImmutableArray<byte> bytes, CompositionBudget budget, int remainingEdges, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (kind == AuthoringProjectKind.EnvSpec)
            return new(new(ordinal, kind, bytes, null), []);

        CompositionMap root;
        try
        {
            root = kind switch
            {
                AuthoringProjectKind.Json => CompositionNormalizer.ParseJson(bytes.AsMemory(),
                    CompositionLimits.Default, token, budget, CompositionKeyPolicy.Exact),
                AuthoringProjectKind.Yaml => CompositionYamlParser.Parse(bytes.AsMemory(),
                    CompositionLimits.Default, token, budget, CompositionKeyPolicy.Exact),
                _ => throw new AuthoringProjectException(CompositionFailureCode.InvalidDocument)
            };
        }
        catch (CompositionException ex)
        {
            var loc = ex.Location;
            throw new AuthoringProjectException(ex.Code, new(documentIndex: ordinal, startLine: loc?.Line ?? 1, startColumn: loc?.Column ?? 1,
                endLine: loc?.Line ?? 1, endColumn: loc?.Column ?? 1));
        }
        var includes = ImmutableArray.CreateBuilder<AuthoringProjectInclude>();
        if (root.Entries.TryGetValue("includes", out var node))
        {
            var span = At(ordinal, node);
            if (node is not CompositionSequence seq) throw Invalid(span);
            if (seq.Entries.Count > remainingEdges)
                throw new AuthoringProjectException(CompositionFailureCode.LimitExceeded, span);
            foreach (var item in seq.Entries)
            {
                token.ThrowIfCancellationRequested();
                includes.Add(ReadInclude(item, At(ordinal, item)));
            }
        }
        var body = root with
        {
            Entries = root.Entries.Where(p => p.Key != "includes").ToImmutableSortedDictionary(
                p => p.Key, p => Freeze(p.Value), StringComparer.Ordinal)
        };
        return new(new(ordinal, kind, bytes, body), includes.ToImmutable());
    }

    private static CompositionNode Freeze(CompositionNode node) => node switch
    {
        CompositionMap map => map with
        {
            Entries = map.Entries.ToImmutableSortedDictionary(
            p => p.Key, p => Freeze(p.Value), StringComparer.Ordinal)
        },
        CompositionSequence seq => seq with { Entries = seq.Entries.Select(Freeze).ToImmutableArray() },
        _ => node
    };

    private static AuthoringProjectInclude ReadInclude(CompositionNode node, DefinitionSourceSpan span)
    {
        if (node is not CompositionMap map || map.Entries.Keys.Any(k =>
                k is not ("path" or "format" or "output" or "pick" or "omit" or "onUnsupported")))
            throw Invalid(span);
        string path = StringMember("path") ?? throw Invalid(span);
        string? format = StringMember("format");
        AuthoringProjectKind kind;
        if (format == "env-spec") kind = AuthoringProjectKind.EnvSpec;
        else if (format is not null) throw Invalid(span);
        else if (path.EndsWith(".json", StringComparison.Ordinal)) kind = AuthoringProjectKind.Json;
        else if (path.EndsWith(".yaml", StringComparison.Ordinal) || path.EndsWith(".yml", StringComparison.Ordinal))
            kind = AuthoringProjectKind.Yaml;
        else throw Invalid(span);

        if (kind != AuthoringProjectKind.EnvSpec)
        {
            if (map.Entries.Count != 1) throw Invalid(span);
            return new(path, kind, AuthoringProjectSelection.Default, span);
        }
        var output = StringMember("output");
        var onUnsupported = StringMember("onUnsupported") ?? AuthoringProjectSelection.Default.OnUnsupported;
        if (output is "" || onUnsupported is not ("fail" or "manual-secret")) throw Invalid(span);
        return new(path, kind, new(output, Pick: Selectors("pick", ["*"]), Omit: Selectors("omit", []), onUnsupported), span);

        string? StringMember(string name) => !map.Entries.TryGetValue(name, out var value) ? null
            : value is CompositionScalar { Kind: CompositionScalarKind.String, Value: { } s } ? s : throw Invalid(span);

        ImmutableArray<string> Selectors(string key, ImmutableArray<string> fallback)
        {
            if (!map.Entries.TryGetValue(key, out var value)) return fallback;
            if (value is not CompositionSequence list || list.Entries.Count == 0) throw Invalid(span);
            var set = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var entry in list.Entries)
                if (entry is not CompositionScalar { Kind: CompositionScalarKind.String, Value: { Length: > 0 } s } ||
                    !ValidSelector(s) || !set.Add(s)) throw Invalid(span);
            if (set.Count > 1 && set.Contains("*")) throw Invalid(span);
            return [.. set];
        }
    }

    private static bool ValidSelector(string s) => s == "*" || (s[0] == '#'
        ? DefinitionTags.IsSlug(s[1..])
        : (s[0] == '_' || char.IsAsciiLetter(s[0])) && s.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'));

    private static AuthoringProjectException Invalid(DefinitionSourceSpan span) =>
        new(CompositionFailureCode.InvalidDocument, span);

    private static DefinitionSourceSpan At(int ordinal, CompositionNode node) => node.SourceSpan is { } s
        ? new(documentIndex: ordinal, startLine: s.StartLine, startColumn: s.StartColumn, endLine: s.EndLine, endColumn: s.EndColumn) : new(documentIndex: ordinal, startLine: 1, startColumn: 1, endLine: 1, endColumn: 1);
}
