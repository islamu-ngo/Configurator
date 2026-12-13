namespace Configurator.Presentation;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Definitions;

internal enum EditorCoordinates { Field, Literal }

/// <summary>Resolves metadata and inherited protection against the same active branch and row as the editor.</summary>
internal readonly struct DefinitionEditorMetadata(DefinitionFormModel form, DefinitionFormIndex index,
    DefinitionEditingState editing)
{
    internal bool TryResolve(IReadOnlyList<string> path, EditorCoordinates coordinates,
        DefinitionValidationResult? validation, out DefinitionFormIndex.Node node,
        out bool inheritedSecret, out bool inheritedProtected)
    {
        node = index.Root;
        inheritedSecret = DefinitionSecretPolicy.IsSecret(node.Schema);
        inheritedProtected = false;
        if (coordinates == EditorCoordinates.Field)
        {
            inheritedProtected = DefinitionSecretPolicy.DeclaresProtected(node.Schema);
            if (path.Count == 0 || index.FindFieldId(path[0]) is not { } id) return false;
            node = index.Roots[id];
            if (path.Count == 1) return true;
        }

        var prefix = new List<string>();
        if (coordinates == EditorCoordinates.Field) prefix.Add(path[0]);
        while (prefix.Count < path.Count)
        {
            string segment = path[prefix.Count];
            inheritedSecret |= DefinitionSecretPolicy.IsSecret(node.Schema);
            inheritedProtected |= DefinitionSecretPolicy.DeclaresProtected(node.Schema);
            if (node.Variants.Count > 0)
            {
                if (SelectedBranch(node, prefix, coordinates, validation) is not { } selected) return false;
                node = selected;
                inheritedSecret |= DefinitionSecretPolicy.IsSecret(node.Schema);
                inheritedProtected |= DefinitionSecretPolicy.DeclaresProtected(node.Schema);
            }
            if (Child(node, segment, prefix, coordinates, validation) is not { } child) return false;
            node = child;
            prefix.Add(segment);
        }
        return true;
    }

    private DefinitionFormIndex.Node? SelectedBranch(DefinitionFormIndex.Node node, List<string> prefix,
        EditorCoordinates coordinates, DefinitionValidationResult? validation)
    {
        JsonElement? value = prefix.Count == 0 ? JsonSerializer.SerializeToElement(editing.Root)
            : Read(prefix, coordinates, validation);
        if (value is not { } supplied || DefinitionValidator.SelectVariant(node.Schema, supplied) is not { } branch)
            return null;
        return node.Variants.Single(candidate => ReferenceEquals(objA: candidate.Schema, objB: branch));
    }

    private DefinitionFormIndex.Node? Child(DefinitionFormIndex.Node node, string segment, IReadOnlyList<string> prefix,
        EditorCoordinates coordinates, DefinitionValidationResult? validation)
    {
        if (node.Item is not { } item)
            return node.Properties.TryGetValue(segment, out var property) ? property : node.Additional;
        if (!int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out int row) ||
            segment != row.ToString(CultureInfo.InvariantCulture) ||
            Read(prefix, coordinates, validation) is not { ValueKind: JsonValueKind.Array } rows ||
            row < 0 || row >= rows.GetArrayLength()) return null;
        return item;
    }

    private JsonElement? Read(IReadOnlyList<string> prefix, EditorCoordinates coordinates,
        DefinitionValidationResult? validation) =>
        coordinates == EditorCoordinates.Literal ? form.ReadRootValue(prefix, validation) : form.ReadEffectiveValue(prefix, validation);
}
