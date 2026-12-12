namespace Configurator.Core.Definitions.Authoring;

using Configurator.Core.Composition;

/// <summary>Owns mutable syntax for one merge, enforcing node quotas and attributing each edit to its source.</summary>
internal sealed class AuthoringProjectTree(CompositionBudget budget, CancellationToken token)
{
    internal CompositionBudget Budget { get; } = budget;
    internal CancellationToken Token { get; } = token;
    internal HashSet<string> Required { get; } = new(StringComparer.Ordinal);
    internal DefinitionSourceSpan At { get; set; } = new(documentIndex: 0, startLine: 1, startColumn: 1, endLine: 1, endColumn: 1);

    // Nothing in a capture Body is mutated. Rebase spans once, on nodes owned exclusively by this merge.
    internal CompositionNode Own(CompositionNode node, int depth)
    {
        Token.ThrowIfCancellationRequested();
        Budget.Node(depth);
        var s = node.SourceSpan;
        var span = s is { } p ? new DefinitionSourceSpan(documentIndex: At.DocumentIndex, startLine: p.StartLine, startColumn: p.StartColumn, endLine: p.EndLine, endColumn: p.EndColumn) : At;
        if (node is CompositionMap map)
        {
            var entries = new SortedDictionary<string, CompositionNode>(StringComparer.Ordinal);
            foreach (var (k, v) in map.Entries) entries.Add(k, Own(v, depth + 1));
            return new CompositionMap(entries) { SourceSpan = span };
        }
        if (node is CompositionSequence seq)
            return new CompositionSequence(seq.Entries.Select(n => Own(n, depth + 1)).ToList()) { SourceSpan = span };
        return node with { SourceSpan = span };
    }

    internal AuthoringProjectException Invalid(CompositionNode? node = null) =>
        new(CompositionFailureCode.InvalidDocument, node?.SourceSpan ?? At);
    internal AuthoringProjectException Conflict(CompositionNode node) =>
        new(CompositionFailureCode.SourceConflict, node.SourceSpan ?? At);
    internal static CompositionNode? Get(CompositionMap map, string key) => map.Entries.GetValueOrDefault(key);
    internal CompositionMap Map(CompositionNode? n) => n as CompositionMap ?? throw Invalid(n);
    internal CompositionSequence Seq(CompositionNode? n) => n as CompositionSequence ?? throw Invalid(n);
    internal string Text(CompositionNode? n) => n is CompositionScalar { Kind: CompositionScalarKind.String, Value: { } s } ? s : throw Invalid(n);
    internal static SortedDictionary<string, CompositionNode> Mutable(CompositionMap m) => (SortedDictionary<string, CompositionNode>)m.Entries;

    internal void Disjoint(CompositionMap target, CompositionMap source)
    {
        foreach (var (key, node) in source.Entries) Put(target, key, node);
    }

    internal void Put(CompositionMap m, string key, CompositionNode v)
    {
        Token.ThrowIfCancellationRequested();
        if (m.Entries.ContainsKey(key)) throw Conflict(v);
        if (m.Entries.Count >= CompositionLimits.DefaultMappingEntries)
            throw new AuthoringProjectException(CompositionFailureCode.LimitExceeded, v.SourceSpan ?? At);
        Mutable(m).Add(key, v);
    }

    internal CompositionMap Child(CompositionMap parent, string key)
    {
        if (Get(parent, key) is { } found) return Map(found);
        Budget.Node(1);
        var child = new CompositionMap(new SortedDictionary<string, CompositionNode>(StringComparer.Ordinal)) { SourceSpan = At };
        Put(parent, key, child);
        return child;
    }

    internal CompositionSequence Items(CompositionMap parent, string key)
    {
        if (Get(parent, key) is { } found) return Seq(found);
        Budget.Node(1);
        var list = new CompositionSequence(new List<CompositionNode>()) { SourceSpan = At };
        Put(parent, key, list);
        return list;
    }

    internal void Append(CompositionSequence seq, CompositionNode value)
    {
        if (seq.Entries.Count >= CompositionLimits.DefaultSequenceEntries)
            throw new AuthoringProjectException(CompositionFailureCode.LimitExceeded, value.SourceSpan ?? At);
        ((List<CompositionNode>)seq.Entries).Add(value);
    }
}
