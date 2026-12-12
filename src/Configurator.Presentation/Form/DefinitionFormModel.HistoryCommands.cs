namespace Configurator.Presentation;

public sealed partial class DefinitionFormModel
{
    private sealed class HistoryCommands(FormLifetime lifetime)
    {
        internal void CaptureUndo(string label)
        {
            if (!lifetime.Disposed) lifetime.UndoHistory.BeginEdit(label, lifetime.Editing);
        }

        internal void SettleMutation()
        {
            if (lifetime.UndoHistory.CompleteEdit(!lifetime.Disposed, lifetime.Editing, lifetime.Form.Definition, lifetime.Form.Fields,
                lifetime.AnswerSession.IsSecretPathForUndo))
                NotifyUndoPropertiesChanged();
            if (!lifetime.Disposed) lifetime.Rendering.Reconcile();
        }

        internal bool Undo()
        {
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.UndoHistory.TryPopUndo(out DefinitionAcceptedEditingState? restored, out _) || restored is null)
                    return false;
                AdoptUndoSnapshot(restored);
                return true;
            }
        }

        internal bool Redo()
        {
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.UndoHistory.TryPopRedo(out DefinitionAcceptedEditingState? restored, out _) || restored is null)
                    return false;
                AdoptUndoSnapshot(restored);
                return true;
            }
        }

        private void AdoptUndoSnapshot(DefinitionAcceptedEditingState target)
        {
            using var suspension = lifetime.UndoHistory.SuspendRecording();
            lifetime.Rendering.InvalidateBulkState();
            lifetime.Editing.Restore(target);
            lifetime.PublishInput();
            foreach (DefinitionFieldInput field in lifetime.Form.Fields)
                field.NotifyDocumentChanged();
            NotifyUndoPropertiesChanged();
        }

        internal void NotifyUndoPropertiesChanged()
        {
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.CanUndo));
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.CanRedo));
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.LastUndoLabel));
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.LastRedoLabel));
        }
    }
}
