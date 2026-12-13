namespace Configurator.Core.Definitions;

using System.Text.Json;

/// <summary>Selects admitted top-level fields without creating a partial definition.</summary>
public static class DefinitionTagView
{
    /// <summary>A tag on a nested node selects its containing named top-level field.</summary>
    public static IReadOnlySet<string> Select(PreparationDefinition definition, string tag)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!DefinitionTags.IsSlug(tag)) throw new DefinitionException(DefinitionDiagnosticCodes.TagInvalid);
        DefinitionNode root = definition.Configuration;
        if (root.Variants.Count != 0 && ContainsTag(root, tag))
            throw new DefinitionException(DefinitionDiagnosticCodes.TagViewIncoherent);
        bool all = root.PresentationMetadata.Tags.Contains(tag, StringComparer.Ordinal);
        return root.Properties.Where(property => all || ContainsTag(property.Value, tag))
            .Select(property => property.Key).ToHashSet(StringComparer.Ordinal);
    }

    internal static IReadOnlySet<string> CloseSchema(DefinitionNode root, IReadOnlySet<string> selected) =>
        new SchemaClosure(root).Resolve(selected);

    private sealed class SchemaClosure(DefinitionNode root)
    {
        private readonly HashSet<string> _included = new(StringComparer.Ordinal);
        private readonly Queue<string> _pending = new();

        internal HashSet<string> Resolve(IReadOnlySet<string> selected)
        {
            if (selected.Count == 0) return _included;
            foreach (string name in selected.Concat(root.Required)) Include(name);
            IncludeRootReferences(root);
            IncludeGuardInputs(root.Keywords);
            IncludeDependencies(root.Keywords);
            if (root.Keywords.TryGetProperty("minProperties", out JsonElement minimum) && _included.Count < minimum.GetInt32())
                throw new DefinitionException(DefinitionDiagnosticCodes.TagViewIncoherent);
            return _included;
        }

        private void IncludeGuardInputs(JsonElement keywords)
        {
            if (!keywords.TryGetProperty("if", out JsonElement guard)) return;
            if (guard.TryGetProperty("properties", out JsonElement tests))
                foreach (JsonProperty test in tests.EnumerateObject()) Include(test.Name);
            if (guard.TryGetProperty("required", out JsonElement presence)) IncludeNames(presence);
            IncludeNames(keywords.GetProperty("then").GetProperty("required"));
            if (keywords.TryGetProperty("else", out JsonElement alternative))
                IncludeNames(alternative.GetProperty("required"));
        }

        private void IncludeDependencies(JsonElement keywords)
        {
            var descendants = new Stack<DefinitionNode>();
            while (_pending.TryDequeue(out string? name))
            {
                if (keywords.TryGetProperty("dependentRequired", out JsonElement dependencies)
                    && dependencies.TryGetProperty(name, out JsonElement required))
                    IncludeNames(required);
                descendants.Push(root.Properties[name]);
                while (descendants.TryPop(out DefinitionNode? node))
                {
                    if (node.Variants.Count != 0)
                        throw new DefinitionException(DefinitionDiagnosticCodes.TagViewIncoherent); // Variant identity requires discriminator literals.
                    IncludeRootReferences(node);
                    PushChildren(node, descendants);
                }
            }
        }

        private void Include(string name)
        {
            if (root.Properties.ContainsKey(name) && _included.Add(name)) _pending.Enqueue(name);
        }

        private void IncludeNames(JsonElement names)
        {
            foreach (JsonElement member in names.EnumerateArray()) Include(member.GetString()!);
        }

        private void IncludePath(DefinitionPath path)
        {
            if (path.Segments.Count != 0) Include(path.Segments[0]);
        }

        private void IncludeCondition(JsonElement condition)
        {
            foreach (DefinitionPath path in DefinitionValidator.ConditionReferencePaths(condition, "root")) IncludePath(path);
        }

        private void IncludeRootReferences(DefinitionNode node)
        {
            // Item references stay within the retained container. Root references can cross into another field.
            foreach (JsonElement condition in DefinitionValidator.NodeConditions(node)) IncludeCondition(condition);
            if (node.PresentationMetadata.SuggestedSource is { } source)
            {
                if (source.RetainedLocation is { } retained) IncludePath(retained);
                else foreach (var path in source.Expression!.References) IncludePath(path);
                if (source.When is { } when) IncludeCondition(when);
            }
            foreach (DefinitionConstraint constraint in node.Constraints)
            {
                IncludeCondition(constraint.Assertion);
                if (constraint.When is { } when) IncludeCondition(when);
                foreach (DefinitionPath target in constraint.Targets) IncludePath(target);
            }
        }
    }

    private static bool ContainsTag(DefinitionNode root, string tag)
    {
        var pending = new Stack<DefinitionNode>();
        pending.Push(root);
        while (pending.TryPop(out DefinitionNode? node))
        {
            if (node.PresentationMetadata.Tags.Contains(tag, StringComparer.Ordinal)) return true;
            PushChildren(node, pending);
        }
        return false;
    }

    private static void PushChildren(DefinitionNode node, Stack<DefinitionNode> pending)
    {
        foreach (DefinitionNode child in node.Properties.Values) pending.Push(child);
        foreach (DefinitionNode branch in node.Variants) pending.Push(branch);
        if (node.Items is { } items) pending.Push(items);
        if (node.AdditionalProperties is { } map) pending.Push(map);
    }
}
