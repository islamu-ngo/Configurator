namespace Configurator.Browser.Components.Configuration;

using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;

/// <summary>Rejects stale control events and owns local interaction state for one mounted editor.</summary>
internal sealed class ConfigurationFieldEdits(ConfigurationField owner, ConfigurationFieldView view, ConfigurationFieldRenderState render)
{
    private DefinitionFormModel Form => owner.Form;
    private IReadOnlyList<string> Path => owner.Path;
    private DefinitionNode Schema => owner.Schema;
    private bool _actionsMounted;
    private bool _radiosMounted;
    private long _lastInputRevision = -1;
    private long _secretRevision = -1;
    internal bool Retired { get; private set; }
    internal bool RenderRequested { get; set; }
    internal bool ControlMounted { get; private set; }
    internal long ControlGeneration { get; private set; }
    internal long ActionGeneration { get; private set; }
    internal bool SecretRevealed { get; private set; }
    internal string NewMapKey { get; private set; } = "";
    internal bool InvalidMapKey { get; private set; }
    internal string? FocusMapEntry { get; private set; }
    internal long MapFocusGeneration { get; private set; }
    internal int FocusNewRow { get; private set; } = -1;
    internal bool FocusObjectChildren { get; private set; }
    internal bool FocusAdd { get; set; }
    internal bool FocusAfterAction { get; set; }
    internal string? PendingFocusIdentity { get; private set; }
    internal long PendingFocusRevision { get; private set; } = -1;

    internal void UpdateSecret(bool sessionChanged)
    {
        if (sessionChanged || _secretRevision != Form.InputRevision)
        {
            if (SecretRevealed && view.IsMultilineSecret) ++ControlGeneration;
            SecretRevealed = false;
        }
        _secretRevision = Form.InputRevision;
    }

    internal void UpdateActions(bool actionsMounted, bool sessionChanged)
    {
        if (_actionsMounted != actionsMounted)
        {
            _actionsMounted = actionsMounted;
            ++ActionGeneration;
        }
        if (!actionsMounted || sessionChanged)
        {
            NewMapKey = "";
            FocusMapEntry = null;
        }
    }

    internal void UpdateControl(bool controlMounted, bool radiosMounted)
    {
        if (ControlMounted != controlMounted || _radiosMounted != radiosMounted)
        {
            ControlMounted = controlMounted;
            _radiosMounted = radiosMounted;
            ++ControlGeneration;
        }
    }

    internal void SetInvalid(bool invalid)
    {
        if (view.Invalid != invalid)
        {
            view.Invalid = invalid;
            _ = NotifyValidityAsync();
        }
    }

    private bool IsSynchronizedRevision(long revision) =>
        render.IsSynchronized(expectedRevision: revision, currentRevision: Form.InputRevision);

    private bool IsCurrentControl(DefinitionFormModel form, IReadOnlyList<string> path, long revision, long generation) =>
        !Retired && ControlMounted && generation == ControlGeneration && ReferenceEquals(objA: Form, objB: form) &&
        IsSynchronizedRevision(revision) && Path.SequenceEqual(path);

    internal bool Edit(ChangeEventArgs args, DefinitionFormModel expectedForm, IReadOnlyList<string> expectedPath,
        long expectedRevision, long expectedControlGeneration)
    {
        if (!IsCurrentControl(expectedForm, expectedPath, revision: expectedRevision, generation: expectedControlGeneration)) return false;
        string selection = args.Value?.ToString() ?? "";
        if (selection.Length == 0) { Omit(); return true; }
        if (view.HasChoices)
        {
            if (!int.TryParse(selection, out int index) || index < 0 ||
                index >= view.Choices.GetArrayLength()) return false;
            view.Invalid = !Form.SetValue(view.EditorPath, view.Choices[index]);
            if (view.IsMasked)
            {
                ++ControlGeneration;
                FocusAfterAction = true;
            }
            _ = NotifyValidityAsync();
            return true;
        }
        EditText(selection);
        return true;
    }
    internal bool ToggleItem(string identity, bool selected, DefinitionFormModel expectedForm, IReadOnlyList<string> expectedPath,
        long expectedRevision, long expectedControlGeneration)
    {
        if (!IsCurrentControl(expectedForm, expectedPath, revision: expectedRevision, generation: expectedControlGeneration) || !view.UseCheckboxGroup) return false;
        JsonElement choices = view.ItemSchema.Keywords.GetProperty("enum");
        if (!int.TryParse(identity, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int index)
            || index >= choices.GetArrayLength()) return false;
        JsonElement choice = choices[index];
        List<JsonElement> items = view.Value is { ValueKind: JsonValueKind.Array } current ? [.. current.EnumerateArray()] : [];
        bool present = items.Any(item => JsonElement.DeepEquals(element1: item, element2: choice));
        if (present == selected) return false;
        if (selected) items.Add(choice);
        else items.RemoveAll(item => JsonElement.DeepEquals(element1: item, element2: choice));
        RenderRequested = true;
        view.Invalid = !Form.SetValue(view.EditorPath, JsonSerializer.SerializeToElement(items));
        _ = NotifyValidityAsync();
        return true;
    }
    private void EditText(string? suppliedText)
    {
        if (!view.CanEdit) return;
        RenderRequested = true;
        string text = suppliedText ?? string.Empty;
        view.Invalid = !Form.EditValue(view.EditorPath, text);
        _ = NotifyValidityAsync();
    }
    internal bool EditText(string? text, DefinitionFormModel expectedForm, IReadOnlyList<string> expectedPath, long expectedRevision,
        long expectedControlGeneration, bool changeOnly = false)
    {
        if (!IsCurrentControl(expectedForm, expectedPath, revision: expectedRevision, generation: expectedControlGeneration)) return false;
        if (changeOnly && _lastInputRevision == expectedRevision && view.Text == text) return false;
        bool keepMultilineVisible = view.IsMultilineSecret && SecretRevealed;
        EditText(text);
        if (keepMultilineVisible) { SecretRevealed = true; _secretRevision = Form.InputRevision; }
        _lastInputRevision = changeOnly ? -1 : Form.InputRevision;
        return true;
    }
    private Task NotifyValidityAsync() => owner.ValidationChanged.InvokeAsync((view.ControlId, Path.Count == 0 ? "" : Path[0], view.Invalid));
    internal void SetSecretRevealed(bool revealed)
    {
        RenderRequested = true;
        if (view.IsMultilineSecret && revealed != SecretRevealed)
        {
            ++ControlGeneration;
            if (revealed) FocusAfterAction = true;
        }
        SecretRevealed = revealed;
    }
    private void Omit()
    {
        if (!Form.EditValue(view.EditorPath, null)) return;
        RenderRequested = true;
        view.Invalid = false;
        FocusAfterAction = true;
        _ = NotifyValidityAsync();
    }
    internal void Add()
    {
        FocusNewRow = view.Count;
        if (!Form.AddListItem(view.EditorPath)) FocusNewRow = -1;
        else RememberPendingFocus(DefinitionPath.FromSegments([.. view.EditorPath.Segments,
            FocusNewRow.ToString(System.Globalization.CultureInfo.InvariantCulture)]));
    }
    internal bool IsCurrentAction(DefinitionFormModel form, IReadOnlyList<string> path, long revision, long generation, bool requiresEdit = true) =>
        !Retired && _actionsMounted && generation == ActionGeneration && ReferenceEquals(objA: Form, objB: form) &&
        IsSynchronizedRevision(revision) && Path.SequenceEqual(path) && (!requiresEdit || view.CanEdit);

    internal void OmitCurrent(DefinitionFormModel form, IReadOnlyList<string> path, long revision, long generation)
    {
        if (IsCurrentAction(form, path, revision: revision, generation: generation)) Omit();
    }
    internal void UpdateMapKey(string? key, DefinitionFormModel form, IReadOnlyList<string> path, long revision, long generation)
    {
        if (!IsCurrentAction(form, path, revision: revision, generation: generation)) return;
        NewMapKey = key ?? "";
        InvalidMapKey = false;
    }

    internal void Reset(DefinitionFormModel form, IReadOnlyList<string> path, long revision, long generation)
    {
        if (IsCurrentAction(form, path, revision: revision, generation: generation, requiresEdit: false) && view.CorrectionFacts.CanReset)
        {
            Form.ResetValue(view.EditorPath);
            RenderRequested = true;
            view.Invalid = false;
            _ = NotifyValidityAsync();
        }
    }
    internal Task Suggest(DefinitionFormModel form, IReadOnlyList<string> path, long revision, long generation)
    {
        if (!IsCurrentAction(form, path, revision: revision, generation: generation) || !view.CorrectionFacts.CanApplySuggestion) return Task.CompletedTask;
        if (Schema.PresentationMetadata.SuggestedSource is not null)
        {
            if (!owner.ReviewSuggestion.HasDelegate) throw new InvalidOperationException("suggestion-review-owner-missing");
            return owner.ReviewSuggestion.InvokeAsync(view.EditorPath);
        }
        Form.ApplySuggestion(view.EditorPath);
        RenderRequested = true;
        view.Invalid = false;
        _ = NotifyValidityAsync();
        return Task.CompletedTask;
    }
    internal void SupplyNull(DefinitionFormModel form, IReadOnlyList<string> path, long revision, long generation)
    {
        if (IsCurrentAction(form, path, revision: revision, generation: generation) && view.CorrectionFacts.CanSetNull)
        {
            Form.SetNull(view.EditorPath);
            RenderRequested = true;
            view.Invalid = false;
            _ = NotifyValidityAsync();
        }
    }
    internal void ChooseVariant(string? choice, DefinitionFormModel form, IReadOnlyList<string> path, long revision, long generation)
    {
        if (IsCurrentAction(form, path, revision: revision, generation: generation) &&
            int.TryParse(choice, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int index))
        {
            Form.SelectVariant(view.EditorPath, index);
            _ = NotifyValidityAsync();
        }
    }
    internal void AddMapEntry(DefinitionFormModel form, IReadOnlyList<string> path, long revision, long generation)
    {
        if (!IsCurrentAction(form, path, revision: revision, generation: generation)) return;
        InvalidMapKey = !Form.AddMapEntry(view.EditorPath, NewMapKey);
        if (!InvalidMapKey)
        {
            FocusMapEntry = NewMapKey;
            ++MapFocusGeneration;
            RememberPendingFocus(DefinitionPath.FromSegments([.. view.EditorPath.Segments, NewMapKey]));
            NewMapKey = "";
        }
        _ = NotifyValidityAsync();
    }
    internal void RemoveMapEntry(string name, DefinitionFormModel form, IReadOnlyList<string> path, long revision, long generation)
    {
        if (IsCurrentAction(form, path, revision: revision, generation: generation))
        {
            Form.EditValue(DefinitionPath.FromSegments([.. view.EditorPath.Segments, name]), null);
            FocusMapEntry = null;
            _ = NotifyValidityAsync();
        }
    }
    internal void SupplyObject()
    {
        FocusObjectChildren = true;
        if (!Form.SupplyObject(view.EditorPath)) FocusObjectChildren = false;
        else RememberPendingFocus(view.EditorPath);
    }
    internal void SupplyList() { if (Form.SupplyList(view.EditorPath)) FocusAdd = true; }
    internal void Remove(int index)
    {
        if (!Form.RemoveListItem(view.EditorPath, index)) return;
        FocusAdd = true;
    }
    private void RememberPendingFocus(DefinitionPath location)
    {
        PendingFocusIdentity = Form.GetEditorIdentity(location);
        PendingFocusRevision = Form.InputRevision;
    }
    internal void ClearPendingFocus()
    {
        PendingFocusIdentity = null;
        FocusNewRow = -1;
        FocusObjectChildren = false;
        FocusMapEntry = null;
    }

    internal void Retire()
    {
        Retired = true;
        NewMapKey = "";
        ClearPendingFocus();
        if (view.Invalid) { view.Invalid = false; _ = NotifyValidityAsync(); }
    }
}
