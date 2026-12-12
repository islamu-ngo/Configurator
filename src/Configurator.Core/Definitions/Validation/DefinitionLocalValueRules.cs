namespace Configurator.Core.Definitions;

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;
using Configurator.Core.Secrets;

internal static class DefinitionLocalValueRules
{
    // A null step charges cooperative work before the check resumes; a bool is the final verdict.
    internal static IEnumerator<bool?> CheckLocalValue(DefinitionNode schema, JsonElement value, bool complete)
    {
        yield return null;
        if (!AcceptsTypeAndConstant(schema, value)) { yield return false; yield break; }
        JsonElement keywords = schema.Keywords;
        if (keywords.TryGetProperty("enum", out JsonElement choices))
        {
            using var membership = CheckChoices(value: value, choices: choices);
            while (membership.MoveNext())
            {
                yield return membership.Current;
                if (membership.Current == false) yield break;
            }
        }
        if (!LocalScalarConstraintsValid(schema, value: value, keywords: keywords)) { yield return false; yield break; }
        if (value.ValueKind == JsonValueKind.Array)
        {
            using var checks = CheckArray(schema, value, complete);
            while (checks.MoveNext()) yield return checks.Current;
            yield break;
        }
        yield return value.ValueKind != JsonValueKind.Object || PropertyCountValid(schema, value.EnumerateObject().Count(), complete);
    }

    private static bool AcceptsTypeAndConstant(DefinitionNode schema, JsonElement value) =>
        IsNodeValueTypeCompatible(schema, value) && (!schema.Keywords.TryGetProperty("const", out JsonElement fixedValue)
            || JsonElement.DeepEquals(element1: value, element2: fixedValue));

    private static IEnumerator<bool?> CheckChoices(JsonElement value, JsonElement choices)
    {
        foreach (JsonElement choice in choices.EnumerateArray())
        {
            yield return null;
            if (JsonElement.DeepEquals(element1: value, element2: choice)) yield break;
        }
        yield return false;
    }

    private static IEnumerator<bool?> CheckArray(DefinitionNode schema, JsonElement value, bool complete)
    {
        JsonElement keywords = schema.Keywords;
        if (keywords.TryGetProperty("uniqueItems", out JsonElement unique) && unique.GetBoolean())
        {
            using var checks = CheckUniqueItems(value);
            while (checks.MoveNext())
            {
                yield return checks.Current;
                if (checks.Current == false) yield break;
            }
        }
        if (complete)
        {
            if (!ArrayCountValid(keywords, value.GetArrayLength()))
            {
                yield return false;
                yield break;
            }
            using var keys = ScanDuplicateKeys(schema, value);
            while (keys.MoveNext())
            {
                if (keys.Current is null) yield return null;
                else if (keys.Current >= 0) { yield return false; yield break; }
            }
        }
        yield return true;
    }

    private static bool ArrayCountValid(JsonElement keywords, int count) =>
        (!keywords.TryGetProperty("minItems", out JsonElement minItems) || count >= minItems.GetInt32()) &&
        (!keywords.TryGetProperty("maxItems", out JsonElement maxItems) || count <= maxItems.GetInt32());

    private static IEnumerator<bool?> CheckUniqueItems(JsonElement value)
    {
        var seen = new Dictionary<string, List<JsonElement>>(StringComparer.Ordinal);
        foreach (JsonElement item in value.EnumerateArray())
        {
            yield return null;
            byte[] canonical = DefinitionJson.Canonicalize(item, keyPolicy: CompositionKeyPolicy.Exact);
            string identity;
            try { identity = Convert.ToHexString(SHA256.HashData(canonical)); }
            finally { CryptographicOperations.ZeroMemory(canonical); }
            if (!seen.TryGetValue(identity, out List<JsonElement>? bucket)) seen.Add(identity, bucket = []);
            if (bucket.Any(previous => JsonElement.DeepEquals(element1: previous, element2: item)))
            {
                yield return false;
                yield break;
            }
            bucket.Add(item);
        }
    }

    internal static bool LocalScalarValueValid(DefinitionNode schema, JsonElement value)
    {
        if (!AcceptsTypeAndConstant(schema, value)) return false;
        JsonElement keywords = schema.Keywords;
        if (keywords.TryGetProperty("enum", out JsonElement choices))
        {
            bool found = false;
            foreach (JsonElement choice in choices.EnumerateArray())
            {
                if (!JsonElement.DeepEquals(element1: value, element2: choice)) continue;
                found = true;
                break;
            }
            if (!found) return false;
        }
        return LocalScalarConstraintsValid(schema, value: value, keywords: keywords);
    }

    private static bool LocalScalarConstraintsValid(DefinitionNode schema, JsonElement value, JsonElement keywords) =>
        (value.ValueKind != JsonValueKind.String || !StringValueInvalid(schema, value: value, keywords: keywords))
        && (value.ValueKind != JsonValueKind.Number || !NumberValueInvalid(value: value, keywords: keywords));

    private static bool IsNodeValueTypeCompatible(DefinitionNode schema, JsonElement value) =>
        value.ValueKind == JsonValueKind.Null ? schema.IsNullable : schema.Type switch
        {
            DefinitionNodeType.Text => value.ValueKind == JsonValueKind.String,
            DefinitionNodeType.Boolean => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            DefinitionNodeType.WholeNumber => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
            DefinitionNodeType.Number => value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out _),
            DefinitionNodeType.Mapping => value.ValueKind == JsonValueKind.Object,
            DefinitionNodeType.Sequence => value.ValueKind == JsonValueKind.Array,
            _ => false
        };

    private static bool StringValueInvalid(DefinitionNode schema, JsonElement value, JsonElement keywords)
    {
        string text = value.GetString()!;
        if (schema.Secret is { } secret && SecretValueValidator.Validate(secret, text).Count != 0) return true;
        int length = text.EnumerateRunes().Count();
        return OutsideLength(length, keywords) || AffixMismatch(schema, text)
            || BlankDisallowed(text, keywords) || FormatInvalid(schema, value);
    }

    private static bool OutsideLength(int length, JsonElement keywords) =>
        keywords.TryGetProperty("minLength", out JsonElement minimum) && length < minimum.GetInt32()
        || keywords.TryGetProperty("maxLength", out JsonElement maximum) && length > maximum.GetInt32();

    private static bool AffixMismatch(DefinitionNode schema, string text) =>
        schema.StartsWith is { } prefix && !text.StartsWith(prefix, StringComparison.Ordinal)
        || schema.EndsWith is { } suffix && !text.EndsWith(suffix, StringComparison.Ordinal);

    private static bool BlankDisallowed(string text, JsonElement keywords) =>
        keywords.TryGetProperty("x-configurator", out JsonElement extension)
        && extension.TryGetProperty("notBlank", out JsonElement notBlank) && notBlank.GetBoolean() && string.IsNullOrWhiteSpace(text);

    private static bool NumberValueInvalid(JsonElement value, JsonElement keywords) =>
        !value.TryGetDecimal(out decimal number) || OutsideNumericBounds(number, keywords)
        || keywords.TryGetProperty("multipleOf", out JsonElement multiple) && number % multiple.GetDecimal() != 0;

    private static bool OutsideNumericBounds(decimal number, JsonElement keywords) =>
        keywords.TryGetProperty("minimum", out JsonElement minimum) && number < minimum.GetDecimal()
        || keywords.TryGetProperty("maximum", out JsonElement maximum) && number > maximum.GetDecimal()
        || keywords.TryGetProperty("exclusiveMinimum", out JsonElement exclusiveMinimum) && number <= exclusiveMinimum.GetDecimal()
        || keywords.TryGetProperty("exclusiveMaximum", out JsonElement exclusiveMaximum) && number >= exclusiveMaximum.GetDecimal();

    internal static bool PropertyCountValid(DefinitionNode schema, int count, bool complete = true) =>
        (!complete || !schema.Keywords.TryGetProperty("minProperties", out JsonElement minimum) || count >= minimum.GetInt32()) &&
        (!schema.Keywords.TryGetProperty("maxProperties", out JsonElement maximum) || count <= maximum.GetInt32());

    internal static int DuplicateIndex(DefinitionNode schema, JsonElement value, DefinitionImportWork? work = null)
    {
        using var keys = ScanDuplicateKeys(schema, value);
        while (keys.MoveNext())
        {
            if (keys.Current is { } index) return index;
            work?.Visit();
        }
        return -1;
    }

    internal static async ValueTask<int> DuplicateIndexAsync(DefinitionNode schema, JsonElement value, DefinitionImportWork? work = null)
    {
        if (work?.CooperativeYield is null) return DuplicateIndex(schema, value, work);
        using var keys = ScanDuplicateKeys(schema, value);
        while (keys.MoveNext())
        {
            if (keys.Current is { } index) return index;
            await work.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
        }
        return -1;
    }

    // An index identifies a duplicate. Null steps retain the original per-row and per-segment charges.
    private static IEnumerator<int?> ScanDuplicateKeys(DefinitionNode schema, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array) yield break;
        IReadOnlyList<DefinitionPath> paths = DefinitionUniqueKey.Of(schema);
        if (paths.Count == 0) yield break;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var components = new string[paths.Count];
        int index = 0;
        foreach (JsonElement item in value.EnumerateArray())
        {
            yield return null;
            for (int component = 0; component < paths.Count; component++)
            {
                JsonElement key = item;
                foreach (string name in paths[component].Segments)
                {
                    yield return null;
                    if (key.ValueKind != JsonValueKind.Object || !key.TryGetProperty(name, out key)) yield break;
                }
                if (key.ValueKind != JsonValueKind.String) yield break;
                components[component] = key.GetString()!;
            }
            if (!keys.Add(EncodeKey(components)))
            {
                yield return index;
                yield break;
            }
            index++;
        }
    }

    private static string EncodeKey(string[] components)
    {
        // JSON boundaries prevent separator injection from merging distinct composite keys.
        var keyComponents = new JsonArray();
        foreach (string component in components) keyComponents.Add((JsonNode?)JsonValue.Create(component));
        return keyComponents.ToJsonString();
    }

    internal static IReadOnlyList<string> FailureCodes(DefinitionNode schema, JsonElement value)
    {
        if (schema.Secret is { } secret && value.ValueKind == JsonValueKind.String)
        {
            IReadOnlyList<string> failures = SecretValueValidator.Validate(secret, value.GetString()!);
            if (failures.Count > 0) return failures;
        }
        return FormatInvalid(schema, value) ? [DefinitionDiagnosticCodes.FormatInvalid] : [DefinitionDiagnosticCodes.ValueInvalid];
    }

    /// <summary>True when a supplied string violates its asserted format; unknown formats are annotations only.</summary>
    private static bool FormatInvalid(DefinitionNode schema, JsonElement value) =>
        value.ValueKind == JsonValueKind.String && schema.Keywords.TryGetProperty("format", out JsonElement format)
        && format.ValueKind == JsonValueKind.String
        && (!DefinitionFormatValidator.IsValid(format.GetString()!, value.GetString()!)
            || schema.UrlOptions is { } options && !options.Accepts(value.GetString()!));
}
