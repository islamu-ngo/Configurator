namespace Configurator.Terminal.Presenters;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal.Resources;

/// <summary>Projects literal root coordinates into the same native slots used by ordinary fields.</summary>
internal sealed class TerminalRootEditor(DefinitionFormModel form)
{
    internal IReadOnlyList<TerminalFieldEditor.Slot> Slots =>
        Expand(new(form, DefinitionPath.FromSegments([]))
        {
            Field = null,
            Schema = form.Definition.Configuration,
            FallbackTitle = TerminalStrings.Get(key: "ConfigurationRoot", locale: form.Locale)
        }).ToArray();

    internal IEnumerable<TerminalFieldEditor.Slot> Expand(TerminalFieldEditor.Slot current)
    {
        if (form.GetEditorState(current.Location) is { IsActive: false }) yield break;
        yield return current;
        if (TerminalFieldEditor.Value(current) is { ValueKind: JsonValueKind.Null }) yield break;
        if (current.Schema.Type == DefinitionNodeType.Mapping)
        {
            foreach (var slot in ExpandMapping(current)) yield return slot;
        }
        else if (current.IsObjectList)
        {
            foreach (var slot in ExpandList(current)) yield return slot;
        }
    }

    private IEnumerable<TerminalFieldEditor.Slot> ExpandMapping(TerminalFieldEditor.Slot current)
    {
        DefinitionNode active = current.ObjectSchema;
        foreach ((string name, DefinitionNode property) in active.Properties)
            foreach (var slot in Expand(new(form, current.ChildLocation(name)) { Field = current.Field, Schema = property }))
                yield return slot;
        if (active.AdditionalProperties is { } entry &&
            TerminalFieldEditor.Value(current) is { ValueKind: JsonValueKind.Object } mapping)
            foreach (var slot in ExpandEntries(current, active: active, entry: entry, mapping)) yield return slot;
    }

    private IEnumerable<TerminalFieldEditor.Slot> ExpandEntries(
        TerminalFieldEditor.Slot current, DefinitionNode active, DefinitionNode entry, JsonElement mapping)
    {
        bool protectKeys = form.GetFieldValidation(current.Location).HasProtectedDescendants ||
            IsProtectedSchema(entry);
        int ordinal = 0;
        foreach (JsonProperty property in mapping.EnumerateObject().Where(property =>
            !active.Properties.ContainsKey(property.Name)))
        {
            ordinal++;
            string trimmed = protectKeys ? string.Empty : property.Name.Trim();
            string fallback = trimmed.Length > 0
                ? trimmed
                : TerminalStrings.Get(key: "MapEntry", locale: form.Locale) + " " + ordinal.ToString(TerminalStrings.Culture(form.Locale));
            foreach (var slot in Expand(new(form, current.ChildLocation(property.Name))
            {
                Field = current.Field,
                Schema = entry,
                FallbackTitle = fallback,
                PreferFallbackTitle = !protectKeys && trimmed.Length > 0
            }))
                yield return slot;
        }
    }

    private IEnumerable<TerminalFieldEditor.Slot> ExpandList(TerminalFieldEditor.Slot current)
    {
        DefinitionFieldValidation listFacts = form.GetFieldValidation(current.Location);
        DefinitionPath? titlePath = !listFacts.HasProtectedDescendants
            ? form.GetEditorPresentation(current.Location)?.ItemTitlePath
            : null;
        JsonElement? arrayValue = titlePath is not null ? TerminalFieldEditor.Value(current) : null;
        int count = TerminalFieldEditor.ItemCount(current);
        for (int index = 0; index < count; index++)
        {
            string? resolvedTitle = titlePath is not null &&
                arrayValue is { ValueKind: JsonValueKind.Array } array &&
                index < array.GetArrayLength()
                ? ResolveScalarPointer(array[index], titlePath)
                : null;
            foreach (var slot in Expand(new(form, current.ChildLocation(index.ToString(CultureInfo.InvariantCulture)))
            {
                Field = current.Field,
                Schema = current.Schema.Items!,
                FallbackTitle = resolvedTitle,
                PreferFallbackTitle = !string.IsNullOrEmpty(resolvedTitle)
            }))
                yield return slot;
        }
    }

    private static string? ResolveScalarPointer(JsonElement element, DefinitionPath path)
    {
        JsonElement current = element;
        foreach (string segment in path.Segments)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current))
                return null;
        }
        return current.ValueKind switch
        {
            JsonValueKind.String => current.GetString()?.Trim(),
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => current.GetRawText(),
            _ => null
        };
    }

    private static bool IsProtectedSchema(DefinitionNode node) =>
        node.Keywords.TryGetProperty("x-configurator", out JsonElement ext) &&
        ext.TryGetProperty("sensitivity", out JsonElement sens) &&
        sens.ValueKind == JsonValueKind.String &&
        !string.Equals(a: sens.GetString(), b: "public", StringComparison.Ordinal);
}
