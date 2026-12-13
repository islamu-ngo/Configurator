namespace Configurator.Terminal.Presenters;

using System.Globalization;
using Configurator.Core.Definitions;
using Configurator.Presentation;

internal enum TerminalWorkbenchStage { Configure, ReviewAndImport, FilesAndSave }
internal enum TerminalFieldBoundary { First, Last }
internal enum TerminalCorrectionTarget { Error, Required }

/// <summary>Tracks the logical editor across disclosure changes and collection edits.
/// The window decides when to commit a draft, render the selection and move keyboard focus.</summary>
internal sealed class TerminalEditorNavigation(DefinitionFormModel form)
{
    private readonly TerminalFieldEditor _editor = new(form);
    private int _correctionIndex = -1;

    internal TerminalFieldEditor.Slot? Current { get; private set; }
    internal int FieldIndex { get; private set; }
    internal int ItemIndex { get; private set; }

    internal TerminalFieldEditor.Slot[] VisibleSlots() =>
        _editor.Slots.Where(slot => form.IsEditorVisible(slot.Location)).ToArray();

    internal TerminalFieldEditor.Slot[] Refresh(bool preserveLocation)
    {
        var slots = VisibleSlots();
        if (preserveLocation && Current is { } previous)
        {
            int current = Array.FindIndex(slots, slot => slot.Identity == previous.Identity);
            if (current >= 0) FieldIndex = current;
        }
        FieldIndex = Math.Clamp(value: FieldIndex, min: 0, max: Math.Max(val1: 0, val2: slots.Length - 1));
        Current = slots.Length == 0 ? null : slots[FieldIndex];
        if (Current is { IsList: true } list)
            ItemIndex = Math.Clamp(value: ItemIndex, min: 0, max: TerminalFieldEditor.LastItemPosition(list));
        return slots;
    }

    internal bool MoveField(int delta)
    {
        if (Current is { } previous) form.MarkFieldTouched(previous.Location);
        var slots = VisibleSlots();
        if (slots.Length == 0) return false;
        int current = Current is null ? 0 : Array.FindIndex(slots, slot => slot.Identity == Current.Identity);
        FieldIndex = (Math.Max(val1: 0, val2: current) + delta + slots.Length) % slots.Length;
        if (Current is { IsObjectList: true } collection && delta > 0)
        {
            var row = collection.ChildLocation(ItemIndex.ToString(CultureInfo.InvariantCulture));
            int first = Array.FindIndex(slots, slot => slot.Location.Segments.Count > row.Segments.Count
                && slot.Location.Segments.Take(row.Segments.Count).SequenceEqual(row.Segments));
            if (first >= 0) FieldIndex = first;
        }
        ItemIndex = 0;
        return true;
    }

    internal void MoveToBoundary(TerminalFieldBoundary boundary)
    {
        FieldIndex = boundary == TerminalFieldBoundary.Last ? Math.Max(val1: 0, val2: VisibleSlots().Length - 1) : 0;
        ItemIndex = 0;
    }

    internal bool TryMoveItem(int delta)
    {
        if (Current is not { IsList: true } list) return false;
        int requested = ItemIndex + delta;
        ItemIndex = Math.Clamp(value: requested, min: 0, max: TerminalFieldEditor.LastItemPosition(list));
        return requested == ItemIndex;
    }

    internal void SelectAddedItem(TerminalFieldEditor.Slot list) =>
        ItemIndex = TerminalFieldEditor.ItemCount(list) - 1;

    internal void SelectAfterRemoval(TerminalFieldEditor.Slot list) =>
        ItemIndex = Math.Min(val1: ItemIndex, val2: Math.Max(val1: 0, val2: TerminalFieldEditor.ItemCount(list) - 1));

    internal void ResetItem() => ItemIndex = 0;

    internal void SelectMapEntry(DefinitionPath location)
    {
        form.FocusEditor(location);
        FieldIndex = Array.FindIndex(VisibleSlots(), slot => slot.Location.Equals(location));
    }

    internal bool TrySelect(DefinitionPath location)
    {
        var slots = VisibleSlots();
        int index = Array.FindIndex(slots, slot => slot.Location.Equals(location));
        // A scalar list uses one editor for every row. Exact map keys take precedence.
        if (index < 0 && location.TryGetArrayIndex(location.Segments.Count - 1, out int row))
        {
            index = Array.FindIndex(slots, slot => slot.IsList &&
                slot.Location.Segments.SequenceEqual(location.Segments.SkipLast(1)));
            if (index >= 0) ItemIndex = row;
        }
        if (index < 0) return false;
        FieldIndex = index;
        return true;
    }

    internal WorkspaceActionableTarget? NextActionable(TerminalCorrectionTarget target)
    {
        var navigation = form.Projection.Navigation;
        return target == TerminalCorrectionTarget.Error
            ? form.ResolveNextErrorTarget(navigation.NextErrorSectionId)
            : form.ResolveNextActionableTarget(navigation.NextRequiredSectionId);
    }

    internal IEnumerable<(DefinitionPath Location, DefinitionDiagnostic Diagnostic)> Corrections()
    {
        var diagnostics = form.InputDiagnostics.Concat(form.Validate().Diagnostics).ToArray();
        for (int offset = 0; offset < diagnostics.Length; offset++)
        {
            _correctionIndex = (_correctionIndex + 1) % diagnostics.Length;
            DefinitionDiagnostic diagnostic = diagnostics[_correctionIndex];
            DefinitionPath literal;
            if (diagnostic.Location is { } location)
            {
                if (!form.TryResolveCorrectionPath(diagnostic.FieldId, location, out literal)) continue;
            }
            else
            {
                literal = diagnostic.FieldId.Length == 0
                    ? DefinitionPath.FromSegments(diagnostic.RelativePath)
                    : DefinitionPath.FromSegments([
                        form.GetFieldEditor(diagnostic.FieldId).Input.Definition.Name, .. diagnostic.RelativePath]);
            }
            yield return (literal, diagnostic);
        }
    }
}
