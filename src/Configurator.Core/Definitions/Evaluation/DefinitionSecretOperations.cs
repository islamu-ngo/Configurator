namespace Configurator.Core.Definitions;

using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>Pure secret-target eligibility and immutable answer transformations; callers retain custody and operation authority.</summary>
public static class DefinitionSecretOperations
{
    /// <summary>Resolves a local generation target using validation and omissions from the same immutable answer state.</summary>
    public static DefinitionNode? Resolve(PreparationDefinition definition, IEnumerable<DefinitionPath> omissions,
        DefinitionValidationResult validation, DefinitionPath path, out DefinitionLocationSegment[] location)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(omissions);
        ArgumentNullException.ThrowIfNull(validation);
        ArgumentNullException.ThrowIfNull(path);
        location = [];
        if (path.Segments.Count == 0) return null;
        if (omissions.Any(omitted => omitted.Segments.Count < path.Segments.Count && omitted.IsPrefixOf(path))) return null;

        var segments = new List<DefinitionLocationSegment>();
        DefinitionNode? schema = definition.Configuration;
        JsonElement value = JsonSerializer.SerializeToElement(validation.Values);
        for (int index = 0; index <= path.Segments.Count; index++)
        {
            schema = WritableVariant(schema, value);
            if (schema is null) return null;
            if (index == path.Segments.Count)
            {
                location = segments.ToArray();
                return IsActiveTarget(schema, validation, path.Segments[0], segments) ? schema : null;
            }
            schema = schema.Type == DefinitionNodeType.Mapping
                ? Property(schema, validation, path.Segments[index], index, segments, ref value)
                : Item(schema, path, index, segments, ref value);
            if (schema is null) return null;
        }
        return null;
    }

    private static DefinitionNode? WritableVariant(DefinitionNode schema, JsonElement value)
    {
        if (ReadOnly(schema)) return null;
        if (schema.Variants.Count == 0) return schema;
        var variant = DefinitionValidator.SelectVariant(schema, value);
        return variant is null || ReadOnly(variant) ? null : variant;

        static bool ReadOnly(DefinitionNode schema) =>
            schema.Keywords.TryGetProperty("readOnly", out JsonElement value) && value.ValueKind == JsonValueKind.True;
    }

    private static bool IsActiveTarget(DefinitionNode schema, DefinitionValidationResult validation, string root,
        List<DefinitionLocationSegment> segments)
    {
        string fieldId = validation.Fields.FirstOrDefault(field => field.Definition.Name == root)?.Id.ToString() ?? "";
        return schema.Secret is { Acquisition: DefinitionSecretAcquisition.Local, Generation: not null }
            && validation.Nodes.Any(state => state.FieldId == fieldId
                && state.Location.Segments.SequenceEqual(segments) && state.IsActive);
    }

    private static DefinitionNode? Property(DefinitionNode schema, DefinitionValidationResult validation,
        string segment, int index, List<DefinitionLocationSegment> segments, ref JsonElement value)
    {
        bool declared = schema.Properties.TryGetValue(segment, out DefinitionNode? child);
        if (!declared) child = schema.AdditionalProperties;
        if (child is null) return null;
        if (!declared)
        {
            if (value.ValueKind != JsonValueKind.Object) return null;
            string[] keys = value.EnumerateObject().Where(member => !schema.Properties.ContainsKey(member.Name))
                .Select(member => member.Name).ToArray();
            int ordinal = Array.IndexOf(keys, segment);
            if (ordinal < 0) return null;
            segments.Add(DefinitionLocationSegment.MapEntry(ordinal));
        }
        else if (index > 0) segments.Add(DefinitionLocationSegment.Property(segment));
        if (index == 0) validation.Values.TryGetValue(segment, out value);
        else value = value.ValueKind == JsonValueKind.Object && value.TryGetProperty(segment, out JsonElement member) ? member : default;
        return child;
    }

    private static DefinitionNode? Item(DefinitionNode schema, DefinitionPath path, int index,
        List<DefinitionLocationSegment> segments, ref JsonElement value)
    {
        if (schema.Type != DefinitionNodeType.Sequence || schema.Items is null
            || value.ValueKind != JsonValueKind.Array || !path.TryGetArrayIndex(index, out int row)
            || row >= value.GetArrayLength()) return null;
        value = value[row];
        segments.Add(DefinitionLocationSegment.ArrayRow(row));
        return schema.Items;
    }

    /// <summary>Creates a new snapshot for an eligible target, retaining unrelated answers and omissions.</summary>
    public static AnswerSnapshot Replace(AnswerSnapshot answers, DefinitionValidationResult validation,
        DefinitionPath path, JsonElement value)
    {
        ArgumentNullException.ThrowIfNull(answers);
        ArgumentNullException.ThrowIfNull(validation);
        ArgumentNullException.ThrowIfNull(path);
        if (path.Segments.Count == 0 || value.ValueKind == JsonValueKind.Undefined)
            throw new DefinitionException(DefinitionDiagnosticCodes.SecretTargetInvalid);
        JsonNode root = JsonSerializer.SerializeToNode(answers.Values)!;
        JsonNode parent = root;
        for (int index = 0; index < path.Segments.Count - 1; index++)
            parent = Descend(parent, validation, path, index);
        JsonNode? replacement = JsonNode.Parse(value.GetRawText());
        if (parent is JsonObject obj) obj[path.Segments[^1]] = replacement;
        else if (parent is JsonArray sequence && path.TryGetArrayIndex(path.Segments.Count - 1, out int row) && row < sequence.Count)
            sequence[row] = replacement;
        else throw new DefinitionException(DefinitionDiagnosticCodes.SecretTargetInvalid);
        return new(checked(answers.InputRevision + 1), root.AsObject().ToDictionary(item => item.Key,
            item => JsonSerializer.SerializeToElement(item.Value), StringComparer.Ordinal),
            answers.Omitted.Where(omitted => !path.IsPrefixOf(omitted)));
    }

    private static JsonNode Descend(JsonNode parent, DefinitionValidationResult validation, DefinitionPath path, int index)
    {
        if (parent is JsonArray array && path.TryGetArrayIndex(index, out int row) && row < array.Count && array[row] is { } item)
            return item;
        if (parent is not JsonObject mapping) throw new DefinitionException(DefinitionDiagnosticCodes.SecretTargetInvalid);
        string segment = path.Segments[index];
        if (!mapping.TryGetPropertyValue(segment, out JsonNode? child))
        {
            child = validation.TryGetEffectiveValue(DefinitionPath.FromSegments(path.Segments.Take(index + 1)), out JsonElement effective)
                ? JsonNode.Parse(effective.GetRawText()) : new JsonObject();
            mapping[segment] = child;
        }
        return child ?? throw new DefinitionException(DefinitionDiagnosticCodes.SecretTargetInvalid);
    }
}
