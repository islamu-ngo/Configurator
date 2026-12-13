namespace Configurator.Terminal.Views.Controls;

using System.Text;
using Configurator.Core.Definitions;
using Configurator.Core.Secrets;
using Configurator.Presentation;
using Configurator.Terminal.Presenters;
using Configurator.Terminal.Resources;
using Configurator.Terminal.Views.Layout;
using global::Terminal.Gui.Input;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

/// <summary>Projects the current editable field and its permitted actions onto the window's controls.</summary>
internal sealed class TerminalConfigureStage
{
    internal required Button ReuseValue { get; init; }
    internal required Button Experience { get; init; }
    internal required Button OptionalEditors { get; init; }
    internal required Button Locale { get; init; }
    internal required Button Correction { get; init; }
    internal required Label FieldLabel { get; init; }
    internal required View HelpPane { get; init; }
    internal required Label Help { get; init; }
    internal required TextField Value { get; init; }
    internal required SecretTextField Masked { get; init; }
    internal required Button PreviousField { get; init; }
    internal required Button NextField { get; init; }
    internal required Button ApplyField { get; init; }
    internal required Button Choice { get; init; }
    internal required Button ChoiceList { get; init; }
    internal required Button AddItem { get; init; }
    internal required Button SupplyContainer { get; init; }
    internal required Button ClearContainer { get; init; }
    internal required Button SetNull { get; init; }
    internal required Button Reset { get; init; }
    internal required Button Suggest { get; init; }
    internal required Button GenerateSecret { get; init; }
    internal required Button SecretOptions { get; init; }
    internal required Button RevealSecret { get; init; }
    internal required Button CopySecret { get; init; }
    internal required Button PreviousItem { get; init; }
    internal required Button NextItem { get; init; }
    internal required Button RemoveItem { get; init; }
    internal required Button ItemNull { get; init; }
    internal required Button ItemSuggestion { get; init; }

    internal void Attach(View owner)
    {
        Experience.HotKeySpecifier = (Rune)0xffff;
        HelpPane.ViewportSettings |= ViewportSettingsFlags.HasVerticalScrollBar;
        HelpPane.Add(Help);
        HelpPane.KeyDown += (_, key) =>
        {
            if (key == Key.CursorDown) { HelpPane.ScrollVertical(1); key.Handled = true; }
            else if (key == Key.CursorUp) { HelpPane.ScrollVertical(-1); key.Handled = true; }
            else if (key == Key.PageDown) { HelpPane.ScrollVertical(Math.Max(val1: 1, val2: HelpPane.Viewport.Height - 1)); key.Handled = true; }
            else if (key == Key.PageUp) { HelpPane.ScrollVertical(-Math.Max(val1: 1, val2: HelpPane.Viewport.Height - 1)); key.Handled = true; }
        };
        owner.Add(Experience, OptionalEditors, Locale, Correction, FieldLabel, HelpPane, Value, Masked,
            PreviousField, NextField, ApplyField, Choice, ChoiceList, SupplyContainer, ClearContainer, AddItem,
            PreviousItem, NextItem, RemoveItem, SetNull, Reset, Suggest, ReuseValue, ItemNull, ItemSuggestion,
            GenerateSecret, SecretOptions, RevealSecret, CopySecret);
    }

    internal void Arrange(TerminalWorkbenchLayout layout)
    {
        layout.Buttons(Experience, OptionalEditors, Locale, Correction);
        layout.Row(FieldLabel);
        layout.FieldEditor(HelpPane, Help, Value, Masked);
        layout.Buttons(PreviousField, NextField, ApplyField, Choice, ChoiceList,
            AddItem, PreviousItem, NextItem, RemoveItem,
            SupplyContainer, ClearContainer,
            SetNull, Reset, Suggest, ReuseValue, ItemNull, ItemSuggestion,
            GenerateSecret, SecretOptions, RevealSecret, CopySecret);
    }

    internal void SetVisible(bool guided, TerminalEditorNavigation navigation, DefinitionFormModel form)
    {
        var slot = navigation.Current;
        Experience.Visible = guided;
        OptionalEditors.Visible = guided;
        Locale.Visible = guided;
        Correction.Visible = guided;
        FieldLabel.Visible = guided;
        HelpPane.Visible = guided;
        Help.Visible = guided;
        bool secret = ShowInput(guided, slot);
        PreviousField.Visible = guided;
        NextField.Visible = guided;
        ApplyField.Visible = guided;

        ShowContainers(guided, slot, form.Locale);
        ShowChoices(guided, slot, form.Locale);
        ShowEditingActions(guided, slot, form);
        ShowListActions(guided, slot, form, navigation.ItemIndex);
        ShowSecretActions(secret ? slot : null, form.Locale);
    }

    private bool ShowInput(bool guided, TerminalFieldEditor.Slot? slot)
    {
        bool scalar = guided && slot is { IsObject: false, IsObjectList: false, IsCheckboxGroup: false }
            && (!slot.IsList || TerminalFieldEditor.MaximumItems(slot) > 0);
        Value.Visible = scalar && slot is { RequiresMasking: false };
        bool secret = scalar && slot is { RequiresMasking: true };
        Masked.Visible = secret || (guided && slot is { IsMap: true });
        return secret;
    }

    private void ShowContainers(bool guided, TerminalFieldEditor.Slot? slot, string locale)
    {
        AddItem.Visible = guided && (slot is { IsList: true, IsCheckboxGroup: false } or { IsMap: true });
        AddItem.Text = TerminalStrings.Get(key: slot is { IsMap: true } ? "AddMapEntry" : "AddItem", locale: locale);
        SupplyContainer.Visible = guided && slot is { IsContainer: true } && slot.Schema.Variants.Count == 0;
        ClearContainer.Visible = guided && slot is not null && slot.Location.Segments.Count > 0;
        ClearContainer.Text = TerminalStrings.Get(key: "OmitValue", locale: locale);
    }

    private void ShowChoices(bool guided, TerminalFieldEditor.Slot? slot, string locale)
    {
        bool hasVariants = slot is not null && slot.Schema.Variants.Count > 0;
        int choiceCount = slot is null ? 0 : TerminalFieldEditor.ChoicePresentations(slot).Count;
        bool hasAnyChoices = hasVariants || choiceCount > 0 || HasRawChoices(slot);
        Choice.Visible = guided && hasAnyChoices;
        Choice.Text = TerminalStrings.Get(key: hasVariants ? "ChooseVariant" : "Choose", locale: locale);
        ChoiceList.Visible = guided && !hasVariants && choiceCount > 0 && slot is { IsCheckboxGroup: false };
    }

    private static bool HasRawChoices(TerminalFieldEditor.Slot? slot) =>
        slot is not null && TerminalFieldEditor.Choices(slot).Count > 0;

    private void ShowEditingActions(bool guided, TerminalFieldEditor.Slot? slot, DefinitionFormModel form)
    {
        DefinitionFieldValidation? facts = slot is null ? null : form.GetFieldValidation(slot.Location);
        bool canEdit = facts is { CanEdit: true };
        Value.ReadOnly = Masked.ReadOnly = !canEdit;
        AddItem.Enabled = SupplyContainer.Enabled = Choice.Enabled = ChoiceList.Enabled = canEdit;
        ClearContainer.Enabled = facts is { CanOmit: true };
        SetNull.Visible = guided && facts is { CanSetNull: true };
        Reset.Visible = guided && facts is { CanReset: true };
        Suggest.Visible = guided && facts is { CanApplySuggestion: true };
        ReuseValue.Visible = guided && slot?.Schema.PresentationMetadata.SuggestedSource is not null;
    }

    private void ShowListActions(bool guided, TerminalFieldEditor.Slot? slot, DefinitionFormModel form, int itemIndex)
    {
        PreviousItem.Visible = NextItem.Visible = RemoveItem.Visible =
            guided && slot is { IsList: true, IsCheckboxGroup: false };
        DefinitionFieldValidation? itemFacts = guided && slot is { IsList: true, IsObjectList: false, IsCheckboxGroup: false }
            && TerminalFieldEditor.HasItem(slot, itemIndex)
                ? form.GetFieldValidation(TerminalFieldEditor.EditLocation(slot, itemIndex))
                : null;
        ItemNull.Visible = itemFacts?.CanSetNull == true;
        ItemSuggestion.Visible = itemFacts?.CanApplySuggestion == true;
    }

    private void ShowSecretActions(TerminalFieldEditor.Slot? slot, string locale)
    {
        GenerateSecret.Visible = slot is not null;
        SecretOptions.Visible = slot is not null && HasConfigurableSecretOptions(slot);
        RevealSecret.Visible = slot is not null;
        CopySecret.Visible = slot is not null;
        RevealSecret.Text = TerminalStrings.Get(key: Masked.IsRevealed ? "HideSecret" : "ShowSecret", locale: locale);
    }

    internal void FocusInput(TerminalFieldEditor.Slot? slot)
    {
        if (slot is null) { Value.SetFocus(); return; }
        if (slot.Schema.Variants.Count > 0 || slot.IsCheckboxGroup) Choice.SetFocus();
        else if (slot.IsMap) Masked.SetFocus();
        else if (slot.IsObject) SupplyContainer.SetFocus();
        else if (slot.IsObjectList) AddItem.SetFocus();
        else if (slot.IsList && TerminalFieldEditor.MaximumItems(slot) == 0) SupplyContainer.SetFocus();
        else if (slot.RequiresMasking) Masked.SetFocus();
        else Value.SetFocus();
    }

    internal static bool HasConfigurableSecretOptions(TerminalFieldEditor.Slot slot)
    {
        DefinitionSecretSpecification? policy = (slot.IsList ? slot.Schema.Items : slot.Schema)?.Secret;
        return policy is not null && SecretGenerationBounds.From(policy).SupportsOptions;
    }
}
