namespace Configurator.Core.Definitions.Authoring;

using System.Globalization;
using System.Text.Json;

internal static class DefinitionNodeQuality
{
    private const int VeryShortSecretMaximumLength = 7;

    private static readonly string[] ExporterPhrases = ["Host validator:", "Host restart:", "startup-owned:"];

    private static readonly string[] FormatHintCues =
    [
        "://", "@", "`", "e.g.", "for example", "example:", "such as",
        "rfc", "iso", "uuid", "hostname", "ipv4", "ipv6", "https", "http",
        "pattern", "format", "مثال", "صيغة", "تنسيق"
    ];

    internal static void Check(DefinitionNode node, string? name, string path, bool required, FieldSensitivity sensitivity,
        List<DefinitionQualityAdvisory> advisories)
    {
        CheckText(node.Keywords, name: name, path: path, advisories);
        if (node.Keywords.TryGetProperty("deprecated", out JsonElement deprecated) && deprecated.ValueKind == JsonValueKind.True
            && node.PresentationMetadata.DeprecationGuidance is null)
            advisories.Add(new(Code: "missing-deprecation-message", SchemaPath: path));
        CheckChoices(node, path, advisories);
        CheckGuidance(node, path, required, sensitivity, advisories);
        CheckConstraints(node, path, advisories);
    }

    private static void CheckText(JsonElement keywords, string? name, string path, List<DefinitionQualityAdvisory> advisories)
    {
        string? title = Text(keywords, "title");
        if (title is not null && name is not null && RawIdentifier(title)) advisories.Add(new(Code: "raw-identifier-title", SchemaPath: path + "/title"));
        foreach (string member in new[] { "title", "description" })
            if (Text(keywords, member) is { } text)
            {
                if (JsonPath(text)) advisories.Add(new(Code: "jsonpath-description", SchemaPath: path + "/" + member));
                if (ExporterPhrases.Any(phrase => text.Contains(phrase, StringComparison.OrdinalIgnoreCase)))
                    advisories.Add(new(Code: "exporter-diagnostic-description", SchemaPath: path + "/" + member));
            }
    }

    private static void CheckChoices(DefinitionNode node, string path, List<DefinitionQualityAdvisory> advisories)
    {
        var seenExplanations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int enumIndex = 0; enumIndex < node.OptionMetadata.Count; enumIndex++)
        {
            DefinitionChoice choice = node.OptionMetadata[enumIndex];
            if (choice.MetadataIndex is not { } index)
            {
                advisories.Add(new(Code: "choice-missing-guidance",
                    SchemaPath: path + "/enum/" + enumIndex.ToString(CultureInfo.InvariantCulture)));
                continue;
            }
            string choicePath = path + "/x-configurator/choices/" + index.ToString(CultureInfo.InvariantCulture);
            CheckChoice(choice, choicePath, seenExplanations, advisories);
        }
    }

    private static void CheckChoice(DefinitionChoice choice, string choicePath,
        HashSet<string> seenExplanations, List<DefinitionQualityAdvisory> advisories)
    {
        if (choice.HasExplicitLabel && choice.Value.ValueKind == JsonValueKind.String && choice.DisplayLabel == choice.WireToken
            && DefinitionDisplayText.Humanize(choice.WireToken) != choice.WireToken)
            advisories.Add(new(Code: "verbatim-choice-label", SchemaPath: choicePath + "/label"));
        if (choice.Deprecated && choice.DeprecationGuidance is null)
            advisories.Add(new(Code: "missing-deprecation-message", SchemaPath: choicePath));
        if (choice.Explanation is null)
            advisories.Add(new(Code: "choice-missing-guidance", SchemaPath: choicePath));
        else if (choice.Explanation.Trim() is { Length: > 0 } normalizedExplanation
            && !seenExplanations.Add(normalizedExplanation))
            advisories.Add(new(Code: "choice-duplicate-explanation", SchemaPath: choicePath));
    }

    private static void CheckGuidance(DefinitionNode node, string path, bool required, FieldSensitivity sensitivity,
        List<DefinitionQualityAdvisory> advisories)
    {
        JsonElement keywords = node.Keywords;
        bool leaf = node.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence);
        if (required && leaf && !HasGuidance(keywords))
            advisories.Add(new(Code: sensitivity == FieldSensitivity.Secret
                ? "required-secret-missing-guidance" : "required-setting-missing-guidance", SchemaPath: path));
        if (sensitivity == FieldSensitivity.Secret) CheckSecret(node, path, leaf, advisories);
        if (leaf && Text(keywords, "format") is not null && !HasFormatHint(keywords))
            advisories.Add(new(Code: "description-missing-format-hint", SchemaPath: path));
    }

    private static void CheckSecret(DefinitionNode node, string path, bool leaf, List<DefinitionQualityAdvisory> advisories)
    {
        JsonElement keywords = node.Keywords;
        if (leaf && !HasSecretAcquisitionGuidance(node, keywords))
            advisories.Add(new(Code: "secret-missing-acquisition-guidance", SchemaPath: path));
        if (node.Type == DefinitionNodeType.Boolean)
            advisories.Add(new(Code: "weak-secret-boolean", SchemaPath: path));
        if (node.Type == DefinitionNodeType.Text
            && keywords.TryGetProperty("maxLength", out JsonElement maximumLength)
            && maximumLength.GetInt32() <= VeryShortSecretMaximumLength)
            advisories.Add(new(Code: "weak-secret-length", SchemaPath: path));
    }

    private static void CheckConstraints(DefinitionNode node, string path, List<DefinitionQualityAdvisory> advisories)
    {
        if (node.Keywords.TryGetProperty("x-configurator", out JsonElement metadata)
            && metadata.TryGetProperty("constraints", out JsonElement constraints))
        {
            int index = 0;
            foreach (JsonElement constraint in constraints.EnumerateArray())
            {
                if (!constraint.TryGetProperty("message", out _))
                    advisories.Add(new(Code: "constraint-missing-message", SchemaPath: path + "/x-configurator/constraints/"
                        + index.ToString(CultureInfo.InvariantCulture)));
                index++;
            }
        }
    }

    private static bool HasGuidance(JsonElement keywords) =>
        Text(keywords, "description") is not null || HasInstructions(keywords);

    private static bool HasInstructions(JsonElement keywords) =>
        keywords.TryGetProperty("x-configurator", out JsonElement extension)
        && extension.TryGetProperty("guidance", out JsonElement guidance)
        && Text(guidance, "instructions") is not null;

    private static bool HasSecretAcquisitionGuidance(DefinitionNode node, JsonElement keywords) =>
        node.Secret is not null || HasInstructions(keywords);

    private static bool HasFormatHint(JsonElement keywords)
    {
        if (keywords.TryGetProperty("examples", out JsonElement examples)
            && examples.ValueKind == JsonValueKind.Array && examples.GetArrayLength() > 0)
            return true;

        if (ContainsFormatCue(Text(keywords, "description"))) return true;
        if (keywords.TryGetProperty("x-configurator", out JsonElement extension))
        {
            if (ContainsFormatCue(Text(extension, "defaultText"))) return true;
            if (extension.TryGetProperty("guidance", out JsonElement guidance)
                && ContainsFormatCue(Text(guidance, "instructions")))
                return true;
        }
        return false;

        static bool ContainsFormatCue(string? candidate) =>
            candidate is { Length: > 0 }
            && FormatHintCues.Any(cue => candidate.Contains(cue, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Single-token text that humanization would rewrite, such as <c>PUBLIC_BASE_URL</c> or <c>events.require_approval</c>.</summary>
    private static bool RawIdentifier(string title) =>
        !title.Any(char.IsWhiteSpace) && DefinitionDisplayText.Humanize(title) != title;

    private static bool JsonPath(string text)
    {
        for (int index = text.IndexOf("$.", StringComparison.Ordinal); index >= 0;
             index = text.IndexOf("$.", index + 2, StringComparison.Ordinal))
            if (index + 2 < text.Length && (char.IsAsciiLetter(text[index + 2]) || text[index + 2] is '_' or '['))
                return true;
        return false;
    }

    private static string? Text(JsonElement keywords, string name) =>
        keywords.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
