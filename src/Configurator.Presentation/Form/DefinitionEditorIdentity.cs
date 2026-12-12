namespace Configurator.Presentation;

using System.Globalization;
using System.Text;
using System.Text.Json;

/// <summary>Builds a stable editor token using branch and row identities instead of answer values.</summary>
internal readonly struct DefinitionEditorIdentity(DefinitionFormModel form, DefinitionEditingState editing)
{
    internal string Resolve(string identity, IReadOnlyList<string> path, bool root, EditorCoordinates coordinates)
    {
        var prefix = root ? new List<string>() : new List<string> { path[0] };
        foreach (string segment in root ? path : path.Skip(1))
        {
            bool hasOwner = coordinates == EditorCoordinates.Field
                ? form.TryMetadataNode(prefix, out DefinitionFormIndex.Node owner, out _)
                : form.TryRootMetadata(prefix, out owner, out _);
            if (hasOwner && owner.Variants.Count > 0)
                identity += "-branch-" + editing.BranchIdentity(identity).ToString(CultureInfo.InvariantCulture);
            if (hasOwner && owner.Item is not null && Read(prefix, coordinates) is { ValueKind: JsonValueKind.Array } rows)
                identity += "-row-" + editing.RowIdentity(identity, count: rows.GetArrayLength(),
                    index: int.Parse(segment, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture);
            else identity += "-key-" + Convert.ToHexString(Encoding.UTF8.GetBytes(segment));
            prefix.Add(segment);
        }
        return identity;
    }

    private JsonElement? Read(List<string> prefix, EditorCoordinates coordinates) =>
        coordinates == EditorCoordinates.Field ? form.ReadEffectiveValue(prefix) : form.ReadRootValue(prefix);
}
