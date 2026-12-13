namespace Configurator.Terminal.Views.Windows;

using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal.Operations;
using Configurator.Terminal.Presenters;
using Configurator.Terminal.Resources;
using Configurator.Terminal.Views.Controls;
using Configurator.Terminal.Views.Dialogs;
using global::Terminal.Gui.App;

/// <summary>Coordinates section selection and modal commands against the active field and rechecks selection before applying a choice.</summary>
internal sealed class TerminalWorkbenchNavigation(TerminalWindow window, IApplication application,
    TerminalArtifactOperation operation, TerminalEditorNavigation navigation)
{
    private TerminalFieldEditor.Slot? CurrentSlot => navigation.Current;

    internal void JumpToSection(string sectionId)
    {
        var section = operation.Form.Projection.Sections
            .FirstOrDefault(item => string.Equals(a: item.Id, b: sectionId, StringComparison.Ordinal));
        if (section is null) return;

        operation.Form.RecordSectionOpened(sectionId, acknowledgeNewlyRelevant: true);
        window.SectionNavigator.Refresh();

        foreach (DefinitionPath path in section.Paths)
        {
            if (path.Segments.Count == 0) continue;
            if (operation.Form.FocusEditor(path, preserveDiscovery: true))
            {
                window.FocusSlotPath(path);
                return;
            }
        }
        foreach (string fieldId in section.Fields)
        {
            FieldDefinition field = operation.Form.GetFieldEditor(fieldId).Input.Definition;
            DefinitionPath candidate = DefinitionPath.FromSegments([field.Name]);
            if (operation.Form.FocusEditor(candidate, preserveDiscovery: true))
            {
                window.FocusSlotPath(candidate);
                return;
            }
        }
    }

    internal void ActivateSectionsShortcut()
    {
        if (window.TooSmall) return;
        if (window.SidebarVisible) window.SectionNavigator.SetFocus();
        else OpenSectionsModal();
    }

    internal void OpenSectionsModal()
    {
        if (window.TooSmall) return;
        TerminalSectionNavigator.ShowModal(application, operation.Form, JumpToSection);
    }

    internal void OpenShortcutsDialog()
    {
        if (window.TooSmall) return;
        window.CommitField();
        using var dialog = new TerminalShortcutsDialog(operation.Form.Locale, application);
        application.Run(dialog);
    }

    internal void OpenChoiceDialog()
    {
        if (window.TooSmall || CurrentSlot is not { } slot) return;
        IReadOnlyList<DefinitionChoicePresentation> choices = TerminalFieldEditor.ChoicePresentations(slot);
        if (choices.Count == 0) return;
        long revision = slot.Form.InputRevision;
        string? currentWire = CurrentToken(slot, choices);
        using var dialog = new TerminalChoiceDialog(choices, locale: slot.Form.Locale, currentWireToken: currentWire, application,
            slot.IsCheckboxGroup ? choice => TerminalFieldEditor.IsChoiceSelected(slot, choice.Value) : null);
        application.Run(dialog);
        if (window.Lifetime.IsInteractive && dialog.SelectedChoice is { } picked)
            ApplyChoice(slot, revision, picked);
    }

    private string? CurrentToken(TerminalFieldEditor.Slot slot, IReadOnlyList<DefinitionChoicePresentation> choices)
    {
        if (slot.IsCheckboxGroup) return null;
        int index = TerminalFieldEditor.ChoiceIndex(slot, navigation.ItemIndex);
        return index >= 0 && index < choices.Count ? choices[index].WireToken : null;
    }

    private void ApplyChoice(TerminalFieldEditor.Slot slot, long revision, DefinitionChoicePresentation picked)
    {
        if (ReferenceEquals(objA: slot.Form, objB: operation.Form) && slot.Form.InputRevision == revision &&
            CurrentSlot?.Identity == slot.Identity && TerminalFieldEditor.SelectChoicePresentation(slot, picked, navigation.ItemIndex))
        {
            window.ShowField();
            if (!slot.RequiresMasking) window.Feedback.Text = TerminalDisplayText.SingleLine(slot.IsCheckboxGroup
                ? (TerminalFieldEditor.IsChoiceSelected(slot, picked.Value) ? "[x] " : "[ ] ") + picked.Label
                : picked.Label);
            window.FocusInput();
        }
    }

    internal void OpenDiscoveryDialog()
    {
        if (window.TooSmall) return;
        window.CommitField();
        using var dialog = new TerminalDiscoveryDialog(operation.Form, application);
        application.Run(dialog);
        if (window.Lifetime.IsInteractive && dialog.SelectedPath is { } selected)
            window.FocusSlotPath(selected);
    }

    internal void OpenDocumentDialog()
    {
        if (window.TooSmall || operation.Form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets) return;
        window.CommitField();
        using var dialog = new TerminalDocumentDialog(operation.Form, DefinitionDocumentRepresentation.Canonical, application: application);
        application.Run(dialog);
        if (window.Lifetime.IsInteractive) window.ShowField(preserveLocation: true);
    }

    internal void CycleChoice()
    {
        if (CurrentSlot is null) return;
        if (CurrentSlot.IsCheckboxGroup)
        {
            OpenChoiceDialog();
            return;
        }
        if (CurrentSlot.Schema.Variants.Count > 0)
        {
            CycleVariant(CurrentSlot);
            return;
        }
        CycleValue(CurrentSlot);
    }

    private void CycleVariant(TerminalFieldEditor.Slot slot)
    {
        int currentVariant = slot.Schema.Variants.ToList().FindIndex(variant => ReferenceEquals(objA: variant, objB: slot.ObjectSchema));
        int nextVariant = (currentVariant + 1) % slot.Schema.Variants.Count;
        if (!operation.Form.SelectVariant(slot.Location, nextVariant)) { window.Status("DraftInvalid"); return; }
        window.ShowField();
        if (CurrentSlot is { } current)
            window.Feedback.Text = TerminalDisplayText.SingleLine(operation.Form.GetVariantTitle(current.Location, nextVariant) ?? "");
        window.FocusInput();
    }

    private void CycleValue(TerminalFieldEditor.Slot original)
    {
        var choices = TerminalFieldEditor.Choices(original);
        if (choices.Count == 0) return;
        if (!window.CommitField() || CurrentSlot is not { } slot) return;
        int current = TerminalFieldEditor.ChoiceIndex(slot, navigation.ItemIndex);
        if (current < 0 && (slot.IsList ? TerminalFieldEditor.HasItem(slot, navigation.ItemIndex)
            : TerminalFieldEditor.Value(slot) is not null))
        {
            window.Status("DraftInvalid");
            return;
        }
        int next = (current + 1) % choices.Count;
        if (!TerminalFieldEditor.SelectChoice(slot, choice: next, index: navigation.ItemIndex)) { window.Status("DraftInvalid"); return; }
        window.ShowField();
        if (CurrentSlot is { RequiresMasking: false })
            window.Feedback.Text = TerminalDisplayText.SingleLine($"{window.LocalizedNumber(next + 1)}/{window.LocalizedNumber(choices.Count)} " + choices[next]);
        window.FocusInput();
    }
}
