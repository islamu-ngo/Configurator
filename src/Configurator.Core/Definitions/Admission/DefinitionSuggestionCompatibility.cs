namespace Configurator.Core.Definitions;

using System.Text.Json;

internal static class DefinitionSuggestionCompatibility
{
    internal static bool Accepts(DefinitionNode source, DefinitionNode destination)
    {
        if (!CompatibleType(source: source, destination: destination)) return false;
        JsonElement from = source.Keywords;
        JsonElement to = destination.Keywords;
        if (from.TryGetProperty("const", out JsonElement constant))
            return DefinitionValidator.ValueValid(destination, constant);
        if (from.TryGetProperty("enum", out JsonElement enumeration))
            return enumeration.EnumerateArray().All(value => DefinitionValidator.ValueValid(destination, value));
        if (to.TryGetProperty("enum", out _) || to.TryGetProperty("const", out _)) return false;
        // Typed secret policies carry constraints beyond ordinary scalar keywords. Equality is a bounded proof.
        if (destination.Secret is not null && source.Secret != destination.Secret) return false;
        if (source.Type == DefinitionNodeType.Text) return TextCompatible(source: source, destination: destination);
        if (source.Type is DefinitionNodeType.WholeNumber or DefinitionNodeType.Number)
            return NumericCompatible(source: source, destination: destination);
        return true;
    }

    private static bool CompatibleType(DefinitionNode source, DefinitionNode destination)
    {
        if (source.Type != destination.Type
            && !(source.Type == DefinitionNodeType.WholeNumber && destination.Type == DefinitionNodeType.Number))
            return false;
        return !source.IsNullable || destination.IsNullable;
    }

    private static bool TextCompatible(DefinitionNode source, DefinitionNode destination)
    {
        JsonElement from = source.Keywords;
        JsonElement to = destination.Keywords;
        if (to.TryGetProperty("format", out JsonElement format)
            && DefinitionFormatValidator.IsKnown(format.GetString()!)
            && (!from.TryGetProperty("format", out JsonElement sourceFormat)
                || sourceFormat.GetString() != format.GetString())) return false;
        if (NotBlank(to) && !NotBlank(from)) return false;
        if (!LexicalSubset(source: source, destination: destination)) return false;
        return Length(from, "minLength", 0) >= Length(to, "minLength", 0)
            && Length(from, "maxLength", int.MaxValue) <= Length(to, "maxLength", int.MaxValue);
    }

    private static bool LexicalSubset(DefinitionNode source, DefinitionNode destination) =>
        (destination.StartsWith is not { } prefix || source.StartsWith?.StartsWith(prefix, StringComparison.Ordinal) == true)
        && (destination.EndsWith is not { } suffix || source.EndsWith?.EndsWith(suffix, StringComparison.Ordinal) == true)
        && (destination.UrlOptions is not { } options || source.UrlOptions?.IsSubsetOf(options) == true);

    private static bool NumericCompatible(DefinitionNode source, DefinitionNode destination)
    {
        var sourceMinimum = Bound(source, lower: true);
        var targetMinimum = Bound(destination, lower: true);
        var sourceMaximum = Bound(source, lower: false);
        var targetMaximum = Bound(destination, lower: false);
        if (sourceMinimum.Value < targetMinimum.Value
            || sourceMinimum.Value == targetMinimum.Value && targetMinimum.Exclusive && !sourceMinimum.Exclusive
            || sourceMaximum.Value > targetMaximum.Value
            || sourceMaximum.Value == targetMaximum.Value && targetMaximum.Exclusive && !sourceMaximum.Exclusive)
            return false;
        return MultipleCompatible(source: source, destination: destination);
    }

    private static bool MultipleCompatible(DefinitionNode source, DefinitionNode destination)
    {
        JsonElement from = source.Keywords;
        JsonElement to = destination.Keywords;
        if (to.TryGetProperty("multipleOf", out JsonElement targetMultiple))
        {
            decimal? sourceMultiple = from.TryGetProperty("multipleOf", out JsonElement declared)
                ? declared.GetDecimal() : source.Type == DefinitionNodeType.WholeNumber ? 1m : null;
            if (sourceMultiple is null || sourceMultiple.Value % targetMultiple.GetDecimal() != 0) return false;
        }
        return true;
    }

    private static int Length(JsonElement keywords, string name, int fallback) =>
        keywords.TryGetProperty(name, out JsonElement value) ? value.GetInt32() : fallback;

    private static bool NotBlank(JsonElement keywords) =>
        keywords.TryGetProperty("x-configurator", out JsonElement metadata)
        && metadata.TryGetProperty("notBlank", out JsonElement flag) && flag.GetBoolean();

    private static decimal DefaultBound(DefinitionNodeType type, bool lower) =>
        type == DefinitionNodeType.WholeNumber
            ? lower ? long.MinValue : long.MaxValue : lower ? decimal.MinValue : decimal.MaxValue;

    private static (decimal Value, bool Exclusive) Bound(DefinitionNode node, bool lower)
    {
        decimal value = DefaultBound(node.Type, lower);
        bool exclusive = false;
        if (node.Keywords.TryGetProperty(lower ? "minimum" : "maximum", out JsonElement inclusive))
        {
            decimal declared = inclusive.GetDecimal();
            if (lower ? declared >= value : declared <= value) value = declared;
        }
        if (node.Keywords.TryGetProperty(lower ? "exclusiveMinimum" : "exclusiveMaximum", out JsonElement strict))
        {
            decimal declared = strict.GetDecimal();
            if (lower ? declared >= value : declared <= value) { value = declared; exclusive = true; }
        }
        return (value, exclusive);
    }
}
