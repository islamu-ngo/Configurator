namespace Configurator.Browser.Components.Configuration;

using System.Text.Json;
using Configurator.Browser.Components.Common;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;
using Configurator.Presentation;

internal sealed class ConfigurationFieldView(ConfigurationField owner) : ConfigurationFieldDisplay
{
    protected override DefinitionFormModel Form => owner.Form;
    protected override DefinitionNode Schema => owner.Schema;
    protected override IReadOnlyList<string> Path => owner.Path;
    protected override bool InheritedSecret => owner.InheritedSecret;
    protected override string? TitleOverride => owner.TitleOverride;
    internal override DefinitionPath EditorPath => owner.MountNode.Location;
    internal override string ControlId => owner.MountNode.Identity;
    internal bool Blurred { get; set; }
    internal bool IsVisible => Form.IsEditorVisible(EditorPath);
    internal string Error => ConfigurationFieldFeedback.EditorError(Form, Schema, EditorPath,
        Path.Count > 0 ? Path[0] : string.Empty, owner.Validation, Blurred);
    internal string ConstraintAdvisory => ConfigurationFieldFeedback.Advisory(Form, EditorPath, owner.Validation, Blurred);
    internal string? Help => Metadata?.Instructions ?? Metadata?.Description
        ?? (Schema.Keywords.TryGetProperty("description", out var value) ? value.GetString() : null);
    internal DefinitionNode ObjectSchema => Value is { } value ? DefinitionValidator.SelectVariant(Schema, value) ?? Schema : Schema;
    internal string VariantSelection
    {
        get
        {
            if (Value is not { } value || DefinitionValidator.SelectVariant(Schema, value) is not { } selected) return "";
            for (int index = 0; index < Schema.Variants.Count; index++)
                if (ReferenceEquals(objA: Schema.Variants[index], objB: selected)) return ChoiceIdentity(index);
            return "";
        }
    }
    internal bool HasHelp(bool isMasked) => IsMultilineSecret
        || InputPurposeHelp is not null || (isMasked && Type == "boolean");

    internal string BuildScalarDescribedBy(bool isMasked)
    {
        var ids = new List<string>(3);
        if (HasHelp(isMasked)) ids.Add(ControlId + "-help");
        ids.Add(ControlId + "-error");
        if (Schema.Secret is not null) ids.Add(ControlId + "-rules");
        if (ConstraintAdvisory.Length > 0) ids.Add(ControlId + "-advisory");
        return string.Join(' ', ids);
    }
    internal bool Required => Path.Count == 0 || (Form.GetEditorState(EditorPath)?.IsRequired ?? owner.RequiredOverride ?? false);
    internal bool HasOptionalChildren => ObjectSchema.HasOptionalDescendant;
    internal bool OptionalEditorsExpanded => Form.IsEditorExpanded(EditorPath);
    internal bool UseRadios => !IsMasked && (
        (!HasChoices && Type == "boolean" && Metadata?.Widget != DefinitionFieldWidget.Switch) ||
        (HasChoices && Metadata?.Widget == DefinitionFieldWidget.Radio));
    internal bool UseChoiceCards => !IsMasked && HasChoices && Type is not ("object" or "array")
        && Metadata?.Widget == DefinitionFieldWidget.ChoiceCards;
    internal bool UseCheckboxGroup => !IsMasked && Type == "array"
        && Metadata?.Widget == DefinitionFieldWidget.CheckboxGroup && ItemSchema.Keywords.TryGetProperty("enum", out _);
    internal IReadOnlyList<ChoiceFieldOption> ChoiceOptions => Choices.EnumerateArray().Select((choice, index) =>
        new ChoiceFieldOption(Identity: ChoiceIdentity(index), Value: Display(choice), Title: ChoiceLabel(index, choice),
            Explanation: Metadata?.Choices.ElementAtOrDefault(index)?.Explanation)).ToArray();
    internal IReadOnlyList<ChoiceFieldOption> ItemChoiceOptions
    {
        get
        {
            DefinitionNode item = ItemSchema;
            return item.Keywords.GetProperty("enum").EnumerateArray().Select((choice, index) =>
            {
                DefinitionChoice? metadata = item.OptionMetadata.ElementAtOrDefault(index);
                string label = metadata?.DisplayLabel is { Length: > 0 } declared ? declared : Display(choice);
                return new ChoiceFieldOption(Identity: ChoiceIdentity(index), Value: Display(choice), Title: label.Length == 0 ? Ui("EmptyString") : label,
                    Explanation: metadata?.Explanation);
            }).ToArray();
        }
    }
    internal IReadOnlySet<string> SelectedItemIdentities
    {
        get
        {
            var selected = new HashSet<string>(StringComparer.Ordinal);
            if (Value is not { ValueKind: JsonValueKind.Array } items) return selected;
            int index = 0;
            foreach (JsonElement choice in ItemSchema.Keywords.GetProperty("enum").EnumerateArray())
            {
                if (items.EnumerateArray().Any(item => JsonElement.DeepEquals(element1: item, element2: choice))) selected.Add(ChoiceIdentity(index));
                index++;
            }
            return selected;
        }
    }
    internal int ResolvedRows => Metadata?.Rows is > 0 and <= 64 ? Metadata.Rows.Value : 8;
    internal string? ArrayItemTitle(int index)
    {
        if (Metadata?.ItemTitlePath is not { } path) return null;
        if (Value is not { ValueKind: JsonValueKind.Array } array || index < 0 || index >= array.GetArrayLength()) return null;
        if (ReadProperty(array[index], path) is not { } current) return null;
        if (current.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined or JsonValueKind.Object or JsonValueKind.Array) return null;
        string text = Display(current);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }
    internal bool IsDuplicateArrayItem(int row)
    {
        if (Metadata?.UniqueBy is not { Count: > 0 } keys) return false;
        if (Value is not { ValueKind: JsonValueKind.Array } array) return false;
        int len = array.GetArrayLength();
        if (row < 0 || row >= len) return false;
        string? target = KeyFor(array[row], keys);
        if (target is null) return false;
        int matches = 0;
        for (int i = 0; i < len; i++)
            if (string.Equals(a: KeyFor(array[i], keys), b: target, StringComparison.Ordinal) && ++matches > 1) return true;
        return false;
    }

    private static JsonElement? ReadProperty(JsonElement current, DefinitionPath path)
    {
        foreach (string segment in path.Segments)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out JsonElement next)) return null;
            current = next;
        }
        return current;
    }

    private string? KeyFor(JsonElement item, IReadOnlyList<DefinitionPath> keys)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        var parts = new string[keys.Count];
        for (int k = 0; k < keys.Count; k++)
        {
            if (ReadProperty(item, keys[k]) is not { } value || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
            parts[k] = Display(value);
        }
        return string.Join('\u001F', parts);
    }

    internal Dictionary<string, object> BuildInputAttributes(DefinitionFieldValidation facts, string error)
    {
        var attributes = new Dictionary<string, object>
        {
            ["name"] = ControlId,
            ["autocomplete"] = Autocomplete(facts.CanEdit),
            ["spellcheck"] = "false",
            ["aria-invalid"] = Invalid || error.Length > 0 ? "true" : "false",
            ["aria-describedby"] = BuildScalarDescribedBy(facts.RequiresMasking)
        };
        if (!facts.RequiresMasking) AddWidgetAttributes(attributes);
        return attributes;
    }

    private void AddWidgetAttributes(Dictionary<string, object> attributes)
    {
        if (!string.IsNullOrWhiteSpace(Metadata?.Placeholder))
            attributes["placeholder"] = Metadata.Placeholder;
        if (Metadata?.Widget is DefinitionFieldWidget.MultiLine or DefinitionFieldWidget.Markdown or DefinitionFieldWidget.Code)
        {
            attributes["data-widget"] = Metadata.Widget switch
            {
                DefinitionFieldWidget.MultiLine => "multiline",
                DefinitionFieldWidget.Markdown => "markdown",
                DefinitionFieldWidget.Code => "code",
                _ => "auto"
            };
            if (Metadata.Widget == DefinitionFieldWidget.Code && !string.IsNullOrWhiteSpace(Metadata.Syntax))
                attributes["data-syntax"] = Metadata.Syntax;
        }
    }
    internal int MaximumItems => Schema.Keywords.TryGetProperty("maxItems", out var value) ? value.GetInt32() : CompositionLimits.DefaultSequenceEntries;
    internal int Count => Value is { ValueKind: JsonValueKind.Array } value ? value.GetArrayLength() : 0;
    internal string Text => TextFor(CanEdit);
    internal string TextFor(bool canEdit) => !canEdit ? string.Empty : !owner.LiteralPath && Path.Count == 1
        ? RootInput!.Text
        : Form.ReadDraftText(EditorPath) ?? (Value is { } value ? Display(value) : string.Empty);
    internal DefinitionNode ItemSchema => Form.GetListItemMetadata(EditorPath);
    internal override JsonElement? Value
    {
        get
        {
            if (owner.LiteralPath)
                return Form.Validate().TryGetEffectiveValue(EditorPath, out var effective) ? effective : null;
            var input = RootInput!;
            if (!input.TryValue(out JsonElement? supplied) || supplied is not { } value) return null;
            return ResolveNestedValue(value);
        }
    }

    private JsonElement? ResolveNestedValue(JsonElement value)
    {
        foreach (string segment in Path.Skip(1))
        {
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty(segment, out var child)) value = child;
            else if (value.ValueKind == JsonValueKind.Array && int.TryParse(segment, out int index) && index >= 0 && index < value.GetArrayLength()) value = value[index];
            else return null;
        }
        return value;
    }
    protected override string Display(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
}
