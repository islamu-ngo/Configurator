namespace Configurator.Core.Definitions.Authoring;

using System.Text.Json;
using Configurator.Core.Composition;
using static Configurator.Core.Definitions.Authoring.AuthoringProjectTree;

/// <summary>Assembles a trusted capture plan, never opening sources or admitting partial definitions.</summary>
internal sealed class AuthoringProjectMerge(CompositionBudget budget, CancellationToken token)
{
    private readonly AuthoringProjectTree _tree = new(budget, token);
    private readonly Dictionary<string, HashSet<string>> _layout = new(StringComparer.Ordinal);

    internal Definition Assemble(AuthoringProjectPlan plan)
    {
        try
        {
            _tree.Token.ThrowIfCancellationRequested();
            var incoming = IncomingEdges(plan);
            var first = Source(plan, 0, incoming[0]);
            var root = ReadBody(first);
            Initialize(root);
            var enrichment = new AuthoringProjectEnrichment(_tree, root);
            for (int ordinal = 1; ordinal < plan.Sources.Length; ordinal++)
            {
                var source = Source(plan, ordinal, incoming[ordinal]);
                if (source.Kind == AuthoringProjectKind.EnvSpec)
                {
                    if (source.Body is not null) throw _tree.Invalid();
                    enrichment.Env(source, incoming[ordinal]!);
                }
                else Fragment(root: root, body: ReadBody(source));
            }
            if (Mutable(root).Remove("augment", out var augment)) enrichment.Augment(_tree.Map(augment));
            Validate(root);
            return Compile(root, enrichment);
        }
        catch (DefinitionException ex)
        {
            throw new AuthoringProjectException(ex.Code.Contains("limit", StringComparison.Ordinal)
                ? CompositionFailureCode.LimitExceeded : CompositionFailureCode.ContractInvalid, ex.SourceSpan ?? _tree.At);
        }
        catch (CompositionException ex) { throw new AuthoringProjectException(ex.Code, _tree.At); }
    }

    private AuthoringProjectEdge?[] IncomingEdges(AuthoringProjectPlan plan)
    {
        if (plan.Sources.IsDefaultOrEmpty || plan.Sources.Length > 64 || plan.Edges.IsDefault || plan.Edges.Length > 256)
            throw _tree.Invalid();
        var incoming = new AuthoringProjectEdge?[plan.Sources.Length];
        foreach (var edge in plan.Edges)
        {
            if (!HasValidEndpoints(edge, incoming.Length)) throw _tree.Invalid();
            if (incoming[edge.To] is { } prior && !prior.Selection.Equivalent(edge.Selection)) throw _tree.Invalid();
            incoming[edge.To] ??= edge;
        }
        return incoming;
    }

    private static bool HasValidEndpoints(AuthoringProjectEdge edge, int sourceCount) =>
        edge.From >= 0 && edge.From < sourceCount && edge.To > 0 && edge.To < sourceCount;

    private AuthoringProjectSource Source(AuthoringProjectPlan plan, int ordinal, AuthoringProjectEdge? incoming)
    {
        _tree.Token.ThrowIfCancellationRequested();
        var source = plan.Sources[ordinal];
        _tree.At = new(documentIndex: ordinal, startLine: 1, startColumn: 1, endLine: 1, endColumn: 1);
        if (source.Ordinal != ordinal || source.Bytes.IsDefault || ordinal > 0 && incoming is null)
            throw _tree.Invalid();
        return source;
    }

    private CompositionMap ReadBody(AuthoringProjectSource source)
    {
        if (source.Kind is not (AuthoringProjectKind.Yaml or AuthoringProjectKind.Json) || source.Body is null)
            throw _tree.Invalid();
        return _tree.Map(_tree.Own(source.Body, 1));
    }

    private void Initialize(CompositionMap body)
    {
        if (Get(body, "configuration") is not CompositionMap configuration || Get(body, "$schema") is not { } schema ||
            _tree.Text(schema) != DefinitionAuthoringCodec.SchemaId) throw _tree.Invalid();
        if (Get(configuration, "required") is { } required)
            foreach (var item in _tree.Seq(required).Entries)
                if (!_tree.Required.Add(_tree.Text(item))) throw _tree.Conflict(item);
        if (Get(body, "presentation") is { } layout) InitializeLayout(layout);
    }

    private void InitializeLayout(CompositionNode layout)
    {
        foreach (var key in new[] { "sections", "journeys" })
            if (Get(_tree.Map(layout), key) is { } list)
                foreach (var item in _tree.Seq(list).Entries) LayoutId(key, item);
    }

    private void Validate(CompositionMap root)
    {
        if (Get(root, "outputs") is CompositionMap outputs)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (name, value) in outputs.Entries.OrderBy(kv => kv.Value.SourceSpan?.DocumentIndex))
            {
                var output = _tree.Map(value);
                var id = Get(output, "id") is { } explicitId ? _tree.Text(explicitId) : DefinitionAuthoringCompiler.OutputId(name);
                if (!ids.Add(id)) throw _tree.Conflict(output);
            }
        }
        var configuration = _tree.Map(Get(root, "configuration"));
        if (_tree.Required.Count != 0 && (Get(configuration, "properties") is not CompositionMap fields ||
            _tree.Required.Any(k => !fields.Entries.ContainsKey(k)))) throw _tree.Invalid(Get(configuration, "required"));
    }

    private Definition Compile(CompositionMap root, AuthoringProjectEnrichment enrichment)
    {
        var map = DefinitionSourceMap.FromSyntax(root);
        byte[] bytes = CompositionNormalizer.WriteJson(root, _tree.Token);
        using var json = JsonDocument.Parse(bytes);
        var doc = new DefinitionAuthoringDocument(json.RootElement, bytes, map);
        _tree.Token.ThrowIfCancellationRequested();
        var result = DefinitionAuthoringCompiler.Compile(doc, _tree.Budget, enrichment.EnvTargets);
        _tree.Token.ThrowIfCancellationRequested();
        return result;
    }

    private void Fragment(CompositionMap root, CompositionMap body)
    {
        foreach (var (member, value) in body.Entries)
        {
            _tree.At = value.SourceSpan!.Value;
            var input = _tree.Map(value);
            switch (member)
            {
                case "configuration":
                    Configuration(root: root, input: input);
                    break;
                case "predicates":
                case "outputs":
                    _tree.Disjoint(target: _tree.Child(root, member), source: input);
                    break;
                case "presentation":
                    Presentation(root: root, input: input);
                    break;
                case "localization":
                    Localization(root: root, input: input);
                    break;
                default: throw _tree.Invalid(value);
            }
        }
    }

    private void Configuration(CompositionMap root, CompositionMap input)
    {
        foreach (var (name, section) in input.Entries)
        {
            var config = _tree.Map(Get(root, "configuration"));
            if (name == "required") Required(config, _tree.Seq(section));
            else if (name is "$defs" or "properties")
            {
                foreach (var (key, declaration) in _tree.Map(section).Entries)
                {
                    if (name == "properties" && Get(_tree.Map(declaration), "x-configurator") is CompositionMap meta
                        && Get(meta, "order") is { } rank) throw _tree.Invalid(rank);
                    _tree.Put(_tree.Child(config, name), key, declaration);
                }
            }
            else throw _tree.Invalid(section);
        }
    }

    private void Presentation(CompositionMap root, CompositionMap input)
    {
        foreach (var (key, items) in input.Entries)
        {
            if (key is not ("sections" or "journeys")) throw _tree.Invalid(items);
            var target = _tree.Items(_tree.Child(root, "presentation"), key);
            foreach (var item in _tree.Seq(items).Entries)
            {
                LayoutId(key, item);
                _tree.Append(target, item);
            }
        }
    }

    private void Localization(CompositionMap root, CompositionMap input)
    {
        foreach (var (key, locales) in input.Entries)
        {
            if (key != "translations") throw _tree.Invalid(locales);
            var translations = _tree.Child(_tree.Child(root, "localization"), key);
            foreach (var (locale, data) in _tree.Map(locales).Entries)
            {
                var translation = _tree.Child(translations, locale);
                foreach (var (part, entry) in _tree.Map(data).Entries)
                    if (part == "overrides") _tree.Disjoint(target: _tree.Child(translation, part), source: _tree.Map(entry));
                    else if (part == "direction") _tree.Put(translation, part, entry);
                    else throw _tree.Invalid(entry);
            }
        }
    }

    private void Required(CompositionMap config, CompositionSequence required)
    {
        var local = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in required.Entries)
        {
            string key = _tree.Text(item);
            if (!local.Add(key)) throw _tree.Conflict(item);
            if (_tree.Required.Add(key)) _tree.Append(_tree.Items(config, "required"), item);
        }
    }

    private void LayoutId(string key, CompositionNode item)
    {
        if (!_layout.TryGetValue(key, out var seen)) _layout.Add(key, seen = new(StringComparer.Ordinal));
        if (!seen.Add(_tree.Text(Get(_tree.Map(item), "id")))) throw _tree.Conflict(item);
        if (key == "sections" && Get(_tree.Map(item), "groups") is { } groups)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in _tree.Seq(groups).Entries)
                if (!ids.Add(_tree.Text(Get(_tree.Map(group), "id")))) throw _tree.Conflict(group);
        }
    }
}
