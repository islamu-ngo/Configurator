namespace Configurator.Terminal;

using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Presentation;

internal static class TerminalFieldLabel
{
    internal static string Render(
        TerminalFieldEditor.Slot slot, DefinitionFormModel form,
        Func<TerminalFieldEditor.Slot[]> visibleSlots, (int Index, int Count) field,
        int itemIndex, string editorText, Func<int, string> number, Func<string, string> text)
    {
        DefinitionEditorPresentation? presentation = slot.Presentation;
        string? rowPrefix = ResolvePublicRowPrefix(slot, form, visibleSlots);
        string? wireSuffix = presentation is { HasCopyableWireToken: true, WireToken.Length: > 0 } &&
            !string.Equals(a: presentation.WireToken, b: slot.Title, StringComparison.Ordinal)
            ? $" [{presentation.WireToken}]"
            : null;
        string valueSummary = !slot.IsContainer && !slot.RequiresMasking &&
            TerminalFieldEditor.ChoicePresentations(slot).Count > 0 &&
            TerminalFieldEditor.FormatDisplayValue(slot, itemIndex) is { Length: > 0 } formatted &&
            !string.Equals(a: formatted, b: editorText, StringComparison.Ordinal)
            ? $" = {formatted}"
            : string.Empty;
        return $"{number(field.Index + 1)}/{number(field.Count)} {rowPrefix}{slot.Title} ({slot.ScalarType}){wireSuffix}{valueSummary}"
            + (slot.IsList ? $" [{number(itemIndex + 1)}/{number(TerminalFieldEditor.ItemCount(slot) + 1)}]" : "")
            + (form.GetEditorState(slot.Location)?.IsRequired == true ? " | " + text("Required") : "")
            + (presentation?.IsDeprecated == true ? " | " + text("DeprecatedBadge") : "")
            + (TerminalFieldEditor.Value(slot) is { ValueKind: JsonValueKind.Null } ? " | " + text("NullValue")
                : form.AnswerOrigin(slot.Location) switch
                {
                    DefinitionAnswerOrigin.Omitted => " | " + text("Omitted"),
                    DefinitionAnswerOrigin.Generated => " | " + text("GeneratedValue"),
                    _ => ""
                });
    }

    private static string? ResolvePublicRowPrefix(TerminalFieldEditor.Slot slot, DefinitionFormModel form,
        Func<TerminalFieldEditor.Slot[]> visibleSlots)
    {
        if (slot.RequiresMasking || slot.Location.Segments.Count < 3) return null;
        DefinitionPath parentPath = DefinitionPath.FromSegments(slot.Location.Segments.Take(slot.Location.Segments.Count - 1));
        if (form.GetFieldValidation(parentPath).HasProtectedDescendants) return null;
        TerminalFieldEditor.Slot? parentSlot = visibleSlots().FirstOrDefault(candidate => candidate.Location.Equals(parentPath));
        return parentSlot is { PreferFallbackTitle: true, Title.Length: > 0 } &&
            !string.Equals(a: parentSlot.Title, b: slot.Title, StringComparison.Ordinal)
            ? parentSlot.Title + " > "
            : null;
    }
}
