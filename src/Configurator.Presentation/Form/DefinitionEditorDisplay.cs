namespace Configurator.Presentation;

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Configurator.Core.Definitions;

/// <summary>Projects admitted editor metadata without reading or retaining answers.</summary>
internal sealed class DefinitionEditorDisplay(DefinitionLocalization localization)
{
    internal DefinitionEditorPresentation Create(DefinitionFormIndex.Node node, DefinitionPath path,
        DefinitionFormIndex index, string locale, WorkspaceNamingMode namingMode, bool requiresMasking)
    {
        JsonElement metadata = node.Metadata;
        DefinitionFieldPresentationMetadata schemaMeta = node.Schema.PresentationMetadata;
        var text = new LocalizedEditorText(localization, locale, node.SchemaPath);
        bool isRoot = path.Segments.Count == 0;
        bool isDynamicMapEntry = node.SchemaPath.EndsWith("/additionalProperties", StringComparison.Ordinal);
        bool hasCopyableWireToken = !isRoot && !(isDynamicMapEntry && requiresMasking);
        string wireToken = hasCopyableWireToken ? path.Segments[^1] : string.Empty;
        string? explicitTitle = text.Get(suffix: "title", fallback: node.Title);
        string displayLabel = explicitTitle ?? (isRoot
            ? PresentationStrings.Get(key: "Configure", locale: locale)
            : schemaMeta.DisplayRawKey ? wireToken : DefinitionDisplayText.Humanize(wireToken.Length > 0 ? wireToken : "entry"));
        bool technical = namingMode == WorkspaceNamingMode.Technical;
        string activeTitle = technical && wireToken.Length > 0 ? wireToken : displayLabel;
        string secondaryLabel = technical ? displayLabel : wireToken;
        string? units = text.Get(suffix: "x-configurator/units", fallback: schemaMeta.Units);
        string? defaultText = text.Get(suffix: "x-configurator/defaultText", fallback: schemaMeta.DefaultText);
        string? deprecationGuidance = text.Get(suffix: "x-configurator/deprecationMessage", fallback: schemaMeta.DeprecationGuidance);
        bool isDeprecated = (metadata.TryGetProperty("deprecated", out JsonElement dep) && dep.ValueKind == JsonValueKind.True) ||
            deprecationGuidance is not null;
        (int controlledFields, int controlledSections) = !isRoot &&
            index.DependentsByController.TryGetValue(index.DataPath(path.Segments), out var counts)
                ? (counts.Fields.Count, counts.SectionCount)
                : (0, 0);

        return new(
            node.Schema,
            title: activeTitle,
            description: text.Get(suffix: "description", fallback: node.Help),
            instructions: text.Get(suffix: "x-configurator/guidance/instructions", fallback: node.Instructions),
            units: units,
            ChoiceLabels(node.Schema.OptionMetadata, text, namingMode, requiresMasking: requiresMasking),
            GuidanceLinks(metadata, text),
            namingMode,
            displayLabel: displayLabel,
            wireToken: wireToken,
            secondaryLabel: secondaryLabel,
            hasExplicitTitle: node.Title is not null,
            hasCopyableWireToken: hasCopyableWireToken,
            placeholder: requiresMasking ? null : Placeholder(metadata, schemaMeta, text),
            defaultText: defaultText,
            ifOmittedDisplay: string.IsNullOrEmpty(defaultText) ? null : PresentationStrings.Format(key: "IfOmittedFormat", locale: locale, defaultText),
            isDeprecated,
            deprecationGuidance,
            schemaMeta.Widget,
            schemaMeta.Rows,
            schemaMeta.Syntax,
            new DefinitionBooleanLabels(
                TrueLabel: text.Get(suffix: "x-configurator/booleanLabels/true", fallback: schemaMeta.TrueLabel)
                    ?? PresentationStrings.Get(key: "BooleanTrueDefault", locale: locale),
                FalseLabel: text.Get(suffix: "x-configurator/booleanLabels/false", fallback: schemaMeta.FalseLabel)
                    ?? PresentationStrings.Get(key: "BooleanFalseDefault", locale: locale)),
            schemaMeta.ItemTitlePointer,
            node.Schema.UniqueBy,
            node.Schema.OrderedPropertyNames,
            controlledFieldCount: controlledFields,
            controlledSectionCount: controlledSections,
            controllerImpactSummary: controlledFields > 0
                ? PresentationStrings.FormatControllerImpact(locale, controlledFields: controlledFields, controlledSections: controlledSections)
                : null);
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
            string wire = choice.WireToken;
            string active = namingMode == WorkspaceNamingMode.Technical && !string.IsNullOrEmpty(wire) ? wire : display;
            choices.Add(new(choice.Value, label: active, explanation: explanation, displayLabel: display, wireToken: wire,
                isDeprecated: choice.Deprecated || deprecation is not null, deprecationGuidance: deprecation,
                hasCopyableWireToken: !requiresMasking));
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
