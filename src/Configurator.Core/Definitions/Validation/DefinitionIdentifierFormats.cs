namespace Configurator.Core.Definitions;

internal static class DefinitionIdentifierFormats
{
    internal static bool Slug(string value)
    {
        if (value.Length == 0 || value[0] == '-' || value[^1] == '-') return false;
        for (int index = 0; index < value.Length; index++)
        {
            char character = value[index];
            if (character == '-' ? value[index - 1] == '-' : !char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character))
                return false;
        }
        return true;
    }

    /// <summary>RFC 5646 well-formedness: language, optional script, region, variants, extensions and private use.</summary>
    internal static bool LanguageTag(string value)
    {
        if (value.Length is 0 or > 128) return false;
        string[] subtags = value.Split('-');
        if (subtags.Any(subtag => subtag.Length is 0 or > 8 || !subtag.All(char.IsAsciiLetterOrDigit))) return false;
        if (subtags[0] is "x" or "X") return PrivateUse(subtags, 0);
        if (!(subtags[0].Length is 2 or 3 or >= 5 && subtags[0].All(char.IsAsciiLetter))) return false;
        int index = AfterVariants(subtags);
        return ValidExtensions(subtags, index);
    }

    private static int AfterVariants(string[] subtags)
    {
        int index = 1;
        if (index < subtags.Length && subtags[index].Length == 4 && subtags[index].All(char.IsAsciiLetter)) index++;
        if (index < subtags.Length && Region(subtags[index])) index++;
        while (index < subtags.Length && (subtags[index].Length >= 5
            || subtags[index].Length == 4 && char.IsAsciiDigit(subtags[index][0]))) index++;
        return index;
    }

    private static bool Region(string subtag) => subtag.Length == 2 && subtag.All(char.IsAsciiLetter)
        || subtag.Length == 3 && subtag.All(char.IsAsciiDigit);

    private static bool ValidExtensions(string[] subtags, int index)
    {
        while (index < subtags.Length && subtags[index].Length == 1 && subtags[index] is not ("x" or "X"))
        {
            int first = ++index;
            while (index < subtags.Length && subtags[index].Length >= 2) index++;
            if (index == first) return false;
        }
        return index == subtags.Length || PrivateUse(subtags, index);
    }

    private static bool PrivateUse(string[] subtags, int start) =>
        subtags[start] is "x" or "X" && subtags.Length > start + 1;

    internal static bool Uuid(string value)
    {
        if (value.Length != 36) return false;
        for (int index = 0; index < value.Length; index++)
            if (index is 8 or 13 or 18 or 23 ? value[index] != '-' : !char.IsAsciiHexDigit(value[index])) return false;
        return true;
    }

    /// <summary>Semantic Versioning 2.0.0 without a leading <c>v</c>.</summary>
    internal static bool SemanticVersion(string value)
    {
        int build = value.IndexOf('+', StringComparison.Ordinal);
        string core = build < 0 ? value : value[..build];
        if (build >= 0 && !Identifiers(value[(build + 1)..], numericLeadingZero: true)) return false;
        int release = core.IndexOf('-', StringComparison.Ordinal);
        if (release >= 0 && !Identifiers(core[(release + 1)..], numericLeadingZero: false)) return false;
        string[] numbers = (release < 0 ? core : core[..release]).Split('.');
        return numbers.Length == 3 && numbers.All(number => Numeric(number) && (number.Length == 1 || number[0] != '0'));
    }

    private static bool Numeric(string text) => text.Length > 0 && text.All(char.IsAsciiDigit);

    private static bool Identifiers(string text, bool numericLeadingZero) =>
        text.Length > 0 && text.Split('.').All(identifier =>
            identifier.Length > 0 && identifier.All(character => char.IsAsciiLetterOrDigit(character) || character == '-')
            && (numericLeadingZero || !Numeric(identifier) || identifier.Length == 1 || identifier[0] != '0'));
}
