namespace Configurator.Core.Definitions;

using System.Text.Json;

using static Configurator.Core.Definitions.DefinitionValidator;

internal static class DefinitionValidationReferences
{
    internal static IEnumerable<string> SchemaReferences(DefinitionNode schema, string scope, DefinitionImportWork? work = null)
    {
        if (work is not null)
        {
            var charged = new List<string>();
            using var steps = ScanChargedReferences(schema, scope, charged);
            while (steps.MoveNext()) work.Visit();
            return DistinctReferences(charged);
        }
        if (schema.GetCachedReferences(scope) is { } cached) return cached;
        var references = new List<string>();
        foreach (JsonElement condition in NodeConditions(schema))
            references.AddRange(ScopedReferences(condition, scope));
        using var children = EnumerateReferenceChildren(schema, scope);
        while (children.MoveNext())
            references.AddRange(SchemaReferences(children.Current, scope));
        string[] result = DistinctReferences(references);
        schema.CacheReferences(scope, result);
        return result;
    }

    internal static async ValueTask<IEnumerable<string>> SchemaReferencesAsync(DefinitionNode schema, string scope,
        DefinitionImportWork? work = null)
    {
        if (work?.CooperativeYield is null) return SchemaReferences(schema, scope, work);
        var references = new List<string>();
        using var steps = ScanChargedReferences(schema, scope, references);
        while (steps.MoveNext()) await work.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
        return DistinctReferences(references);
    }

    private static IEnumerator<bool> ScanChargedReferences(DefinitionNode schema, string scope, List<string> references)
    {
        yield return true;
        foreach (JsonElement condition in NodeConditions(schema))
            foreach (DefinitionPath path in ConditionReferencePaths(condition, scope))
            {
                yield return true;
                if (path.Segments.Count != 0) references.Add(path.Segments[0]);
            }
        using var children = EnumerateReferenceChildren(schema, scope);
        while (children.MoveNext())
        {
            using var steps = ScanChargedReferences(children.Current, scope, references);
            while (steps.MoveNext()) yield return steps.Current;
        }
    }

    private static IEnumerator<DefinitionNode> EnumerateReferenceChildren(DefinitionNode schema, string scope)
    {
        foreach (DefinitionNode child in schema.Properties.Values) yield return child;
        foreach (DefinitionNode variant in schema.Variants) yield return variant;
        if (schema.AdditionalProperties is { } additional) yield return additional;
        if (scope == "root" && schema.Items is { } items) yield return items;
    }

    private static string[] DistinctReferences(List<string> references) =>
        references.Count == 0 ? [] : references.Distinct(StringComparer.Ordinal).ToArray();

    internal static IReadOnlyList<DefinitionPath> SchemaReferencePaths(DefinitionNode schema, DefinitionImportWork? work = null)
    {
        if (work is null && schema.GetCachedRootReferencePaths() is { } cached) return cached;
        var paths = new List<DefinitionPath>();
        using var nodes = EnumerateRootReferenceNodes(schema);
        while (nodes.MoveNext())
        {
            work?.Visit();
            AddRootReferencePaths(paths, nodes.Current);
        }
        DefinitionPath[] result = paths.ToArray();
        if (work is null) schema.CacheRootReferencePaths(result);
        return result;
    }

    internal static async ValueTask<IReadOnlyList<DefinitionPath>> SchemaReferencePathsAsync(DefinitionNode schema,
        DefinitionImportWork? work)
    {
        if (work?.CooperativeYield is null) return SchemaReferencePaths(schema, work);
        var paths = new List<DefinitionPath>();
        using var nodes = EnumerateRootReferenceNodes(schema);
        while (nodes.MoveNext())
        {
            await work.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
            AddRootReferencePaths(paths, nodes.Current);
        }
        return paths.ToArray();
    }

    private static IEnumerator<DefinitionNode> EnumerateRootReferenceNodes(DefinitionNode schema)
    {
        var pending = new Stack<DefinitionNode>();
        pending.Push(schema);
        while (pending.TryPop(out DefinitionNode? node))
        {
            yield return node;
            foreach (DefinitionNode child in node.Properties.Values) pending.Push(child);
            foreach (DefinitionNode variant in node.Variants) pending.Push(variant);
            if (node.Items is not null) pending.Push(node.Items);
            if (node.AdditionalProperties is not null) pending.Push(node.AdditionalProperties);
        }
    }

    private static void AddRootReferencePaths(List<DefinitionPath> paths, DefinitionNode node)
    {
        foreach (JsonElement condition in NodeConditions(node))
            paths.AddRange(ConditionReferencePaths(condition, "root"));
    }
}
