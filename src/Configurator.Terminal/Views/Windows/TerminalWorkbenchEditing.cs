namespace Configurator.Terminal.Views.Windows;

using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal.Operations;
using Configurator.Terminal.Presenters;
using Configurator.Terminal.Views.Controls;
using Configurator.Terminal.Views.Layout;

/// <summary>Edits the current draft and keeps navigation, field validation and keyboard focus in sync.</summary>
internal sealed class TerminalWorkbenchEditing(TerminalWindow window, TerminalArtifactOperation operation,
    TerminalFieldDraft draft, TerminalEditorNavigation navigation, TerminalImportOperation imports,
    TerminalWorkbenchPresentation presentation, TerminalWorkbenchViewport viewport)
{
    private TerminalFieldEditor.Slot? CurrentSlot => navigation.Current;
    internal bool Loading { get; private set; }
    internal bool Pending => draft.Pending;

    internal void UpdateInputs(Action update)
    {
        Loading = true;
        try { update(); }
        finally { Loading = false; }
    }

    internal void EditorChanged()
    {
        if (Loading || window.Lifetime.IsDisposed || window.Lifetime.IsClosing) return;
        draft.Edited();
        imports.RequestCancellationAsync();
        operation.Invalidate();
        if (CurrentSlot is { IsMap: true })
        {
            draft.Commit();
            window.Status("MapKeyHelp");
            return;
        }
        window.Status(CommitField() ? "InputChanged" : "DraftInvalid");
        presentation.ShowFieldLabel(navigation.VisibleSlots());
        presentation.ShowHelp(viewport);
        window.RefreshCommands();
    }

    internal bool CommitField()
    {
        if (window.Lifetime.IsClosing) return false;
        bool pending = draft.Pending;
        bool accepted = draft.Commit();
        if (pending && !accepted) window.Status("DraftInvalid");
        return accepted;
    }

    internal void MoveField(int delta) => MoveField(delta, focusInput: true);

    internal void MoveField(int delta, bool focusInput)
    {
        CommitField();
        if (!navigation.MoveField(delta)) { ShowField(); return; }
        ShowField(preserveLocation: false);
        if (focusInput) FocusInput();
    }

    internal void MoveToSlotBoundary(TerminalFieldBoundary boundary)
    {
        CommitField();
        navigation.MoveToBoundary(boundary);
        ShowField(preserveLocation: false);
    }

    internal void MoveItem(int delta)
    {
        if (CurrentSlot is null || !CurrentSlot.IsList) return;
        CommitField();
        bool reached = navigation.TryMoveItem(delta);
        ShowField();
        if (!reached && delta > 0) window.Status("ListBound");
        FocusInput();
    }

    internal void RemoveItem()
    {
        if (CurrentSlot is null || !CurrentSlot.IsList) return;
        if (!draft.TryRemoveItem(CurrentSlot))
        {
            window.Status("ConfirmRemove");
            return;
        }
        ShowField();
        FocusInput();
    }

    internal void AddItem()
    {
        if (CurrentSlot is { IsMap: true } map)
        {
            if (!draft.TryAddMapEntry(map)) { window.Status("MapKeyInvalid"); return; }
            ShowField(preserveLocation: false);
            FocusInput();
            return;
        }
        if (CurrentSlot is not { IsList: true } collection || !CommitField()) return;
        if (TerminalFieldEditor.ItemCount(collection) >= TerminalFieldEditor.MaximumItems(collection))
        {
            window.Status("ListBound");
            return;
        }
        if (!TerminalFieldEditor.AddItem(collection)) { window.Status("DraftInvalid"); return; }
        navigation.SelectAddedItem(collection);
        if (collection.IsObjectList) { MoveField(1); return; }
        ShowField();
        FocusInput();
    }

    internal void SupplyContainer()
    {
        if (!CommitField()) return;
        if (CurrentSlot is null || !TerminalFieldEditor.Supply(CurrentSlot)) { window.Status("DraftInvalid"); return; }
        ShowField();
        FocusInput();
    }

    internal void ClearContainer()
    {
        if (CurrentSlot is null || !TerminalFieldEditor.Clear(CurrentSlot)) { window.Status("DraftInvalid"); return; }
        navigation.ResetItem();
        ShowField();
        FocusInput();
    }

    internal void ShowField(bool preserveLocation = true)
    {
        window.RefreshLocale();
        presentation.ShowArtifact();
        Loading = true;
        try
        {
            draft.BeginRefresh();
            presentation.ShowFieldLabel(navigation.Refresh(preserveLocation));
            presentation.ShowHelp(viewport);
            draft.Restore();
            viewport.SetEditorVisibility();
            presentation.ShowExperience();
            window.RefreshCommands();
            if (operation.Form.ImportComparison is not null) window.Import.ShowComparison();
        }
        finally { Loading = false; }
    }

    internal void FocusInput()
    {
        if (window.ActiveStage == TerminalWorkbenchStage.Configure) window.Controls.Editor.FocusInput(CurrentSlot);
    }

    internal void CycleExperience()
    {
        var form = operation.Form;
        var experiences = form.Experiences;
        int current = experiences.ToList().FindIndex(item => item.Id == form.SelectedExperienceId);
        form.SelectExperience(experiences[(current + 1) % experiences.Count].Id);
    }

    internal void ToggleOptionalEditors() =>
        operation.Form.SetAllSectionsExpanded(!operation.Form.OptionalEditorsExpanded);
    internal void EditTyped(TerminalFieldAction action)
    {
        if (CurrentSlot is not { } slot) return;
        DefinitionPath path = draft.Target(slot, action);
        if (action is TerminalFieldAction.Suggest or TerminalFieldAction.SuggestItem &&
            slot.Schema.PresentationMetadata.SuggestedSource is not null)
        {
            if (CommitField()) window.Transitions.ReviewTransfer(operation.Form.ReviewSuggestion(path));
            return;
        }
        if (!TerminalFieldDraft.Apply(slot, path, action)) { window.Status("DraftInvalid"); return; }
        ShowField();
        window.Status("InputChanged");
        FocusInput();
    }

    internal void CycleLocale()
    {
        var form = operation.Form;
        var locales = form.Definition.Locales;
        int current = locales.ToList().IndexOf(form.Locale);
        form.SelectLocale(locales[(current + 1) % locales.Count]);
    }

    internal void FocusNextCorrection()
    {
        if (JumpToNextActionable(TerminalCorrectionTarget.Required)) return;
        CommitField();
        foreach (var (literal, diagnostic) in navigation.Corrections())
        {
            if (!operation.Form.FocusEditor(literal)) continue;
            if (FocusDiagnosticTarget(literal, diagnostic)) return;
        }
        window.Status("DraftInvalid");
    }

    internal bool JumpToNextActionable(TerminalCorrectionTarget kind)
    {
        CommitField();
        WorkspaceActionableTarget? target = navigation.NextActionable(kind);
        if (target is null)
        {
            window.Status(kind == TerminalCorrectionTarget.Error ? "PreviewReady" : "DraftInvalid");
            return false;
        }
        if (!operation.Form.FocusEditor(target.DefinitionPath)) return false;
        return FocusDiagnosticTarget(target.DefinitionPath, target.Diagnostic);
    }

    internal void JumpToNextRequired()
    {
        if (!JumpToNextActionable(TerminalCorrectionTarget.Required) &&
            operation.Form.Projection.Navigation.NextRequiredSectionId is { } sectionId)
        {
            window.JumpToSection(sectionId);
        }
    }

    internal void JumpToNextUnvisited()
    {
        string? nextUnvisited = operation.Form.Projection.Navigation.NextUnvisitedSectionId
            ?? window.Controls.Header.Navigator.Sections.FirstOrDefault(s => s.Coverage == SectionReviewCoverage.NotVisited)?.SectionId;
        if (nextUnvisited is not null) window.JumpToSection(nextUnvisited);
    }

    private bool FocusDiagnosticTarget(DefinitionPath literal, DefinitionDiagnostic diagnostic)
    {
        var form = operation.Form;
        window.SetStage(TerminalWorkbenchStage.Configure);
        if (!navigation.TrySelect(literal)) return false;
        ShowField(preserveLocation: false);
        window.StatusCode = diagnostic.Code;
        string guidance = PresentationStrings.FieldCorrection(form.GetFieldValidation(literal), form.Locale);
        window.Controls.Footer.Status.Text = guidance.Length > 0 ? guidance : PresentationStrings.Diagnostic(code: diagnostic.Code, locale: form.Locale);
        FocusInput();
        return true;
    }

    internal bool ToggleCurrentSectionReviewed()
    {
        if (window.ActiveStage != TerminalWorkbenchStage.Configure) return false;
        bool toggled = window.Controls.Header.Navigator.ToggleSelectedReviewed();
        if (toggled) window.Status("SectionReviewedStatus");
        return toggled;
    }

    internal void ToggleNamingMode()
    {
        WorkspaceNamingMode next = operation.Form.WorkspaceNamingMode == WorkspaceNamingMode.Humanized
            ? WorkspaceNamingMode.Technical
            : WorkspaceNamingMode.Humanized;
        operation.Form.SetWorkspaceNamingMode(next);
        presentation.RefreshModeAndNamingLabels();
        ShowField(preserveLocation: true);
    }

    internal bool UndoLastEdit()
    {
        if (!operation.Form.CanUndo) return false;
        window.Controls.Editor.Masked.ClearSensitiveState();
        bool undone = operation.Form.Undo();
        if (undone)
        {
            ShowField(preserveLocation: true);
            window.Status("UndoAction");
            window.RefreshCommands();
        }
        return undone;
    }

    internal void FocusSlotPath(DefinitionPath path)
    {
        window.SetStage(TerminalWorkbenchStage.Configure);
        navigation.TrySelect(path);
        ShowField(preserveLocation: false);
        FocusInput();
    }

    internal void Validate()
    {
        if (!CommitField()) return;
        try
        {
            var validation = operation.Form.CheckConfiguration();
            window.Status(validation.IsReady && !operation.Form.HasInputErrors ? "PreviewReady" : "DraftInvalid",
                validation.Diagnostics);
        }
        catch (DefinitionException) { window.Status("DraftInvalid"); }
    }

}
