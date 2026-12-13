namespace Configurator.Presentation;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Definitions;

/// <summary>Translates private keys to positional correction coordinates and back inside the current workspace.</summary>
internal readonly struct DefinitionCorrectionCoordinates(
    DefinitionFormModel form, DefinitionFormIndex? index, DefinitionEditingState editing)
{
    internal DefinitionDiagnostic ForField(DefinitionDiagnostic diagnostic)
    {
        if (diagnostic.FieldId.Length == 0) return diagnostic;
        var prefix = new List<string> { diagnostic.FieldId };
        DefinitionCorrectionLocation location = Describe(prefix, diagnostic.RelativePath, EditorCoordinates.Field);
        return new(code: diagnostic.Code, fieldId: diagnostic.FieldId, location);
    }

    internal DefinitionDiagnostic ForRoot(string[] path) =>
        new(code: "input-type-invalid", fieldId: "", Describe([], path, EditorCoordinates.Literal));

    private DefinitionCorrectionLocation Describe(List<string> prefix, IReadOnlyList<string> path,
        EditorCoordinates coordinates)
    {
        var segments = new List<DefinitionLocationSegment>();
        foreach (string name in path)
        {
            if (OwnerSchema(prefix, coordinates) is not { } schema ||
                DescribeSegment(schema, prefix, name, coordinates) is not { } segment) break;
            segments.Add(segment);
            prefix.Add(name);
        }
        return new(form.InputRevision, segments);
    }

    private DefinitionNode? OwnerSchema(List<string> prefix, EditorCoordinates coordinates)
    {
        bool found = coordinates == EditorCoordinates.Literal
            ? form.TryRootMetadata(prefix, out DefinitionFormIndex.Node owner, out _)
            : form.TryMetadataNode(prefix, out owner, out _);
        if (!found) return null;
        DefinitionNode schema = owner.Schema;
        if (schema.Variants.Count == 0) return schema;
        return Current(prefix, coordinates) is { } supplied ? DefinitionValidator.SelectVariant(schema, supplied) : null;
    }

    private JsonElement? Current(List<string> prefix, EditorCoordinates coordinates)
    {
        if (coordinates == EditorCoordinates.Field) return form.ReadEffectiveValue(prefix);
        return prefix.Count == 0 ? JsonSerializer.SerializeToElement(editing.Root) : form.ReadRootValue(prefix);
    }

    private DefinitionLocationSegment? DescribeSegment(DefinitionNode schema, List<string> prefix, string name,
        EditorCoordinates coordinates)
    {
        if (coordinates == EditorCoordinates.Field && schema.Items is not null &&
            int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int fieldRow))
            return DefinitionLocationSegment.ArrayRow(fieldRow);
        if (schema.Properties.ContainsKey(name)) return DefinitionLocationSegment.Property(name);
        if (coordinates == EditorCoordinates.Literal && schema.Items is not null && int.TryParse(name, out int rootRow))
            return DefinitionLocationSegment.ArrayRow(rootRow);
        return DescribeMapKey(schema, prefix, name, coordinates);
    }

    private DefinitionLocationSegment? DescribeMapKey(DefinitionNode schema, List<string> prefix, string name,
        EditorCoordinates coordinates)
    {
        if (schema.AdditionalProperties is null || Current(prefix, coordinates) is not { ValueKind: JsonValueKind.Object } mapping)
            return null;
        int ordinal = Array.IndexOf(MapNames(schema, mapping), name);
        return ordinal < 0 ? null : DefinitionLocationSegment.MapEntry(ordinal);
    }

    private static string[] MapNames(DefinitionNode schema, JsonElement mapping) =>
        mapping.EnumerateObject().Select(property => property.Name)
            .Where(name => !schema.Properties.ContainsKey(name)).ToArray();

    internal bool TryResolve(string fieldId, DefinitionCorrectionLocation location,
        DefinitionValidationResult validation, out IReadOnlyList<string> path)
    {
        path = [];
        FieldDefinition? field = null;
        if (fieldId.Length > 0)
        {
            field = FindField(fieldId, validation);
            if (field is null) return false;
            if (location.Segments.Count == 0)
            {
                path = RootPath(field);
                return true;
            }
        }
        var resolved = new List<string>(location.Segments.Count + 1);
        path = resolved;
        if (field is not null) resolved.Add(field.Name);
        foreach (DefinitionLocationSegment segment in location.Segments)
            if (!TryAppend(resolved, segment, validation)) return false;
        if (!form.TryRootMetadata(resolved, out _, out _, validation)) return false;
        if (fieldId.Length > 0 && form.TryOrdinaryRootPath(resolved, out string[] ordinary)) path = ordinary;
        return true;
    }

    private FieldDefinition? FindField(string fieldId, DefinitionValidationResult validation)
    {
        // Root variant fields belong to the selected branch, outside the fixed editor index.
        DefinitionFieldId? id = index?.FindFieldId(fieldId);
        if (id is null && !DefinitionFieldId.TryParse(fieldId, out id)) return null;
        return validation.FindField(id)?.Definition;
    }

    private IReadOnlyList<string> RootPath(FieldDefinition field) =>
        index is not null && index.FieldPositions.ContainsKey(field.Id) ? index.RootPaths[field.Id] : [field.Name];

    private bool TryAppend(List<string> resolved, DefinitionLocationSegment segment, DefinitionValidationResult validation)
    {
        if (segment.Kind == DefinitionLocationSegmentKind.Property)
            resolved.Add(segment.PropertyName!);
        else if (segment.Kind == DefinitionLocationSegmentKind.ArrayRow)
            resolved.Add(segment.Index!.Value.ToString(CultureInfo.InvariantCulture));
        else
            return TryAppendMapKey(resolved, segment, validation);
        return true;
    }

    private bool TryAppendMapKey(List<string> resolved, DefinitionLocationSegment segment, DefinitionValidationResult validation)
    {
        if (!form.TryRootMetadata(resolved, out DefinitionFormIndex.Node owner, out _, validation) ||
            !validation.TryGetEffectiveValue(DefinitionPath.FromSegments(resolved), out JsonElement mapping) ||
            mapping.ValueKind != JsonValueKind.Object) return false;
        if (owner.Variants.Count > 0 && DefinitionValidator.SelectVariant(owner.Schema, mapping) is { } branch)
            owner = owner.Variants.Single(candidate => ReferenceEquals(objA: candidate.Schema, objB: branch));
        string[] names = mapping.EnumerateObject().Select(property => property.Name)
            .Where(name => !owner.Properties.ContainsKey(name)).ToArray();
        if (segment.Index is not { } ordinal || ordinal >= names.Length) return false;
        resolved.Add(names[ordinal]);
        return true;
    }
}
