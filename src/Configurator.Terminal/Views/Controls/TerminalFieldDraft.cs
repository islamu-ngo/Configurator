namespace Configurator.Terminal.Views.Controls;

using System.Security.Cryptography;
using System.Text;
using Configurator.Core.Definitions;
using Configurator.Terminal.Buffers;
using Configurator.Terminal.Presenters;
using global::Terminal.Gui.Views;

internal enum TerminalFieldAction { SetNull, Reset, Suggest, SetItemNull, SuggestItem }

/// <summary>Bridges the selected field to the existing public and masked controls.
/// The shared form owns accepted answers and draft text across navigation.</summary>
internal sealed class TerminalFieldDraft(
    TerminalEditorNavigation navigation, TextField input, SecretTextField masked, TerminalSecretBuffer secret)
{
    private bool _valid = true;
    private bool _confirmRemove;

    internal bool Pending { get; private set; }

    internal void Edited()
    {
        Pending = true;
        CancelRemoval();
    }

    internal void BeginRefresh()
    {
        CancelRemoval();
        Pending = false;
        _valid = true;
        masked.ClearSensitiveState();
    }

    internal void Restore()
    {
        string publicText = string.Empty;
        if (navigation.Current is { } slot)
        {
            string text = TerminalFieldEditor.Read(slot, navigation.ItemIndex);
            _valid = !slot.Form.HasInputError(TerminalFieldEditor.EditLocation(slot, navigation.ItemIndex));
            if (!slot.RequiresMasking) publicText = text;
            else if (text.Length > 0) masked.TryReplaceSensitiveInput(text);
        }
        if (input.Text != publicText) input.Text = publicText;
    }

    internal bool Commit()
    {
        if (navigation.Current is not { } slot) return true;
        if (slot.IsMap)
        {
            // A map key is supplied only by the explicit Add action.
            Pending = false;
            return true;
        }
        if (!Pending) return _valid;
        Pending = false;
        string text = slot.RequiresMasking ? ReadMaskedText() : input.Text;
        _valid = TerminalFieldEditor.Write(slot, text, navigation.ItemIndex);
        return _valid;
    }

    internal bool TryAddMapEntry(TerminalFieldEditor.Slot map)
    {
        string key = ReadMaskedText();
        if (!TerminalFieldEditor.AddMapEntry(map, key)) return false;
        navigation.SelectMapEntry(map.ChildLocation(key));
        return true;
    }

    internal DefinitionPath Target(TerminalFieldEditor.Slot slot, TerminalFieldAction action) =>
        action is TerminalFieldAction.SetItemNull or TerminalFieldAction.SuggestItem
            ? TerminalFieldEditor.EditLocation(slot, navigation.ItemIndex)
            : slot.Location;

    internal static bool Apply(TerminalFieldEditor.Slot slot, DefinitionPath path, TerminalFieldAction action)
    {
        var facts = slot.Form.GetFieldValidation(path);
        return action switch
        {
            TerminalFieldAction.SetNull or TerminalFieldAction.SetItemNull => facts.CanSetNull && slot.Form.SetNull(path),
            TerminalFieldAction.Reset => facts.CanReset && slot.Form.ResetValue(path),
            TerminalFieldAction.Suggest or TerminalFieldAction.SuggestItem =>
                facts.CanApplySuggestion && slot.Form.ApplySuggestion(path),
            _ => false
        };
    }

    internal void CancelRemoval() => _confirmRemove = false;

    internal bool TryRemoveItem(TerminalFieldEditor.Slot list)
    {
        if (!_confirmRemove && TerminalFieldEditor.HasItem(list, navigation.ItemIndex))
        {
            _confirmRemove = true;
            return false;
        }
        TerminalFieldEditor.Remove(list, navigation.ItemIndex);
        navigation.SelectAfterRemoval(list);
        return true;
    }

    private string ReadMaskedText()
    {
        byte[] bytes = secret.Count == 0 ? [] : secret.CopyUtf8Bytes();
        try { return Encoding.UTF8.GetString(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
}
