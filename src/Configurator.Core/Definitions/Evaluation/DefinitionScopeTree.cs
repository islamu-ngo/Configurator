namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;

/// <summary>Concrete schema locations and row counts for one scope evaluation. Validation owns effective values.</summary>
internal sealed class DefinitionScopeTree(CompositionBudget budget, CancellationToken cancellationToken)
{
    private readonly Dictionary<DefinitionPath, DefinitionNode> _schemas = [];
    private readonly Dictionary<DefinitionPath, List<DefinitionPath>> _children = [];
    private readonly Dictionary<DefinitionPath, int> _rowCounts = [];

    internal void Index(DefinitionNode configuration, DefinitionEvaluationInput answers)
    {
        var root = new JsonObject();
        foreach ((string name, JsonElement supplied) in answers.Values)
            root.Add(name, JsonNode.Parse(supplied.GetRawText()));
        Index(configuration, DefinitionPath.Parse(""),
            JsonSerializer.SerializeToElement(root, CoreJsonContext.Default.JsonObject), answers);
    }

    internal DefinitionNode? Schema(DefinitionPath path) => _schemas.GetValueOrDefault(path);

    internal IReadOnlyList<DefinitionPath> Children(DefinitionPath path) =>
        _children.TryGetValue(path, out var children) ? children : [];

    internal int RowCount(DefinitionPath path) => _rowCounts.GetValueOrDefault(path);

    internal DefinitionPath? ItemLocation(DefinitionPath path)
    {
        for (int count = path.Segments.Count - 1; count > 0; count--)
        {
            DefinitionPath parent = DefinitionPath.FromSegments(path.Segments.Take(count - 1));
            if (Schema(parent)?.Type == DefinitionNodeType.Sequence)
                return DefinitionPath.FromSegments(path.Segments.Take(count));
        }
        return null;
    }

    internal void Charge(DefinitionPath path)
    {
        cancellationToken.ThrowIfCancellationRequested();
        budget.Node(path.Segments.Count + 1);
    }

    private void Index(DefinitionNode schema, DefinitionPath path, JsonElement? supplied, DefinitionEvaluationInput answers)
    {
        Charge(path);
        supplied = answers.Omitted.Contains(path) ? null : supplied ?? InitialValue(schema);
        _schemas[path] = schema;
        if (path.Segments.Count > 0) RegisterChild(path);
        if (supplied is { } value)
            _rowCounts[path] = value.ValueKind == JsonValueKind.Array ? value.GetArrayLength() : 0;
        if (schema.Variants.Count == 0) IndexChildren(schema, path, supplied, answers);
        else if (supplied is { } variant && DefinitionValidator.SelectVariant(schema, variant) is { } branch)
            Index(branch, path, supplied, answers);
    }

    private static JsonElement? InitialValue(DefinitionNode schema) =>
        schema.Keywords.TryGetProperty("x-configurator", out var metadata)
        && metadata.TryGetProperty("initialValue", out var initial) ? initial : null;

    private void RegisterChild(DefinitionPath path)
    {
        DefinitionPath parent = DefinitionPath.FromSegments(path.Segments.SkipLast(1));
        if (!_children.TryGetValue(parent, out var children)) _children.Add(parent, children = []);
        if (!children.Contains(path)) children.Add(path);
    }

    private void IndexChildren(DefinitionNode schema, DefinitionPath path, JsonElement? supplied, DefinitionEvaluationInput answers)
    {
        IndexProperties(schema, path, supplied, answers);
        if (schema.Items is { } item && supplied is { ValueKind: JsonValueKind.Array } sequence)
            for (int index = 0; index < sequence.GetArrayLength(); index++)
                Index(item, DefinitionPath.FromSegments(path.Segments.Append(index.ToString(CultureInfo.InvariantCulture))), sequence[index], answers);
        if (schema.AdditionalProperties is { } map && supplied is { ValueKind: JsonValueKind.Object } entries)
            foreach (JsonProperty entry in entries.EnumerateObject())
                if (!schema.Properties.ContainsKey(entry.Name)) Index(map,
                    DefinitionPath.FromSegments(path.Segments.Append(entry.Name)), entry.Value, answers);
    }

    private void IndexProperties(DefinitionNode schema, DefinitionPath path, JsonElement? supplied, DefinitionEvaluationInput answers)
    {
        foreach ((string name, DefinitionNode child) in schema.Properties)
        {
            JsonElement? childValue = supplied is { ValueKind: JsonValueKind.Object } mapping
                && mapping.TryGetProperty(name, out var member) ? member : null;
            Index(child, DefinitionPath.FromSegments(path.Segments.Append(name)), childValue, answers);
        }
    }
}
