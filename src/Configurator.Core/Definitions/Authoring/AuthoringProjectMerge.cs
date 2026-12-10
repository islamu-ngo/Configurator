namespace Configurator.Core.Definitions.Authoring;

using System.Text.Json;
using Configurator.Core.Composition;

/// <summary>Assembles a trusted capture plan, never opening sources or admitting partial definitions.</summary>
internal sealed partial class AuthoringProjectMerge(CompositionBudget budget, CancellationToken token)
{
    private CompositionMap _root = null!;
    private readonly Dictionary<string, HashSet<string>> _envTargets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _layout = new(StringComparer.Ordinal);
    private readonly HashSet<string> _required = new(StringComparer.Ordinal);
    private DefinitionSourceSpan _at = new(documentIndex: 0, startLine: 1, startColumn: 1, endLine: 1, endColumn: 1);
    private int _ordinal;

    internal Definition Assemble(AuthoringProjectPlan plan)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if (plan.Sources.IsDefaultOrEmpty || plan.Sources.Length > 64 || plan.Edges.IsDefault || plan.Edges.Length > 256)
                throw Invalid();
            var incoming = new AuthoringProjectEdge?[plan.Sources.Length];
            foreach (var edge in plan.Edges)
            {
                if (edge.From < 0 || edge.From >= incoming.Length || edge.To <= 0 || edge.To >= incoming.Length)
                    throw Invalid();
                if (incoming[edge.To] is { } prior && !prior.Selection.Equivalent(edge.Selection)) throw Invalid();
                incoming[edge.To] ??= edge;
            }
            for (_ordinal = 0; _ordinal < plan.Sources.Length; _ordinal++)
            {
                token.ThrowIfCancellationRequested();
                var source = plan.Sources[_ordinal];
                _at = new(documentIndex: _ordinal, startLine: 1, startColumn: 1, endLine: 1, endColumn: 1);
                if (source.Ordinal != _ordinal || source.Bytes.IsDefault || _ordinal > 0 && incoming[_ordinal] is null)
                    throw Invalid();
                if (source.Kind == AuthoringProjectKind.EnvSpec)
                {
                    if (_ordinal == 0 || source.Body is not null) throw Invalid();
                    Env(source, incoming[_ordinal]!);
                    continue;
                }
                if (source.Kind is not (AuthoringProjectKind.Yaml or AuthoringProjectKind.Json) || source.Body is null)
                    throw Invalid();
                var body = Map(Own(source.Body, 1));
                if (_ordinal == 0)
                {
                    _root = body;
                    if (Get(body, "configuration") is not CompositionMap || Get(body, "$schema") is not { } schema ||
                        Text(schema) != DefinitionAuthoringCodec.SchemaId) throw Invalid();
                    if (Get(Map(Get(body, "configuration")), "required") is { } required)
                        foreach (var item in Seq(required).Entries)
                            if (!_required.Add(Text(item))) throw Conflict(item);
                    if (Get(body, "presentation") is { } layout)
                        foreach (var key in new[] { "sections", "journeys" })
                            if (Get(Map(layout), key) is { } list)
                                foreach (var item in Seq(list).Entries) LayoutId(key, item);
                }
                else Fragment(body);
            }
            if (Mutable(_root).Remove("augment", out var augment)) Augment(Map(augment));
            if (Get(_root, "outputs") is CompositionMap outputs)
            {
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var (name, value) in outputs.Entries.OrderBy(kv => kv.Value.SourceSpan?.DocumentIndex))
                {
                    var output = Map(value);
                    var id = Get(output, "id") is { } explicitId ? Text(explicitId) : DefinitionAuthoringCompiler.OutputId(name);
                    if (!ids.Add(id)) throw Conflict(output);
                }
            }
            var configuration = Map(Get(_root, "configuration"));
            if (_required.Count != 0 && (Get(configuration, "properties") is not CompositionMap fields ||
                _required.Any(k => !fields.Entries.ContainsKey(k)))) throw Invalid(Get(configuration, "required"));
            var map = DefinitionSourceMap.FromSyntax(_root);
            byte[] bytes = CompositionNormalizer.WriteJson(_root, token);
            using var json = JsonDocument.Parse(bytes);
            var doc = new DefinitionAuthoringDocument(json.RootElement, bytes, map);
            token.ThrowIfCancellationRequested();
            var result = DefinitionAuthoringCompiler.Compile(doc, budget, _envTargets);
            token.ThrowIfCancellationRequested();
            return result;
        }
        catch (DefinitionException ex)
        {
            throw new AuthoringProjectException(ex.Code.Contains("limit", StringComparison.Ordinal)
                ? CompositionFailureCode.LimitExceeded : CompositionFailureCode.ContractInvalid, ex.SourceSpan ?? _at);
        }
        catch (CompositionException ex) { throw new AuthoringProjectException(ex.Code, _at); }
    }

    private void Fragment(CompositionMap body)
    {
        foreach (var (member, value) in body.Entries)
        {
            _at = value.SourceSpan!.Value;
            var input = Map(value);
            switch (member)
            {
                case "configuration":
                    foreach (var (name, section) in input.Entries)
                    {
                        var config = Map(Get(_root, member));
                        if (name == "required") Required(config, Seq(section));
                        else if (name is "$defs" or "properties")
                        {
                            foreach (var (key, declaration) in Map(section).Entries)
                            {
                                if (name == "properties" && Get(Map(declaration), "x-configurator") is CompositionMap meta
                                    && Get(meta, "order") is { } rank) throw Invalid(rank);
                                Put(Child(config, name), key, declaration);
                            }
                        }
                        else throw Invalid(section);
                    }
                    break;
                case "predicates":
                case "outputs":
                    Disjoint(target: Child(_root, member), source: input);
                    break;
                case "presentation":
                    foreach (var (key, items) in input.Entries)
                    {
                        if (key is not ("sections" or "journeys")) throw Invalid(items);
                        var target = Items(Child(_root, member), key);
                        foreach (var item in Seq(items).Entries)
                        {
                            LayoutId(key, item);
                            Append(target, item);
                        }
                    }
                    break;
                case "localization":
                    foreach (var (key, locales) in input.Entries)
                    {
                        if (key != "translations") throw Invalid(locales);
                        var translations = Child(Child(_root, member), key);
                        foreach (var (locale, data) in Map(locales).Entries)
                        {
                            var translation = Child(translations, locale);
                            foreach (var (part, entry) in Map(data).Entries)
                                if (part == "overrides") Disjoint(target: Child(translation, part), source: Map(entry));
                                else if (part == "direction") Put(translation, part, entry);
                                else throw Invalid(entry);
                        }
                    }
                    break;
                default: throw Invalid(value);
            }
        }
    }

    private void Required(CompositionMap config, CompositionSequence required)
    {
        var local = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in required.Entries)
        {
            string key = Text(item);
            if (!local.Add(key)) throw Conflict(item);
            if (_required.Add(key)) Append(Items(config, "required"), item);
        }
    }

    private void LayoutId(string key, CompositionNode item)
    {
        if (!_layout.TryGetValue(key, out var seen)) _layout.Add(key, seen = new(StringComparer.Ordinal));
        if (!seen.Add(Text(Get(Map(item), "id")))) throw Conflict(item);
        if (key == "sections" && Get(Map(item), "groups") is { } groups)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in Seq(groups).Entries)
                if (!ids.Add(Text(Get(Map(group), "id")))) throw Conflict(group);
        }
    }

    // Nothing in a capture Body is mutated. Rebase spans once, on nodes owned exclusively by this merge.
    private CompositionNode Own(CompositionNode node, int depth)
    {
        token.ThrowIfCancellationRequested();
        budget.Node(depth);
        var s = node.SourceSpan;
        var span = s is { } p ? new DefinitionSourceSpan(documentIndex: _ordinal, startLine: p.StartLine, startColumn: p.StartColumn, endLine: p.EndLine, endColumn: p.EndColumn) : _at;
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

    private AuthoringProjectException Invalid(CompositionNode? node = null) =>
        new(CompositionFailureCode.InvalidDocument, node?.SourceSpan ?? _at);
    private AuthoringProjectException Conflict(CompositionNode node) =>
        new(CompositionFailureCode.SourceConflict, node.SourceSpan ?? _at);
    private static CompositionNode? Get(CompositionMap map, string key) => map.Entries.GetValueOrDefault(key);
    private CompositionMap Map(CompositionNode? n) => n as CompositionMap ?? throw Invalid(n);
    private CompositionSequence Seq(CompositionNode? n) => n as CompositionSequence ?? throw Invalid(n);
    private string Text(CompositionNode? n) => n is CompositionScalar { Kind: CompositionScalarKind.String, Value: { } s } ? s : throw Invalid(n);
    private static SortedDictionary<string, CompositionNode> Mutable(CompositionMap m) => (SortedDictionary<string, CompositionNode>)m.Entries;
    private void Disjoint(CompositionMap target, CompositionMap source)
    {
        foreach (var (key, node) in source.Entries) Put(target, key, node);
    }
    private void Put(CompositionMap m, string key, CompositionNode v)
    {
        token.ThrowIfCancellationRequested();
        if (m.Entries.ContainsKey(key)) throw Conflict(v);
        if (m.Entries.Count >= CompositionLimits.DefaultMappingEntries)
            throw new AuthoringProjectException(CompositionFailureCode.LimitExceeded, v.SourceSpan ?? _at);
        Mutable(m).Add(key, v);
    }
    private CompositionMap Child(CompositionMap parent, string key)
    {
        if (Get(parent, key) is { } found) return Map(found);
        budget.Node(1);
        var child = new CompositionMap(new SortedDictionary<string, CompositionNode>(StringComparer.Ordinal)) { SourceSpan = _at };
        Put(parent, key, child);
        return child;
    }
    private CompositionSequence Items(CompositionMap parent, string key)
    {
        if (Get(parent, key) is { } found) return Seq(found);
        budget.Node(1);
        var list = new CompositionSequence(new List<CompositionNode>()) { SourceSpan = _at };
        Put(parent, key, list);
        return list;
    }
    private void Append(CompositionSequence seq, CompositionNode value)
    {
        if (seq.Entries.Count >= CompositionLimits.DefaultSequenceEntries)
            throw new AuthoringProjectException(CompositionFailureCode.LimitExceeded, value.SourceSpan ?? _at);
        ((List<CompositionNode>)seq.Entries).Add(value);
    }
}
