namespace Configurator.Core.Definitions;

using System.Text.Json;
using Configurator.Core.Composition;

/// <summary>Checks typed replacements before semantic validation. An explicit JSON null is a supplied value.</summary>
public static class DefinitionAnswerAdmission
{
    public static bool AcceptsShape(DefinitionNode node, JsonElement? value)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (value is not { } typed || typed.ValueKind == JsonValueKind.Null && node.IsNullable) return true;
        return node.Type switch
        {
            DefinitionNodeType.Mapping => typed.ValueKind == JsonValueKind.Object,
            DefinitionNodeType.Sequence => typed.ValueKind == JsonValueKind.Array,
            _ => true
        };
    }

    public static bool FitsFieldBudget(int characters) => characters is >= 0 and <= CompositionLimits.DefaultScalarCharacters;

    /// <summary>
    /// Local declarations have named roots and scalar, record or list fields. The immutable snapshot
    /// already charged aggregate bytes, nodes, scalars and conflicting omissions once.
    /// </summary>
    public static bool AcceptsLocal(PreparationDefinition definition, AnswerSnapshot answers,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(answers);
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var (key, value) in answers.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!definition.Configuration.Properties.TryGetValue(key, out DefinitionNode? node) ||
                !AcceptsShape(node, value) || !FitsFieldBudget(value.ValueKind == JsonValueKind.String
                    ? value.GetString()!.Length : value.GetRawText().Length)) return false;
        }
        foreach (DefinitionPath path in answers.Omitted)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!AcceptsOmission(definition.Configuration, path, local: true)) return false;
        }
        return true;
    }

    internal static bool AcceptsOmission(DefinitionNode current, DefinitionPath path, bool local)
    {
        for (int index = 0; index < path.Segments.Count; index++)
        {
            if (current.Type == DefinitionNodeType.Mapping &&
                current.Properties.TryGetValue(path.Segments[index], out DefinitionNode? child))
                current = child;
            else if (current.Type == DefinitionNodeType.Mapping && current.AdditionalProperties is { } map)
                current = map;
            // A local list contains only scalars. A supplied row cannot also be omitted,
            // and an absent row has no editable coordinate.
            else if (!local && current.Type == DefinitionNodeType.Sequence && path.TryGetArrayIndex(index, out int row) &&
                row < CompositionLimits.DefaultSequenceEntries) current = current.Items!;
            else return false;
        }
        return true;
    }
}
