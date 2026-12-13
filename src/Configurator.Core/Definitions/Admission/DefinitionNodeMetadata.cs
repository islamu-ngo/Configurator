namespace Configurator.Core.Definitions;

using System.Text.Json;
using static Configurator.Core.Definitions.DefinitionAdmission;

internal static class DefinitionNodeMetadata
{
    internal static void Validate(JsonElement schema, JsonElement extension, DefinitionNode node, bool publicContext,
        SortedSet<string> capabilities)
    {
        bool hasExtension = extension.ValueKind != JsonValueKind.Undefined;
        if (hasExtension)
        {
            ValidateUniqueKey(extension, node, capabilities);
            ValidateHints(schema: schema, @extension: extension, node, capabilities);
            ValidateOrder(extension, node.Type);
            ValidatePresentationMetadata(schema: schema, @extension: extension, node, publicContext);
        }

        bool protectedTree = !publicContext || HasProtectedDescendant(node);
        // A placeholder is an input exemplar, so it follows the same public-only floor as examples.
        if (hasExtension && extension.TryGetProperty("placeholder", out _) && protectedTree)
            throw new DefinitionException(DefinitionDiagnosticCodes.PublicValueProtected);
        ValidateExamples(schema, node, protectedTree);
        if (hasExtension)
            ValidateSuggestions(extension, node, publicContext: publicContext, protectedTree: protectedTree, capabilities);
    }

    private static void ValidateUniqueKey(JsonElement extension, DefinitionNode node, SortedSet<string> capabilities)
    {
        DefinitionNode? items = node.Items;
        if (extension.TryGetProperty("uniqueBy", out var uniqueBy))
        {
            if (node.Type != DefinitionNodeType.Sequence || items?.Type != DefinitionNodeType.Mapping)
                throw new DefinitionException(DefinitionDiagnosticCodes.UniqueKeyInvalid);
            foreach (DefinitionPath path in DefinitionUniqueKey.Paths(uniqueBy))
                ValidateKeyPath(items, path);
            capabilities.Add("schema.uniqueBy");
        }
    }

    private static void ValidateKeyPath(DefinitionNode current, DefinitionPath path)
    {
        foreach (string name in path.Segments)
            if (current.Type != DefinitionNodeType.Mapping
                || !current.Required.Contains(name, StringComparer.Ordinal)
                || !current.Properties.TryGetValue(name, out current!))
                throw new DefinitionException(DefinitionDiagnosticCodes.UniqueKeyInvalid);
        if (current.Type != DefinitionNodeType.Text || current.IsNullable)
            throw new DefinitionException(DefinitionDiagnosticCodes.UniqueKeyInvalid);
    }

    private static void ValidateHints(JsonElement schema, JsonElement extension, DefinitionNode node, SortedSet<string> capabilities)
    {
        if (extension.TryGetProperty("notBlank", out var notBlank))
        {
            if (node.Type != DefinitionNodeType.Text) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
            if (notBlank.GetBoolean()) capabilities.Add("schema.notBlank");
        }
        if (extension.TryGetProperty("detail", out _)) Choice(extension, "detail", "basic", "standard", "advanced");
        if (extension.TryGetProperty("units", out var units)) Text(units, 128);
        if (extension.TryGetProperty("guidance", out var guidance)) ValidateGuidance(guidance);
        if (extension.TryGetProperty("choices", out var labels)) ValidateChoices(schema: schema, entries: labels);
    }

    private static void ValidateOrder(JsonElement extension, DefinitionNodeType nodeType)
    {
        if (extension.TryGetProperty("propertyOrder", out _) && nodeType != DefinitionNodeType.Mapping)
            throw new DefinitionException(DefinitionDiagnosticCodes.PropertyOrderInvalid);
        if (extension.TryGetProperty("order", out var rank)
            && (rank.ValueKind != JsonValueKind.Number || !rank.TryGetInt32(out int position)
                || position is < -1_000_000 or > 1_000_000))
            throw new DefinitionException(DefinitionDiagnosticCodes.PropertyOrderInvalid);
    }

    private static void ValidateExamples(JsonElement schema, DefinitionNode node, bool protectedTree)
    {
        foreach (string name in new[] { "default", "const", "examples" })
            if (schema.TryGetProperty(name, out var value))
            {
                if (protectedTree) throw new DefinitionException(DefinitionDiagnosticCodes.PublicValueProtected);
                if (name == "examples")
                {
                    if (value.GetArrayLength() > 256 || value.EnumerateArray().Any(item => !DefinitionValidator.ValueValid(node, item)))
                        throw new DefinitionException(DefinitionDiagnosticCodes.PublicValueInvalid);
                }
                else if (!DefinitionValidator.ValueValid(node, value)) throw new DefinitionException(DefinitionDiagnosticCodes.PublicValueInvalid);
            }
    }

    private static void ValidateSuggestions(JsonElement extension, DefinitionNode node, bool publicContext,
        bool protectedTree, SortedSet<string> capabilities)
    {
        foreach (string name in new[] { "initialValue", "suggestedValue" })
            if (extension.TryGetProperty(name, out var value))
            {
                // A public container may open with an initial value that holds protected members, provided the value
                // itself supplies none of them; absent required members then become operator obligations.
                bool opensContainer = name == "initialValue" && publicContext && !SuppliesProtected(node, value);
                if (protectedTree && !opensContainer
                    || !DefinitionValidator.ValueValid(node, value, name != "initialValue"))
                    throw new DefinitionException(DefinitionDiagnosticCodes.PublicValueInvalid);
                capabilities.Add(name == "initialValue" ? "values.initial" : "values.suggested");
            }
    }

    /// <summary>
    /// Admits partial choice metadata: each entry annotates one distinct <c>enum</c> member, labels are optional
    /// (omitted labels humanize), and a deprecation message requires the member to be deprecated.
    /// </summary>
    private static void ValidateChoices(JsonElement schema, JsonElement entries)
    {
        if (!schema.TryGetProperty("enum", out JsonElement enumValues) || entries.ValueKind != JsonValueKind.Array
            || entries.GetArrayLength() is < 1 || entries.GetArrayLength() > enumValues.GetArrayLength())
            throw new DefinitionException(DefinitionDiagnosticCodes.ChoicesInvalid);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement entry in entries.EnumerateArray())
        {
            Only(entry, "value", "label", "explanation", "deprecated", "deprecationMessage");
            string value = entry.GetProperty("value").GetRawText();
            if (!seen.Add(value) || !enumValues.EnumerateArray().Any(item => JsonElement.DeepEquals(element1: item, element2: entry.GetProperty("value"))))
                throw new DefinitionException(DefinitionDiagnosticCodes.ChoicesInvalid);
            ValidateChoiceText(entry);
        }
    }

    private static void ValidateChoiceText(JsonElement entry)
    {
        if (entry.TryGetProperty("label", out var label)) Text(label, 256);
        if (entry.TryGetProperty("explanation", out var explanation)) Text(explanation, 2048);
        bool deprecated = entry.TryGetProperty("deprecated", out var flag) && flag.GetBoolean();
        if (entry.TryGetProperty("deprecationMessage", out var message))
        {
            if (!deprecated) throw new DefinitionException(DefinitionDiagnosticCodes.DeprecationInvalid);
            Text(message, 2048);
        }
    }

    /// <summary>
    /// Admits non-value display metadata. Text uses the shared markup-free floor; widget-specific options require
    /// a compatible widget and node type so clients never receive contradictory hints.
    /// </summary>
    private static void ValidatePresentationMetadata(JsonElement schema, JsonElement extension, DefinitionNode node,
        bool publicContext)
    {
        DefinitionNodeType nodeType = node.Type;
        bool scalar = nodeType is DefinitionNodeType.Text or DefinitionNodeType.Number or DefinitionNodeType.WholeNumber;
        if (extension.TryGetProperty("placeholder", out var placeholder))
        {
            Text(placeholder, 256);
            if (!scalar) throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintContext);
        }
        if (extension.TryGetProperty("defaultText", out var defaultText)) Text(defaultText, 1024);
        if (extension.TryGetProperty("deprecationMessage", out var deprecation))
        {
            Text(deprecation, 2048);
            if (!schema.TryGetProperty("deprecated", out var deprecated) || !deprecated.GetBoolean())
                throw new DefinitionException(DefinitionDiagnosticCodes.DeprecationInvalid);
        }
        if (extension.TryGetProperty("displayRawKey", out var raw)) _ = raw.GetBoolean();
        DefinitionFieldWidget widget = ReadWidget(schema: schema, @extension: extension, node, scalar);
        ValidateRows(extension, widget);
        ValidateSyntax(extension, widget);
        ValidateBooleanLabels(extension, nodeType);
        if (extension.TryGetProperty("itemTitlePointer", out _)) ValidateTitle(node, publicContext);
    }

    private static DefinitionFieldWidget ReadWidget(JsonElement schema, JsonElement extension, DefinitionNode node, bool scalar)
    {
        if (!extension.TryGetProperty("widget", out var declared)) return DefinitionFieldWidget.Auto;
        var widget = DefinitionFieldPresentationMetadata.ParseWidget(declared.GetString());
        if (!Compatible(widget, schema, node, scalar)) throw new DefinitionException(DefinitionDiagnosticCodes.WidgetInvalid);
        return widget;
    }

    private static bool Compatible(DefinitionFieldWidget widget, JsonElement schema, DefinitionNode node, bool scalar) =>
        widget switch
        {
            DefinitionFieldWidget.Auto => true,
            DefinitionFieldWidget.SingleLine or DefinitionFieldWidget.MultiLine or DefinitionFieldWidget.Markdown
                or DefinitionFieldWidget.Code => node.Type == DefinitionNodeType.Text,
            DefinitionFieldWidget.Select or DefinitionFieldWidget.Radio => schema.TryGetProperty("enum", out _),
            DefinitionFieldWidget.ChoiceCards => scalar && schema.TryGetProperty("enum", out _),
            DefinitionFieldWidget.CheckboxGroup => SupportsCheckboxGroup(schema, node),
            DefinitionFieldWidget.Switch => node.Type == DefinitionNodeType.Boolean,
            DefinitionFieldWidget.Slider => SupportsSlider(schema, node.Type),
            _ => false
        };

    private static bool SupportsCheckboxGroup(JsonElement schema, DefinitionNode node) =>
        node.Type == DefinitionNodeType.Sequence && node.Items is { } items &&
        items.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence) &&
        items.Keywords.TryGetProperty("enum", out _) &&
        schema.TryGetProperty("uniqueItems", out JsonElement unique) && unique.ValueKind == JsonValueKind.True;

    private static bool SupportsSlider(JsonElement schema, DefinitionNodeType nodeType) =>
        nodeType is DefinitionNodeType.Number or DefinitionNodeType.WholeNumber
        && (schema.TryGetProperty("minimum", out _) || schema.TryGetProperty("exclusiveMinimum", out _))
        && (schema.TryGetProperty("maximum", out _) || schema.TryGetProperty("exclusiveMaximum", out _));

    private static void ValidateRows(JsonElement extension, DefinitionFieldWidget widget)
    {
        if (extension.TryGetProperty("rows", out var rows) && (widget is not (DefinitionFieldWidget.MultiLine
            or DefinitionFieldWidget.Markdown or DefinitionFieldWidget.Code) || !rows.TryGetInt32(out int count) || count is < 1 or > 64))
            throw new DefinitionException(DefinitionDiagnosticCodes.WidgetInvalid);
    }

    private static void ValidateSyntax(JsonElement extension, DefinitionFieldWidget widget)
    {
        if (extension.TryGetProperty("syntax", out var syntax) && (widget != DefinitionFieldWidget.Code
            || syntax.GetString() is not { Length: > 0 and <= 32 } language
            || !language.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character is '-' or '+' or '#')))
            throw new DefinitionException(DefinitionDiagnosticCodes.WidgetInvalid);
    }

    private static void ValidateBooleanLabels(JsonElement extension, DefinitionNodeType nodeType)
    {
        if (extension.TryGetProperty("booleanLabels", out var booleanLabels))
        {
            if (nodeType != DefinitionNodeType.Boolean) throw new DefinitionException(DefinitionDiagnosticCodes.WidgetInvalid);
            Only(booleanLabels, "true", "false");
            Text(booleanLabels.GetProperty("true"), 128);
            Text(booleanLabels.GetProperty("false"), 128);
        }
    }

    private static void ValidateTitle(DefinitionNode node, bool publicContext)
    {
        if (!publicContext || node.Type != DefinitionNodeType.Sequence || node.Items is not { Type: DefinitionNodeType.Mapping } items
            || node.PresentationMetadata.ItemTitlePath is not { Segments.Count: > 0 } path)
            throw new DefinitionException(DefinitionDiagnosticCodes.ItemTitleInvalid);
        ValidateTitlePath(items, path);
    }

    private static void ValidateTitlePath(DefinitionNode current, DefinitionPath path)
    {
        // Collapsed summaries must not reveal a public leaf reached through a private container.
        foreach (string name in path.Segments)
            if (OwnProtected(current) || current.Type != DefinitionNodeType.Mapping || !current.Properties.TryGetValue(name, out current!))
                throw new DefinitionException(DefinitionDiagnosticCodes.ItemTitleInvalid);
        if (current.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence || Protected(current))
            throw new DefinitionException(DefinitionDiagnosticCodes.ItemTitleInvalid);
    }

    /// <summary>True when <paramref name="value"/> carries data for a node that is itself non-public or write-only.</summary>
    private static bool SuppliesProtected(DefinitionNode node, JsonElement value)
    {
        if (OwnProtected(node) || node.Variants.Count > 0) return true;
        if (value.ValueKind == JsonValueKind.Object && node.Type == DefinitionNodeType.Mapping)
            return value.EnumerateObject().Any(member =>
                (node.Properties.GetValueOrDefault(member.Name) ?? node.AdditionalProperties) is not { } child
                || SuppliesProtected(child, member.Value));
        if (value.ValueKind == JsonValueKind.Array && node.Items is { } items)
            return value.EnumerateArray().Any(item => SuppliesProtected(items, item));
        return false;
    }

    private static bool OwnProtected(DefinitionNode node) =>
        node.Keywords.TryGetProperty("writeOnly", out var write) && write.GetBoolean()
        || !node.Keywords.TryGetProperty("x-configurator", out var extension)
        || !extension.TryGetProperty("sensitivity", out var sensitivity) || sensitivity.GetString() != "public";

    private static bool Protected(DefinitionNode node) => OwnProtected(node) || HasProtectedDescendant(node);

    private static bool HasProtectedDescendant(DefinitionNode node) =>
        node.Properties.Values.Concat(node.Variants).Any(Protected) || node.Items is not null && Protected(node.Items)
        || node.AdditionalProperties is not null && Protected(node.AdditionalProperties);
}
