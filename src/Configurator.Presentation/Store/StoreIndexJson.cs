namespace Configurator.Presentation.Store;

using System.Collections.ObjectModel;
using System.Text.Json;

/// <summary>Closed member sets, bounded values and canonical tokens shared by the store manifest readers.</summary>
internal static class StoreIndexJson
{
    internal static void RequireExactMembers(JsonElement element, params string[] names) =>
        RequireMembers(element, requiredNames: names, optionalNames: []);

    internal static void RequireMembers(JsonElement element, string[] requiredNames, string[] optionalNames)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw InvalidIndex();

        var remainingRequired = new HashSet<string>(requiredNames, StringComparer.Ordinal);
        var allowedOptional = new HashSet<string>(optionalNames, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name))
                throw InvalidIndex();
            if (!remainingRequired.Remove(property.Name) && !allowedOptional.Contains(property.Name))
                throw InvalidIndex();
        }
        if (remainingRequired.Count != 0)
            throw InvalidIndex();
    }

    internal static JsonElement ReadBoundedArray(JsonElement element, string name, int maximum)
    {
        JsonElement array = element.GetProperty(name);
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() > maximum)
            throw InvalidIndex();
        return array;
    }

    internal static string ReadStringProperty(JsonElement element, string name, int maximum, bool trimmed = true) =>
        ReadString(element.GetProperty(name), maximum, trimmed);

    internal static string ReadString(JsonElement element, int maximum, bool trimmed)
    {
        if (element.ValueKind != JsonValueKind.String)
            throw InvalidIndex();
        string value = element.GetString()!;
        if (string.IsNullOrWhiteSpace(value)
            || value.Length > maximum
            || (trimmed && value != value.Trim())
            || value.Any(char.IsControl))
            throw InvalidIndex();
        return value;
    }

    internal static bool IsSlug(string value) =>
        value[0] is >= 'a' and <= 'z' or >= '0' and <= '9'
        && value[^1] != '-'
        && value.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    internal static bool IsVersionToken(string value) =>
        char.IsAsciiLetterOrDigit(value[0]) && char.IsAsciiLetterOrDigit(value[^1])
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-')
        && !value.Contains("..", StringComparison.Ordinal)
        && !IsReservedPathStem(value.Split('.', 2)[0]);

    internal static bool IsReservedPathStem(string value)
    {
        string stem = value.ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL"
            || (stem.Length == 4 && stem[..3] is ("COM" or "LPT") && stem[3] is >= '1' and <= '9');
    }

    internal enum StringArrayPolicy { RequiredNames, Tags }

    internal static ReadOnlyCollection<string> ReadStringArray(
        JsonElement element,
        string name,
        int maximumCount,
        int maximumLength,
        StringArrayPolicy policy = StringArrayPolicy.RequiredNames)
    {
        string[] values = ReadBoundedArray(element, name, maximumCount)
            .EnumerateArray()
            .Select(item => ReadString(item, maximumLength, policy == StringArrayPolicy.Tags))
            .ToArray();
        if ((policy == StringArrayPolicy.RequiredNames && values.Length == 0)
            || values.Distinct(StringComparer.Ordinal).Count() != values.Length)
            throw InvalidIndex();
        return Array.AsReadOnly(values);
    }

    internal static DefinitionStoreException InvalidIndex() => new("store-index-invalid");
}
