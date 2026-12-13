namespace Configurator.Presentation;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Composition;

/// <summary>Converts supplied scalar drafts; empty strings and admitted empty choices remain values.</summary>
public static class DefinitionScalarEditing
{
    public static bool TryParse(string type, string text, JsonElement metadata, out JsonElement? value)
    {
        ArgumentNullException.ThrowIfNull(text);
        value = null;
        if (text.Length > CompositionLimits.DefaultScalarCharacters) return false;
        if (IsOmission(type: type, text: text)) return true;
        return TryParseValue(type: type, text: text, out value);
    }

    private static bool TryParseValue(string type, string text, out JsonElement? value)
    {
        value = null;
        switch (type)
        {
            case "string":
                value = JsonSerializer.SerializeToElement(text);
                return true;
            case "boolean":
                if (!bool.TryParse(text, out bool boolean)) return false;
                value = JsonSerializer.SerializeToElement(boolean);
                return true;
            case "integer":
                if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long integer)) return false;
                value = JsonSerializer.SerializeToElement(integer);
                return true;
            case "number":
                if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number)) return false;
                value = JsonSerializer.SerializeToElement(number);
                return true;
            default:
                return false;
        }
    }

    private static bool IsOmission(string type, string text) =>
        text.Length == 0 && type is "boolean" or "integer" or "number";
}
