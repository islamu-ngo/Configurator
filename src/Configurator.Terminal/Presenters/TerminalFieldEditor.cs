namespace Configurator.Terminal.Presenters;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal.Resources;

/// <summary>Expands object rows into typed leaves with independent navigation for each nested list.</summary>
internal sealed class TerminalFieldEditor
{
    internal sealed record Slot
    {
        internal Slot(DefinitionFormModel form, DefinitionPath location)
        {
            Form = form;
            Location = location;
            // Capture the logical row before an edit can move a different row to this location.
            Identity = form.GetEditorIdentity(location);
        }

        internal DefinitionFormModel Form { get; }
        internal DefinitionPath Location { get; }
        internal string Identity { get; }
        internal required DefinitionFieldInput? Field { get; init; }
        internal required DefinitionNode Schema { get; init; }
        internal string? FallbackTitle { get; init; }
        internal bool PreferFallbackTitle { get; init; }
        internal DefinitionFieldInput Input => Field ?? throw new InvalidOperationException("root-editor-has-no-field");
        internal JsonElement Metadata => Schema.Keywords;
        internal DefinitionPath ChildLocation(string segment) => DefinitionPath.FromSegments([.. Location.Segments, segment]);
        internal DefinitionEditorPresentation? Presentation => Form.GetEditorPresentation(Location);
        internal string Title => PreferFallbackTitle && !string.IsNullOrEmpty(FallbackTitle)
            ? FallbackTitle
            : FallbackTitle is not null && !Metadata.TryGetProperty("title", out _)
                ? FallbackTitle
                : Presentation?.Title ?? Field?.Definition.Title ?? TerminalStrings.Get(key: "ConfigurationRoot", locale: Form.Locale);
        internal string Type => Schema.JsonType;
        internal bool IsList => Schema.Type == DefinitionNodeType.Sequence;
        internal bool IsObject => Type == "object";
        internal bool IsContainer => IsList || IsObject;
        internal bool IsObjectList => IsList && Schema.Items!.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence;
        internal bool IsMap => ObjectSchema.AdditionalProperties is not null;
        internal DefinitionNode ObjectSchema => Value(this) is { } value
            ? DefinitionValidator.SelectVariant(Schema, value) ?? Schema : Schema;
        internal string ScalarType => IsList ? Schema.Items!.JsonType : Type;
        internal bool RequiresMasking => Form.GetFieldValidation(Location).RequiresMasking;
        internal bool IsCheckboxGroup => IsList && !RequiresMasking
            && !Form.GetFieldValidation(Location).HasProtectedDescendants
            && Presentation?.Widget == DefinitionFieldWidget.CheckboxGroup;
        internal string Help => string.Join('\n',
            new[] { TerminalStrings.FormatHelp(Presentation, Metadata, Form.Locale) }
                .Concat(Form.GetFieldValidation(Location).Constraints.Select(notice => notice.Message ?? notice.Title))
                .Where(text => !string.IsNullOrWhiteSpace(text)));
    }

    private readonly DefinitionFormModel _form;
    private readonly TerminalRootEditor _root;
    internal TerminalFieldEditor(DefinitionFormModel form)
    {
        _form = form;
        _root = new(form);
    }
    internal IReadOnlyList<Slot> Slots => !DefinitionEditingSupport.HasPropertyRoot(_form.Definition) ? _root.Slots
        : _form.Projection.Sections.SelectMany(section => section.Fields)
        .Distinct(StringComparer.Ordinal).Where(_form.Projection.IsFieldVisible).SelectMany(id =>
        {
            var (input, schema) = _form.GetFieldEditor(id);
            return _root.Expand(new(_form, DefinitionPath.FromSegments([input.Definition.Name]))
            {
                Field = input,
                Schema = schema
            });
        }).ToArray();

    internal static string Read(Slot slot, int listIndex = 0)
    {
        if (slot.IsObject || slot.IsObjectList) return string.Empty;
        DefinitionPath path = EditLocation(slot, listIndex);
        if (slot.Form.ReadDraftText(path) is { } draft) return draft;
        JsonNode? value = Node(slot);
        if (slot.IsList) value = ListValue(value, listIndex);
        return value is JsonValue scalar && scalar.TryGetValue<string>(out var text)
            ? text : value?.ToJsonString() ?? string.Empty;
    }

    private static JsonNode? ListValue(JsonNode? value, int index) =>
        value is JsonArray array && index >= 0 && index < array.Count ? array[index] : null;

    internal static int ItemCount(Slot slot) => Node(slot) is JsonArray array ? array.Count : 0;
    internal static int MaximumItems(Slot slot) => (int)(slot.Form.GetFieldValidation(slot.Location).Bounds
        .FirstOrDefault(bound => bound.Kind == DefinitionFieldBoundKind.MaxItems)?.Value ?? 4096);
    internal static int LastItemPosition(Slot slot)
    {
        int count = ItemCount(slot);
        return slot.IsObjectList || count >= MaximumItems(slot) ? Math.Max(val1: 0, val2: count - 1) : count;
    }
    internal static bool Supply(Slot slot) => slot.Form.GetFieldValidation(slot.Location).CanEdit &&
        (slot.IsObject ? slot.Form.SupplyObject(slot.Location) : slot.IsList && slot.Form.SupplyList(slot.Location));
    internal static bool Clear(Slot slot) => slot.Form.GetFieldValidation(slot.Location).CanOmit &&
        slot.Form.EditValue(slot.Location, null);
    internal static bool HasItem(Slot slot, int index) => Node(slot) is JsonArray items && index >= 0 && index < items.Count;
    internal static bool AddItem(Slot slot) => slot.IsList && slot.Form.GetFieldValidation(slot.Location).CanEdit &&
        slot.Form.AddListItem(slot.Location);

    internal static IReadOnlyList<DefinitionChoicePresentation> ChoicePresentations(Slot slot)
    {
        DefinitionPath path = EditLocation(slot, 0);
        bool append = slot.IsList && !HasItem(slot, 0);
        DefinitionPath validationPath = append ? slot.Location : path;
        DefinitionFieldValidation facts = slot.Form.GetFieldValidation(validationPath);
        if (facts.RequiresMasking || facts.HasProtectedDescendants) return [];
        DefinitionEditorPresentation? presentation = slot.Form.GetEditorPresentation(path);
        if (presentation?.Choices is { Count: > 0 } choices) return choices;
        if (slot.ScalarType == "boolean")
            return presentation?.GetBooleanChoicePresentations() ?? [];
        return [];
    }

    internal static IReadOnlyList<string> Choices(Slot slot)
    {
        IReadOnlyList<DefinitionChoicePresentation> presented = ChoicePresentations(slot);
        if (presented.Count > 0) return presented.Select(choice => choice.Label).ToArray();
        DefinitionPath path = EditLocation(slot, 0);
        bool append = slot.IsList && !HasItem(slot, 0);
        DefinitionFieldValidation facts = slot.Form.GetFieldValidation(append ? slot.Location : path);
        JsonElement metadata = slot.IsList ? slot.Schema.Items!.Keywords : slot.Metadata;
        if (facts.RequiresMasking || facts.HasProtectedDescendants) return [];
        if (facts.AllowedValues.Count > 0) return facts.AllowedValues.Select(ChoiceLabel).ToArray();
        return append ? DeclaredChoices(metadata) : [];
    }

    private static string[] DeclaredChoices(JsonElement metadata) =>
        metadata.TryGetProperty("enum", out JsonElement declared) && declared.ValueKind == JsonValueKind.Array
            ? declared.EnumerateArray().Select(ChoiceLabel).ToArray() : [];

    private static string ChoiceLabel(JsonElement choice) =>
        choice.ValueKind == JsonValueKind.String ? choice.GetString()! : choice.GetRawText();

    internal static string FormatDisplayValue(Slot slot, int listIndex = 0)
    {
        if (slot.RequiresMasking) return string.Empty;
        string raw = Read(slot, listIndex);
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        int selected = ChoiceIndex(slot, listIndex);
        IReadOnlyList<DefinitionChoicePresentation> choices = ChoicePresentations(slot);
        return selected >= 0 && selected < choices.Count ? choices[selected].Label : raw;
    }

    internal static DefinitionPath EditLocation(Slot slot, int index) => slot.IsList
        ? slot.ChildLocation(index.ToString(CultureInfo.InvariantCulture)) : slot.Location;

    internal static int ChoiceIndex(Slot slot, int index = 0)
    {
        JsonElement? value = Value(slot);
        if (slot.IsList)
            value = value is { ValueKind: JsonValueKind.Array } rows && index < rows.GetArrayLength() ? rows[index] : null;
        if (value is null) return -1;
        JsonElement metadata = slot.IsList ? slot.Schema.Items!.Keywords : slot.Metadata;
        if (metadata.TryGetProperty("enum", out JsonElement choices)) return FindChoiceIndex(choices: choices, value: value.Value);
        return value.Value.ValueKind == JsonValueKind.True ? 1 : value.Value.ValueKind == JsonValueKind.False ? 0 : -1;
    }

    private static int FindChoiceIndex(JsonElement choices, JsonElement value)
    {
        for (int choice = 0; choice < choices.GetArrayLength(); choice++)
            if (JsonElement.DeepEquals(element1: choices[choice], element2: value)) return choice;
        return -1;
    }

    internal static bool SelectChoice(Slot slot, int choice, int index = 0)
    {
        if (!slot.Form.GetFieldValidation(slot.Location).CanEdit) return false;
        if (slot.IsCheckboxGroup)
        {
            IReadOnlyList<DefinitionChoicePresentation> choices = ChoicePresentations(slot);
            return choice >= 0 && choice < choices.Count && ToggleChoice(slot, choices[choice].Value);
        }
        if (slot.IsList && !HasItem(slot, index) && !AddItem(slot)) return false;
        DefinitionPath path = EditLocation(slot, index);
        JsonElement metadata = slot.IsList ? slot.Schema.Items!.Keywords : slot.Metadata;
        return metadata.TryGetProperty("enum", out _)
            ? slot.Form.SelectChoice(path, choice)
            : slot.Form.SetValue(path, JsonSerializer.SerializeToElement(choice == 1));
    }

    internal static bool AddMapEntry(Slot slot, string key) =>
        slot.IsMap && slot.Form.GetFieldValidation(slot.Location).CanEdit && slot.Form.AddMapEntry(slot.Location, key);

    internal static bool SelectChoicePresentation(Slot slot, DefinitionChoicePresentation choice, int listIndex = 0)
    {
        IReadOnlyList<DefinitionChoicePresentation> choices = ChoicePresentations(slot);
        int index = choices.ToList().FindIndex(item => JsonElement.DeepEquals(element1: item.Value, element2: choice.Value));
        return index >= 0 && SelectChoice(slot, choice: index, index: listIndex);
    }

    internal static bool IsChoiceSelected(Slot slot, JsonElement choice) =>
        Value(slot) is { ValueKind: JsonValueKind.Array } current
        && current.EnumerateArray().Any(item => JsonElement.DeepEquals(element1: choice, element2: item));

    private static bool ToggleChoice(Slot slot, JsonElement choice)
    {
        List<JsonElement> items = Value(slot) is { ValueKind: JsonValueKind.Array } current
            ? current.EnumerateArray().ToList() : [];
        bool removed = items.RemoveAll(item => JsonElement.DeepEquals(element1: item, element2: choice)) > 0;
        if (!removed)
        {
            if (items.Count >= MaximumItems(slot)) return false;
            items.Add(choice);
        }
        return slot.Form.SetValue(slot.Location, JsonSerializer.SerializeToElement(items));
    }

    internal static bool Write(Slot slot, string text, int listIndex = 0)
    {
        if (!slot.Form.GetFieldValidation(slot.Location).CanEdit) return false;
        if (slot.IsObject || slot.IsObjectList) return text.Length == 0;
        string normalized = ResolveEditableChoiceToken(slot, text);
        return slot.IsList ? WriteListItem(slot, listIndex, normalized) : slot.Form.EditValue(slot.Location, normalized);
    }

    private static bool WriteListItem(Slot slot, int listIndex, string normalized)
    {
        int count = ItemCount(slot);
        if (listIndex < 0 || listIndex > count) return false;
        if (listIndex == count && normalized.Length == 0) return true;
        if (count >= MaximumItems(slot) && listIndex == count) return false;
        DefinitionPath itemPath = EditLocation(slot, listIndex);
        if (listIndex < count) return slot.Form.EditValue(itemPath, normalized);
        return AppendListItem(slot, itemPath, normalized);
    }

    private static bool AppendListItem(Slot slot, DefinitionPath itemPath, string normalized)
    {
        // An invalid draft still needs a row for correction. A parsed omission leaves the append slot empty.
        if (DefinitionScalarEditing.TryParse(@type: slot.ScalarType, text: normalized, slot.Schema.Items!.Keywords,
            out JsonElement? scalar) && scalar is null) return true;
        return AddItem(slot) && slot.Form.EditValue(itemPath, normalized);
    }

    private static string ResolveEditableChoiceToken(Slot slot, string text)
    {
        if (string.IsNullOrEmpty(text) || slot.RequiresMasking) return text;
        IReadOnlyList<DefinitionChoicePresentation> choices = ChoicePresentations(slot);
        if (choices.Count == 0) return text;
        // Map an unambiguous localized label back to its canonical wire token while leaving raw tokens intact.
        if (choices.Any(choice => string.Equals(a: choice.WireToken, b: text, StringComparison.Ordinal))) return text;
        DefinitionChoicePresentation[] labelMatches = choices
            .Where(choice => string.Equals(a: choice.Label, b: text, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a: choice.DisplayLabel, b: text, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return labelMatches.Length == 1 ? labelMatches[0].WireToken : text;
    }

    internal static void Remove(Slot slot, int listIndex)
    {
        if (!slot.Form.GetFieldValidation(slot.Location).CanEdit) return;
        if (slot.IsList) slot.Form.RemoveListItem(slot.Location, listIndex);
        else slot.Form.SetValue(slot.Location, null);
    }

    internal static JsonElement? Value(Slot slot)
    {
        return slot.Form.Validate().TryGetEffectiveValue(slot.Location, out JsonElement value) ? value : null;
    }

    private static JsonNode? Node(Slot slot) => Value(slot) is { } value ? JsonNode.Parse(value.GetRawText()) : null;
}
