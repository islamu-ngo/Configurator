namespace Configurator.Presentation;

using Configurator.Core.Definitions;

/// <summary>Owns the workspace checkpoint and its change facts under the form's mutation gate.</summary>
internal sealed class DefinitionWorkspaceBaseline(PreparationDefinition definition, DefinitionEditingState editing,
    IReadOnlyList<DefinitionFormSection> sections, Func<IReadOnlyList<string>, DefinitionPath> dataPath)
{
    private DefinitionAcceptedEditingState _checkpoint = editing.Capture();
    private WorkspaceChangeFacts? _changes;
    private bool _retainedProfileChanged;

    internal WorkspaceChangeFacts Changes =>
        _changes ??= DefinitionFormUndoHistory.CompareWorkspace(_checkpoint, editing.Root, editing.Omitted,
            editing.Fields, editing.Input, editing.RootInput, sections, dataPath, _retainedProfileChanged);

    internal void AdoptCurrent()
    {
        _checkpoint.Retire();
        _checkpoint = editing.Capture();
        _retainedProfileChanged = false;
    }

    internal void MarkRetainedProfileChanged() => _retainedProfileChanged = true;

    internal void ScrubProtected(bool configurationProtected, Func<IReadOnlyList<string>, bool> isProtectedPath)
    {
        DefinitionFormUndoHistory.ScrubSnapshot(_checkpoint, definition, editing.Fields,
            DefinitionFormUndoHistory.SnapshotPurge.ProtectedBaseline, isProtectedPath);
        // A whole-field retirement leaves an omission that suppresses its default. It is not a user edit.
        foreach (DefinitionFieldInput field in editing.Fields)
            if (configurationProtected || DefinitionSecretPolicy.DeclaresProtected(field.Definition.Node))
            {
                DefinitionPath path = dataPath([field.Definition.Id.ToString()]);
                if (editing.Omitted.Contains(path)) _checkpoint.Omitted.Add(path);
            }
        _retainedProfileChanged = false;
        Invalidate();
    }

    internal void ScrubSecrets(Func<IReadOnlyList<string>, bool> isSecretPath)
    {
        DefinitionFormUndoHistory.ScrubSnapshot(_checkpoint, definition, editing.Fields,
            DefinitionFormUndoHistory.SnapshotPurge.Secrets, isSecretPath);
    }

    internal void Invalidate() => _changes = null;

    internal void Retire()
    {
        _checkpoint.Retire();
        Invalidate();
    }
}
