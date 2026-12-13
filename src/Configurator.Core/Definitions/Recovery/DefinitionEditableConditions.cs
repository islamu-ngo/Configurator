namespace Configurator.Core.Definitions;

using System.Text.Json;

/// <summary>Tracks controller dependencies and rejects guards that transitively depend on private nodes.</summary>
internal sealed class DefinitionEditableConditions(PreparationDefinition definition, CancellationToken cancellationToken)
{
    private readonly Dictionary<DefinitionNode, bool> _sensitivity = new(ReferenceEqualityComparer.Instance);
    internal HashSet<DefinitionPath> Controllers { get; } = [];

    internal void CollectDeployment(DefinitionValidationResult validation)
    {
        if (validation.ConfigurationContext is not null && definition.Deployment is { } deployment)
        {
            Controllers.Add(deployment.RecipePath);
            Controllers.Add(deployment.ScopePath);
            if (deployment.When is { } condition) CollectReferences(condition);
        }
    }

    internal bool Declared(DefinitionPath path, bool encoded, out bool publicConditions)
    {
        publicConditions = true;
        DefinitionNode ancestor = definition.Configuration;
        foreach (string segment in path.Segments)
        {
            CollectSchemaCondition(ancestor);
            if (encoded) publicConditions &= DefinitionValidator.NodeConditions(ancestor).All(PublicCondition);
            if (ancestor.Variants.Count != 0 || ancestor.Type != DefinitionNodeType.Mapping ||
                !ancestor.Properties.TryGetValue(segment, out DefinitionNode? child)) return false;
            ancestor = child;
        }
        CollectSchemaCondition(ancestor);
        return true;
    }

    internal bool PublicGuard(JsonElement operation) =>
        !operation.TryGetProperty("when", out var guard) || PublicCondition(guard);

    private bool PublicCondition(JsonElement guard)
    {
        var pending = new Queue<JsonElement>();
        var checkedPaths = new HashSet<DefinitionPath>();
        pending.Enqueue(guard);
        while (pending.TryDequeue(out var predicate))
            foreach (var reference in DefinitionValidator.EnumerateConditionReferences(predicate))
            {
                if (!reference.GetProperty("scope").ValueEquals("root")) return false;
                var path = DefinitionPath.Parse(reference.GetProperty("path").GetString()!);
                if (!checkedPaths.Add(path)) continue;
                if (!EnqueuePublicConditions(path, pending)) return false;
            }
        return true;
    }

    private bool EnqueuePublicConditions(DefinitionPath path, Queue<JsonElement> pending)
    {
        var node = DefinitionImportProjection.SourceNode(definition.Configuration, path, out _, out bool publicPath);
        if (!publicPath || node is null || node.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)
            return false;
        var ancestor = definition.Configuration;
        foreach (var condition in DefinitionValidator.NodeConditions(ancestor)) pending.Enqueue(condition);
        foreach (string segment in path.Segments)
        {
            if (!ancestor.Properties.TryGetValue(segment, out ancestor!)) return false;
            foreach (var condition in DefinitionValidator.NodeConditions(ancestor)) pending.Enqueue(condition);
        }
        return true;
    }

    internal bool PublicTree(DefinitionNode node)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_sensitivity.TryGetValue(node, out bool isPublic)) return isPublic;
        isPublic = FieldDefinition.SensitivityOf(node) == FieldSensitivity.Public &&
            DefinitionValidator.NodeConditions(node).All(PublicCondition) &&
            node.Properties.Values.All(PublicTree) && node.Variants.All(PublicTree) &&
            (node.Items is null || PublicTree(node.Items)) &&
            (node.AdditionalProperties is null || PublicTree(node.AdditionalProperties));
        _sensitivity.Add(node, isPublic);
        return isPublic;
    }

    private void CollectSchemaCondition(DefinitionNode node)
    {
        foreach (JsonElement condition in DefinitionValidator.NodeConditions(node)) CollectReferences(condition);
    }

    internal void CollectProjectionConditions(JsonElement operation)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (operation.TryGetProperty("when", out JsonElement condition)) CollectReferences(condition);
        switch (operation.GetProperty("op").GetString())
        {
            case "object":
                foreach (JsonProperty member in operation.GetProperty("members").EnumerateObject())
                    CollectProjectionConditions(member.Value);
                break;
            case "list":
                foreach (JsonElement item in operation.GetProperty("items").EnumerateArray())
                    CollectProjectionConditions(item);
                break;
            case "repeat": CollectProjectionConditions(operation.GetProperty("item")); break;
        }
    }

    private void CollectReferences(JsonElement condition)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var reference in DefinitionValidator.EnumerateConditionReferences(condition))
        {
            if (!reference.GetProperty("scope").ValueEquals("root")) continue;
            DefinitionPath path = DefinitionPath.Parse(reference.GetProperty("path").GetString()!);
            if (!Controllers.Add(path)) continue;
            // A controller's own applicability can change the captured scope too.
            for (int count = 0; count <= path.Segments.Count; count++)
            {
                DefinitionNode? node = DefinitionImportProjection.SourceNode(definition.Configuration,
                    DefinitionPath.FromSegments(path.Segments.Take(count)), out _, out _);
                if (node is not null) CollectSchemaCondition(node);
            }
        }
    }
}
