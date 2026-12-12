namespace Configurator.Presentation;

using System.Text.Json;
using Configurator.Core.Definitions;

internal sealed record WorkspaceChangeFacts(bool HasChanges, IReadOnlySet<string> ChangedSectionIds);

/// <summary>
/// Bounded (max 32) memory-only undo/redo stack for accepted workspace states.
/// Synchronously retires and purges secret-bearing entries upon consent revocation or disposal.
/// </summary>
public sealed class DefinitionFormUndoHistory
{
    public const int MaxCapacity = 32;

    private readonly List<UndoEntry> _undo = new(MaxCapacity);
    private readonly List<UndoEntry> _redo = new(MaxCapacity);
    private PendingEdit? _pending;
    private int _recordingSuspensions;

    internal DefinitionFormUndoHistory() { }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;
    public string? LastUndoLabel => _undo.Count > 0 ? _undo[^1].Label : null;
    public string? LastRedoLabel => _redo.Count > 0 ? _redo[^1].Label : null;

    /// <summary>History replay and privacy retirement must not enter the history they are changing.</summary>
    internal RecordingSuspension SuspendRecording()
    {
        ++_recordingSuspensions;
        return new(this);
    }

    internal readonly struct RecordingSuspension(DefinitionFormUndoHistory history) : IDisposable
    {
        public void Dispose() => --history._recordingSuspensions;
    }

    internal void BeginEdit(string label, DefinitionEditingState editing)
    {
        if (_recordingSuspensions == 0) _pending = new PendingEdit(label, editing.Capture());
    }

    internal void MarkChanged()
    {
        if (_recordingSuspensions == 0 && _pending is { } pending) pending.Changed = true;
    }

    internal bool CompleteEdit(
        bool canRecord,
        DefinitionEditingState editing,
        PreparationDefinition definition,
        IReadOnlyList<DefinitionFieldInput> fields,
        Func<IReadOnlyList<string>, bool> isSecretPath)
    {
        if (_pending is not { } pending) return false;
        if (!canRecord || _recordingSuspensions != 0 || !pending.Changed)
        {
            DiscardPendingEdit();
            return false;
        }

        Record(pending.Label, before: pending.Before, after: editing.Capture(), definition, fields, isSecretPath);
        _pending = null;
        return true;
    }

    internal void DiscardPendingEdit()
    {
        _pending?.Before.Retire();
        _pending = null;
    }

    private void Record(
        string label,
        DefinitionAcceptedEditingState before,
        DefinitionAcceptedEditingState after,
        PreparationDefinition definition,
        IReadOnlyList<DefinitionFieldInput> fields,
        Func<IReadOnlyList<string>, bool> isSecretOrdinaryOrLiteral)
    {
        var privacy = new DefinitionSnapshotPrivacy(definition, fields, SnapshotPurge.Secrets, isSecretOrdinaryOrLiteral);
        bool touchesSecret = privacy.TouchesPrivacy(before: before, after: after);
        foreach (UndoEntry entry in _redo)
            entry.Retire();
        _redo.Clear();

        if (_undo.Count == MaxCapacity)
        {
            _undo[0].Retire();
            _undo.RemoveAt(0);
        }
        _undo.Add(new UndoEntry(before: before, after: after, label, touchesSecret));
    }

    internal bool TryPopUndo(out DefinitionAcceptedEditingState? target, out string? label)
    {
        if (_undo.Count == 0)
        {
            target = null;
            label = null;
            return false;
        }
        UndoEntry entry = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(entry);
        target = entry.Before.Copy();
        label = entry.Label;
        return true;
    }

    internal bool TryPopRedo(out DefinitionAcceptedEditingState? target, out string? label)
    {
        if (_redo.Count == 0)
        {
            target = null;
            label = null;
            return false;
        }
        UndoEntry entry = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(entry);
        target = entry.After.Copy();
        label = entry.Label;
        return true;
    }

    internal void PurgeSecrets(
        PreparationDefinition definition,
        IReadOnlyList<DefinitionFieldInput> fields,
        Func<IReadOnlyList<string>, bool> isSecretOrdinaryOrLiteral) =>
        PurgePrivacy(undo: _undo, redo: _redo, definition, fields, secretsOnly: true, isSecretOrdinaryOrLiteral);

    internal void PurgeProtected(
        PreparationDefinition definition,
        IReadOnlyList<DefinitionFieldInput> fields,
        Func<IReadOnlyList<string>, bool> isProtectedOrdinaryOrLiteral) =>
        PurgePrivacy(undo: _undo, redo: _redo, definition, fields, secretsOnly: false, isProtectedOrdinaryOrLiteral);

    internal void Clear()
    {
        foreach (UndoEntry entry in _undo) entry.Retire();
        foreach (UndoEntry entry in _redo) entry.Retire();
        _undo.Clear();
        _redo.Clear();
    }

    private static void PurgePrivacy(
        List<UndoEntry> undo,
        List<UndoEntry> redo,
        PreparationDefinition definition,
        IReadOnlyList<DefinitionFieldInput> fields,
        bool secretsOnly,
        Func<IReadOnlyList<string>, bool> isPrivatePath)
    {
        SnapshotPurge purge = secretsOnly ? SnapshotPurge.Secrets : SnapshotPurge.ProtectedHistory;
        var privacy = new DefinitionSnapshotPrivacy(definition, fields, purge, isPrivatePath);
        PurgeStack(undo, privacy);
        PurgeStack(redo, privacy);
    }

    private static void PurgeStack(List<UndoEntry> stack, DefinitionSnapshotPrivacy privacy)
    {
        for (int index = stack.Count - 1; index >= 0; index--)
        {
            UndoEntry entry = stack[index];
            bool entryTouched = entry.TouchesSecret ||
                privacy.TouchesPrivacy(before: entry.Before, after: entry.After);
            privacy.Scrub(entry.Before);
            privacy.Scrub(entry.After);

            if (entryTouched || DefinitionSnapshotPrivacy.SnapshotsEquivalent(a: entry.Before, b: entry.After))
            {
                entry.Retire();
                stack.RemoveAt(index);
            }
        }
    }

    internal enum SnapshotPurge { Secrets, ProtectedHistory, ProtectedBaseline }

    internal static void ScrubSnapshot(
        DefinitionAcceptedEditingState state,
        PreparationDefinition definition,
        IReadOnlyList<DefinitionFieldInput> fields,
        SnapshotPurge purge,
        Func<IReadOnlyList<string>, bool> isPrivatePath) =>
        new DefinitionSnapshotPrivacy(definition, fields, purge, isPrivatePath).Scrub(state);

    internal static WorkspaceChangeFacts CompareWorkspace(
        DefinitionAcceptedEditingState baseline,
        IReadOnlyDictionary<string, JsonElement> current,
        IReadOnlySet<DefinitionPath> omissions,
        IReadOnlyList<DefinitionFieldInput> fields,
        Func<int, DefinitionFieldState> currentInput,
        DefinitionFieldState rootInput,
        IReadOnlyList<DefinitionFormSection> sections,
        Func<IReadOnlyList<string>, DefinitionPath> dataPath,
        bool retainedProfileChanged) =>
        DefinitionWorkspaceChanges.Compare(baseline, current, omissions, fields, currentInput, rootInput,
            sections, dataPath, retainedProfileChanged);

    private sealed class PendingEdit(string label, DefinitionAcceptedEditingState before)
    {
        internal string Label { get; } = label;
        internal DefinitionAcceptedEditingState Before { get; } = before;
        internal bool Changed { get; set; }
    }

    private sealed class UndoEntry(
        DefinitionAcceptedEditingState before,
        DefinitionAcceptedEditingState after,
        string label,
        bool touchesSecret)
    {
        internal DefinitionAcceptedEditingState Before { get; } = before;
        internal DefinitionAcceptedEditingState After { get; } = after;
        internal string Label { get; } = label;
        internal bool TouchesSecret { get; } = touchesSecret;

        internal void Retire()
        {
            Before.Retire();
            After.Retire();
        }
    }
}
