namespace Configurator.Terminal.Presenters;

using Configurator.Presentation;
using Configurator.Terminal.Resources;

/// <summary>Renders the selected schema guidance and value-free validation feedback.</summary>
internal static class TerminalFieldHelp
{
    internal static string Render(TerminalFieldEditor.Slot? slot, int itemIndex)
    {
        if (slot is null) return string.Empty;
        var form = slot.Form;
        string text = slot.Help;
        bool hasItem = slot.IsList && TerminalFieldEditor.HasItem(slot, itemIndex);
        var location = hasItem ? TerminalFieldEditor.EditLocation(slot, itemIndex) : slot.Location;
        Append(PresentationStrings.FieldCorrection(form.GetFieldValidation(location), form.Locale));

        text += VariantPosition(slot);
        if (slot.IsMap)
            text = TerminalStrings.Get(key: "MapKeyHelp", locale: form.Locale) + (text.Length > 0 ? "\n" + text : "");
        if (hasItem)
            Append(TerminalStrings.FormatHelp(form.GetEditorPresentation(location), slot.Schema.Items!.Keywords, form.Locale));
        if (slot is { RequiresMasking: true, IsObject: false, IsObjectList: false })
        {
            var rules = form.GetSecretValidation(TerminalFieldEditor.EditLocation(slot, itemIndex));
            Append(string.Join("\n", rules.Requirements.Select(rule => rule.Message)
                .Concat(rules.Failures.Select(rule => TerminalStrings.Get(key: "SecretRuleFailed", locale: form.Locale) + " " + rule.Message))));
        }
        return text;

        void Append(string line)
        {
            if (line.Length > 0) text += (text.Length > 0 ? "\n" : "") + line;
        }
    }

    private static string VariantPosition(TerminalFieldEditor.Slot slot)
    {
        if (slot.Schema.Variants.Count == 0) return string.Empty;
        int selected = slot.Schema.Variants.ToList().FindIndex(variant => ReferenceEquals(objA: variant, objB: slot.ObjectSchema));
        if (selected < 0) return string.Empty;
        var culture = TerminalStrings.Culture(slot.Form.Locale);
        return $"\n{(selected + 1).ToString(culture)}/{slot.Schema.Variants.Count.ToString(culture)} " +
            slot.Form.GetVariantTitle(slot.Location, selected);
    }
}
