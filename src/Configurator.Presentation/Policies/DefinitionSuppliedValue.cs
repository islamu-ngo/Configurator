namespace Configurator.Presentation;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Definitions;

/// <summary>Checks literal answer presence, including explicit nulls, without applying schema defaults.</summary>
internal static class DefinitionSuppliedValue
{
    internal static bool ContainsField(IReadOnlyDictionary<string, JsonElement> supplied, DefinitionPath path) =>
        path.Segments.Count > 0 && supplied.TryGetValue(path.Segments[0], out JsonElement root) &&
        Contains(root, path.Segments.Skip(1));

    internal static bool Contains(JsonElement? supplied, IEnumerable<string> segments)
    {
        if (supplied is not { } value) return false;
        foreach (string segment in segments)
        {
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty(segment, out JsonElement child))
                value = child;
            else if (value.ValueKind == JsonValueKind.Array &&
                int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out int row) &&
                segment == row.ToString(CultureInfo.InvariantCulture) && row >= 0 && row < value.GetArrayLength())
                value = value[row];
            else return false;
        }
        return true;
    }
}
