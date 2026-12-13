namespace Configurator.Core.Definitions;

using System.Text.Json;
using Configurator.Core.Composition;

/// <summary>Collects bounded child snapshots and validates their shape before a node is published.</summary>
internal sealed class DefinitionNodeShape
{
    internal SortedDictionary<string, DefinitionNode> Properties { get; } = new(StringComparer.Ordinal);
    internal SortedSet<string> Required { get; } = new(StringComparer.Ordinal);
    internal List<DefinitionNode> Variants { get; } = [];

    internal DefinitionNodeShape(DefinitionNodeType type, IEnumerable<KeyValuePair<string, DefinitionNode>>? properties,
        IEnumerable<string>? required, DefinitionNode? items, DefinitionNode? additionalProperties,
        IEnumerable<DefinitionNode>? variants)
    {
        CollectProperties(properties, required);
        CollectVariants(variants);
        if (type == DefinitionNodeType.Sequence != (items is not null)
            || type != DefinitionNodeType.Mapping && (Properties.Count != 0 || Required.Count != 0
                || additionalProperties is not null || Variants.Count != 0))
            throw new DefinitionException(DefinitionDiagnosticCodes.SchemaShape);
    }

    private void CollectProperties(IEnumerable<KeyValuePair<string, DefinitionNode>>? properties, IEnumerable<string>? required)
    {
        foreach ((string name, DefinitionNode child) in properties ?? [])
        {
            if (Properties.Count == CompositionLimits.DefaultMappingEntries)
                throw new DefinitionException(DefinitionDiagnosticCodes.SchemaLimit);
            ArgumentNullException.ThrowIfNull(name);
            ArgumentNullException.ThrowIfNull(child);
            DefinitionProfile.ValidateScalar(name);
            if (!Properties.TryAdd(name, child)) throw new DefinitionException(DefinitionDiagnosticCodes.SchemaDuplicate);
        }
        foreach (string name in required ?? [])
            if (!Properties.ContainsKey(name) || !Required.Add(name))
                throw new DefinitionException(DefinitionDiagnosticCodes.SchemaRequired);
    }

    private void CollectVariants(IEnumerable<DefinitionNode>? variants)
    {
        foreach (DefinitionNode variant in variants ?? [])
        {
            ArgumentNullException.ThrowIfNull(variant);
            if (Variants.Count == CompositionLimits.DefaultSequenceEntries)
                throw new DefinitionException(DefinitionDiagnosticCodes.SchemaLimit);
            if (variant.Type != DefinitionNodeType.Mapping) throw new DefinitionException(DefinitionDiagnosticCodes.SchemaVariant);
            Variants.Add(variant);
        }
    }

    internal bool ContainsOptionalProperty(IReadOnlySet<string> required)
    {
        foreach ((string name, DefinitionNode child) in Properties)
        {
            bool isBasic = child.Keywords.TryGetProperty("x-configurator", out JsonElement childExtension)
                && childExtension.TryGetProperty("detail", out JsonElement detail)
                && detail.ValueKind == JsonValueKind.String
                && string.Equals(a: detail.GetString(), b: "basic", StringComparison.Ordinal);
            if ((!required.Contains(name) && !isBasic) || child.HasOptionalDescendant) return true;
        }
        return false;
    }

    internal string? ResolveDiscriminator(DefinitionNode? additionalProperties)
    {
        if (Variants.Count == 0) return null;
        if (Variants.Count is < 2 or > 16 || Properties.Count != 0 || additionalProperties is not null)
            throw new DefinitionException(DefinitionDiagnosticCodes.SchemaVariant);
        string[] candidates = Variants[0].Required.Where(IsDiscriminator).ToArray();
        if (candidates.Length != 1) throw new DefinitionException(DefinitionDiagnosticCodes.SchemaDiscriminator);
        return candidates[0];
    }

    private bool IsDiscriminator(string name)
    {
        var constants = new HashSet<string>(StringComparer.Ordinal);
        DefinitionNodeType? kind = null;
        foreach (DefinitionNode variant in Variants)
        {
            if (variant.IsNullable || variant.AdditionalProperties is not null || variant.Variants.Count != 0 ||
                !variant.RequiredSet.Contains(name) || !variant.Properties.TryGetValue(name, out DefinitionNode? property) ||
                !HasDistinctConstant(property, kind, constants)) return false;
            kind = property.Type;
        }
        return true;
    }

    private static bool HasDistinctConstant(DefinitionNode property, DefinitionNodeType? kind, HashSet<string> constants) =>
        !property.IsNullable && property.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)
        && property.Keywords.TryGetProperty("const", out JsonElement value)
        && value.ValueKind != JsonValueKind.Null && (!kind.HasValue || property.Type == kind)
        && constants.Add(value.GetRawText());

    internal (int ExpandedNodes, int ScalarCharacters, int Depth) Measure(DefinitionNode? items, DefinitionNode? additionalProperties)
    {
        int expandedNodes = 1;
        int depth = 1;
        int scalarCharacters = Properties.Keys.Sum(name => name.Length);
        foreach (DefinitionNode child in Properties.Values.Concat(Variants)
            .Concat(items is null ? [] : new[] { items })
            .Concat(additionalProperties is null ? [] : new[] { additionalProperties }))
        {
            expandedNodes += child.ExpandedNodes;
            scalarCharacters += child.ScalarCharacters;
            depth = Math.Max(val1: depth, val2: child.Depth + 1);
            if (expandedNodes > CompositionLimits.DefaultNormalizedNodes
                || scalarCharacters > CompositionLimits.DefaultAggregateScalarCharacters
                || depth > CompositionLimits.DefaultNestingDepth)
                throw new DefinitionException(DefinitionDiagnosticCodes.SchemaLimit);
        }
        if (scalarCharacters > CompositionLimits.DefaultAggregateScalarCharacters)
            throw new DefinitionException(DefinitionDiagnosticCodes.SchemaLimit);
        return (expandedNodes, scalarCharacters, depth);
    }
}
