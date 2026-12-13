namespace Configurator.Presentation.Commands;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;

internal enum ContainerEditResult { Rejected, OmittedAbsentMember, Updated }

/// <summary>Edits only the proposed JSON tree. Admission, answer replacement and draft retirement belong to the caller.</summary>
internal readonly struct DefinitionContainerEdit(DefinitionFormModel form, IReadOnlyList<string> path,
    EditorCoordinates coordinates)
{
    internal static int MaximumMapEntries(DefinitionNode schema) =>
        schema.Keywords.TryGetProperty("maxProperties", out JsonElement maximum)
            ? maximum.GetInt32() : CompositionLimits.DefaultMappingEntries;

    internal static bool TryResetField(DefinitionFieldInput input, IReadOnlyList<string> fieldPath, out JsonElement? replacement)
    {
        replacement = null;
        if (fieldPath.Count <= 1 || input.Value is not { } supplied) return true;
        JsonNode? root = JsonNode.Parse(supplied.GetRawText());
        JsonNode? parent = FindResetParent(root, fieldPath);
        if (parent is JsonArray) return false;
        if (parent is JsonObject owner) owner.Remove(fieldPath[^1]);
        replacement = JsonSerializer.SerializeToElement(root);
        return true;
    }

    private static JsonNode? FindResetParent(JsonNode? parent, IReadOnlyList<string> fieldPath)
    {
        foreach (string segment in fieldPath.Skip(1).SkipLast(1))
        {
            if (parent is JsonObject mapping) parent = mapping[segment];
            else if (parent is JsonArray rows &&
                int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out int row) &&
                row >= 0 && row < rows.Count) parent = rows[row];
            else return null;
        }
        return parent;
    }

    internal ContainerEditResult Apply(JsonNode root, JsonElement? value)
    {
        JsonNode parent = root;
        int start = coordinates == EditorCoordinates.Field ? 1 : 0;
        for (int index = start; index < path.Count - 1; index++)
        {
            string segment = path[index];
            if (parent is JsonArray rows && Row(rows, segment) is { } item)
            {
                parent = item;
                continue;
            }
            if (parent is not JsonObject mapping) return ContainerEditResult.Rejected;
            if (mapping[segment] is null)
            {
                if (value is null) return MissingAncestorResult;
                if (!InsertAncestor(mapping, segment, index)) return ContainerEditResult.Rejected;
            }
            parent = mapping[segment]!;
        }
        return ReplaceMember(parent, value) ? ContainerEditResult.Updated : ContainerEditResult.Rejected;
    }

    private ContainerEditResult MissingAncestorResult => coordinates == EditorCoordinates.Field
        ? ContainerEditResult.OmittedAbsentMember : ContainerEditResult.Rejected;

    private static JsonNode? Row(JsonArray rows, string segment) =>
        int.TryParse(segment, out int row) && row >= 0 && row < rows.Count ? rows[row] : null;

    private bool InsertAncestor(JsonObject mapping, string segment, int depth)
    {
        if (!TryResolve(depth + 1, out DefinitionFormIndex.Node container) ||
            !CanInsertAncestor(mapping, segment, depth)) return false;
        bool sequence = coordinates == EditorCoordinates.Field
            ? container.Schema.Type == DefinitionNodeType.Sequence : container.Item is not null;
        mapping[segment] = sequence ? new JsonArray() : new JsonObject();
        return true;
    }

    private bool CanInsertAncestor(JsonObject mapping, string segment, int depth)
    {
        if (coordinates == EditorCoordinates.Field && mapping.ContainsKey(segment)) return true;
        if (!TryResolve(depth, out DefinitionFormIndex.Node owner)) return coordinates == EditorCoordinates.Field;
        return mapping.ContainsKey(segment) || mapping.Count < MaximumMapEntries(owner.Schema);
    }

    private bool ReplaceMember(JsonNode parent, JsonElement? value)
    {
        string segment = path[^1];
        if (parent is JsonObject mapping)
        {
            if (value is null) mapping.Remove(segment);
            else
            {
                if (!mapping.ContainsKey(segment) && TryResolve(path.Count - 1, out DefinitionFormIndex.Node owner) &&
                    mapping.Count >= MaximumMapEntries(owner.Schema)) return false;
                mapping[segment] = JsonNode.Parse(value.Value.GetRawText());
            }
            return true;
        }
        return ReplaceRow(parent, segment, value);
    }

    private static bool ReplaceRow(JsonNode parent, string segment, JsonElement? value)
    {
        if (parent is not JsonArray rows || !int.TryParse(segment, out int row) ||
            row < 0 || row >= rows.Count || value is null) return false;
        rows[row] = JsonNode.Parse(value.Value.GetRawText());
        return true;
    }

    private bool TryResolve(int depth, out DefinitionFormIndex.Node node)
    {
        string[] prefix = path.Take(depth).ToArray();
        return coordinates == EditorCoordinates.Field
            ? form.TryMetadataNode(prefix, out node, out _) : form.TryRootMetadata(prefix, out node, out _);
    }
}
