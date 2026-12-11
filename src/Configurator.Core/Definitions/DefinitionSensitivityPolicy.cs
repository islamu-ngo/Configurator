namespace Configurator.Core.Definitions;

/// <summary>One sensitivity floor for every workspace, projection and client.</summary>
public static class DefinitionSensitivityPolicy
{
    public static FieldSensitivity SensitivityOf(DefinitionNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return SensitivityOfNode(node);
    }

    private static FieldSensitivity SensitivityOfNode(DefinitionNode node)
    {
        if (node.Secret is not null || node.Keywords.TryGetProperty("writeOnly", out var writeOnly) && writeOnly.GetBoolean())
            return FieldSensitivity.Secret;
        FieldSensitivity native = node.Keywords.TryGetProperty("x-configurator", out var metadata)
            && metadata.TryGetProperty("sensitivity", out var sensitivity) ? sensitivity.GetString() switch
            {
                "public" => FieldSensitivity.Public,
                "secret" => FieldSensitivity.Secret,
                _ => FieldSensitivity.Sensitive
            } : FieldSensitivity.Sensitive;
        return (FieldSensitivity)Math.Max(val1: (int)native,
            val2: (int)(node.PresentationMetadata.SuggestedSource?.DependencyFloor ?? FieldSensitivity.Public));
    }

    public static bool DeclaresSecret(DefinitionNode node) => SensitivityOf(node) == FieldSensitivity.Secret;

    public static bool ContainsSecret(DefinitionNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return Search(node);

        static bool Search(DefinitionNode current) => SensitivityOfNode(current) == FieldSensitivity.Secret
            || current.Properties.Values.Any(Search) || current.Variants.Any(Search)
            || current.Items is not null && Search(current.Items)
            || current.AdditionalProperties is not null && Search(current.AdditionalProperties);
    }

    /// <summary>Returns the most restrictive classification in an admitted subtree.</summary>
    public static FieldSensitivity SubtreeSensitivity(DefinitionNode node)
    {
        FieldSensitivity sensitivity = SensitivityOf(node);
        foreach (DefinitionNode child in node.Properties.Values.Concat(node.Variants)
            .Concat(node.Items is null ? [] : new[] { node.Items })
            .Concat(node.AdditionalProperties is null ? [] : new[] { node.AdditionalProperties }))
        {
            if (sensitivity == FieldSensitivity.Secret)
                break;
            sensitivity = MostRestrictive(left: sensitivity, right: SubtreeSensitivity(child));
        }
        return sensitivity;
    }

    internal static FieldSensitivity MostRestrictive(FieldSensitivity left, FieldSensitivity right) =>
        (FieldSensitivity)Math.Max(val1: (int)left, val2: (int)right);
}
