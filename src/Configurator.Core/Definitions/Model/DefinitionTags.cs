namespace Configurator.Core.Definitions;

using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>Inert ordinal tag vocabulary shared by admission and view selectors.</summary>
public static class DefinitionTags
{
    internal const int MaximumCount = 16;
    internal const string Capability = "presentation.tags";
    public const int MaximumLength = 32;
    public const string Pattern = "^[a-z0-9]+(?:-[a-z0-9]+)*(?![\\s\\S])";

    public static bool IsSlug(string? tag)
    {
        if (tag is null || tag.Length is < 1 or > MaximumLength) return false;
        bool expectToken = true;
        foreach (char character in tag)
            if (character is >= 'a' and <= 'z' or >= '0' and <= '9') expectToken = false;
            else if (character == '-' && !expectToken) expectToken = true;
            else return false;
        return !expectToken;
    }

    internal static IReadOnlyList<string> Read(JsonElement tags)
    {
        if (tags.ValueKind != JsonValueKind.Array || tags.GetArrayLength() > MaximumCount)
            throw new DefinitionException(DefinitionDiagnosticCodes.TagsInvalid);
        var normalized = new SortedSet<string>(StringComparer.Ordinal);
        foreach (JsonElement element in tags.EnumerateArray())
            if (element.ValueKind != JsonValueKind.String || element.GetString() is not { } tag
                || !IsSlug(tag) || !normalized.Add(tag))
                throw new DefinitionException(DefinitionDiagnosticCodes.TagsInvalid);
        return Array.AsReadOnly(normalized.ToArray());
    }

    /// <summary>Canonicalize only schema declarations, never objects embedded in literal values.</summary>
    internal static bool Normalize(JsonObject schema)
    {
        bool changed = SortTags(schema);
        foreach (string key in new[] { "properties", "$defs" })
            if (schema[key] is JsonObject members)
                foreach (JsonNode? child in members.Select(member => member.Value))
                    if (child is JsonObject member) changed |= Normalize(member);
        foreach (string key in new[] { "items", "additionalProperties" })
            if (schema[key] is JsonObject child) changed |= Normalize(child);
        if (schema["oneOf"] is JsonArray variants)
            foreach (JsonNode? variant in variants)
                if (variant is JsonObject branch) changed |= Normalize(branch);
        return changed;
    }

    private static bool SortTags(JsonObject schema)
    {
        if (schema["x-configurator"] is not JsonObject metadata || metadata["tags"] is not JsonArray tags || tags.Count > MaximumCount
            || !tags.All(item => item is JsonValue value && value.TryGetValue<string>(out _))) return false;
        string[] declared = tags.Select(item => item!.GetValue<string>()).ToArray();
        string[] sorted = declared.Order(StringComparer.Ordinal).ToArray();
        if (declared.SequenceEqual(sorted, StringComparer.Ordinal)) return false;
        metadata["tags"] = new JsonArray(sorted.Select(tag => (JsonNode?)JsonValue.Create(tag)).ToArray());
        return true;
    }
}
