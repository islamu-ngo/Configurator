namespace Configurator.Presentation.Projections;

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Configurator.Core.Definitions;

/// <summary>Projects admitted editor metadata without reading or retaining answers.</summary>
internal sealed class DefinitionEditorDisplay(DefinitionLocalization localization)
{
    internal string? VariantTitle(DefinitionFormIndex.Node node, int index, string locale)
    {
        if (index < 0 || index >= node.Schema.Variants.Count) return null;
        DefinitionNode branch = node.Schema.Variants[index];
        JsonElement discriminator = branch.Properties[node.Schema.Discriminator!].Keywords.GetProperty("const");
        string fallback = branch.Keywords.TryGetProperty("title", out JsonElement title) ? title.GetString()!
            : discriminator.ValueKind == JsonValueKind.String ? discriminator.GetString()! : discriminator.GetRawText();
        return localization.Text(locale: locale, schemaPath: node.SchemaPath + "/oneOf/" +
            index.ToString(CultureInfo.InvariantCulture) + "/title", baseText: fallback);
    }

    internal DefinitionEditorPresentation Create(DefinitionFormIndex.Node node, DefinitionPath path,
        DefinitionFormIndex index, string locale, WorkspaceNamingMode namingMode, bool requiresMasking)
    {
        DefinitionFieldPresentationMetadata schemaMeta = node.Schema.PresentationMetadata;
        var text = new LocalizedEditorText(localization, locale: locale, schemaPath: node.SchemaPath);
        var label = Label(node, path, text, locale, namingMode, requiresMasking);
        var guidance = Guidance(node, text, locale, requiresMasking);
        var booleans = new DefinitionBooleanLabels(
            TrueLabel: text.Get(suffix: "x-configurator/booleanLabels/true", fallback: schemaMeta.TrueLabel)
                ?? PresentationStrings.Get(key: "BooleanTrueDefault", locale: locale),
            FalseLabel: text.Get(suffix: "x-configurator/booleanLabels/false", fallback: schemaMeta.FalseLabel)
                ?? PresentationStrings.Get(key: "BooleanFalseDefault", locale: locale));
        (int controlledFields, int controlledSections) = path.Segments.Count > 0 &&
            index.DependentsByController.TryGetValue(index.DataPath(path.Segments), out var counts)
                ? (counts.Fields.Count, counts.SectionCount)
                : (0, 0);
        string? summary = controlledFields > 0
            ? PresentationStrings.FormatControllerImpact(locale, controlledFields: controlledFields, controlledSections: controlledSections)
            : null;
        return new(node.Schema, label, node.Title is not null, guidance,
            ChoiceLabels(node.Schema.OptionMetadata, text, namingMode, requiresMasking), booleans,
            (controlledFields, controlledSections, summary));
    }

    private static DefinitionEditorLabel Label(DefinitionFormIndex.Node node, DefinitionPath path, LocalizedEditorText text,
        string locale, WorkspaceNamingMode namingMode, bool requiresMasking)
    {
        bool isRoot = path.Segments.Count == 0;
        bool isDynamicMapEntry = node.SchemaPath.EndsWith("/additionalProperties", StringComparison.Ordinal);
        bool hasCopyableWireToken = !isRoot && !(isDynamicMapEntry && requiresMasking);
        string wireToken = hasCopyableWireToken ? path.Segments[^1] : string.Empty;
        string? explicitTitle = text.Get(suffix: "title", fallback: node.Title);
        string displayLabel = explicitTitle ?? (isRoot
            ? PresentationStrings.Get(key: "Configure", locale: locale)
            : node.Schema.PresentationMetadata.DisplayRawKey ? wireToken : DefinitionDisplayText.Humanize(wireToken.Length > 0 ? wireToken : "entry"));
        return new(display: displayLabel, wireToken: wireToken, namingMode, hasCopyableWireToken);
    }

    private static DefinitionEditorGuidance Guidance(DefinitionFormIndex.Node node, LocalizedEditorText text,
        string locale, bool requiresMasking)
    {
        JsonElement metadata = node.Metadata;
        DefinitionFieldPresentationMetadata schemaMeta = node.Schema.PresentationMetadata;
        string? defaultText = text.Get(suffix: "x-configurator/defaultText", fallback: schemaMeta.DefaultText);
        return new()
        {
            Description = text.Get(suffix: "description", fallback: node.Help),
            Instructions = text.Get(suffix: "x-configurator/guidance/instructions", fallback: node.Instructions),
            Units = text.Get(suffix: "x-configurator/units", fallback: schemaMeta.Units),
            Links = GuidanceLinks(metadata, text),
            Placeholder = requiresMasking ? null : Placeholder(metadata, schemaMeta, text),
            DefaultText = defaultText,
            IfOmittedDisplay = string.IsNullOrEmpty(defaultText) ? null :
                PresentationStrings.Format(key: "IfOmittedFormat", locale: locale, defaultText),
            Deprecation = new(metadata.TryGetProperty("deprecated", out JsonElement dep) && dep.ValueKind == JsonValueKind.True,
                text.Get(suffix: "x-configurator/deprecationMessage", fallback: schemaMeta.DeprecationGuidance))
        };
    }

    private static ReadOnlyCollection<DefinitionChoicePresentation> ChoiceLabels(IReadOnlyList<DefinitionChoice> admittedChoices,
        LocalizedEditorText text, WorkspaceNamingMode namingMode, bool requiresMasking)
    {
        var choices = new List<DefinitionChoicePresentation>();
        foreach (DefinitionChoice choice in admittedChoices)
        {
            string display = choice.DisplayLabel;
            string? explanation = choice.Explanation;
            string? deprecation = choice.DeprecationGuidance;
            if (choice.MetadataIndex is { } index)
            {
                string prefix = "x-configurator/choices/" + index.ToString(CultureInfo.InvariantCulture);
                if (choice.HasExplicitLabel) display = text.Get(suffix: prefix + "/label", fallback: display) ?? display;
                explanation = text.Get(suffix: prefix + "/explanation", fallback: explanation);
                deprecation = text.Get(suffix: prefix + "/deprecationMessage", fallback: deprecation);
            }
            var label = new DefinitionEditorLabel(display: display, wireToken: choice.WireToken, namingMode, !requiresMasking);
            choices.Add(new(choice.Value, label, explanation, new(choice.Deprecated, deprecation)));
        }
        return choices.AsReadOnly();
    }

    private static IReadOnlyList<DefinitionGuidanceLink> GuidanceLinks(JsonElement metadata, LocalizedEditorText text)
    {
        if (!metadata.TryGetProperty("x-configurator", out JsonElement extension) || extension.ValueKind != JsonValueKind.Object ||
            !extension.TryGetProperty("guidance", out JsonElement help) || !help.TryGetProperty("links", out JsonElement links))
            return Array.Empty<DefinitionGuidanceLink>();
        return Array.AsReadOnly(links.EnumerateArray().Select((link, index) =>
            new DefinitionGuidanceLink(text.Get(suffix: "x-configurator/guidance/links/" +
                index.ToString(CultureInfo.InvariantCulture) + "/title",
                fallback: link.GetProperty("title").GetString())!,
                new Uri(link.GetProperty("url").GetString()!, UriKind.Absolute))).ToArray());
    }

    private static string? Placeholder(JsonElement metadata, DefinitionFieldPresentationMetadata schemaMeta, LocalizedEditorText text)
    {
        string? placeholder = text.Get(suffix: "x-configurator/placeholder", fallback: schemaMeta.Placeholder);
        if (placeholder is not null || !metadata.TryGetProperty("examples", out JsonElement examples) ||
            examples.ValueKind != JsonValueKind.Array || examples.GetArrayLength() == 0)
            return placeholder;
        JsonElement first = examples[0];
        return first.ValueKind == JsonValueKind.String ? first.GetString() : first.GetRawText();
    }

    private readonly struct LocalizedEditorText(DefinitionLocalization localization, string locale, string schemaPath)
    {
        internal string? Get(string suffix, string? fallback) =>
            localization.Text(locale: locale, schemaPath: schemaPath + "/" + suffix, baseText: fallback);
    }
}
