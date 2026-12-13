namespace Configurator.Presentation;

using Configurator.Core.Definitions;
using Configurator.Presentation.Commands;
using Configurator.Presentation.Projections;

public sealed partial class DefinitionFormModel
{
    /// <summary>
    /// Invalidates outstanding work before publishing a revision. Retirement clears all retained
    /// answers while the immutable index still exists, then detaches the observers.
    /// </summary>
    private sealed class FormLifetime : IDisposable
    {
        internal DefinitionFormModel Form { get; }
        internal DefinitionFormMutationGate Mutations { get; }
        internal object Gate => Mutations.SyncRoot;
        internal DefinitionEditingState Editing { get; }
        internal DefinitionViewState View { get; }
        internal DefinitionFormDisplay Display { get; }
        internal DefinitionFormRendering Rendering { get; }
        internal DefinitionLocalization Localization => Form.Definition.Localization;
        internal HashSet<DefinitionPath> Omitted => Editing.Omitted;
        internal DefinitionFormIndex? Index { get; private set; }
        internal DefinitionFormFacts? Facts { get; set; }
        internal DefinitionFormUndoHistory UndoHistory { get; } = new();
        internal DefinitionWorkspaceBaseline WorkspaceBaseline { get; }
        internal bool Disposed { get; private set; }

        internal ViewCommands ViewCommands { get; }
        internal FieldChanges FieldChanges { get; }
        internal EditorQueries EditorQueries { get; }
        internal EditorStateQueries EditorStateQueries { get; }
        internal FieldValidationQueries FieldValidationQueries { get; }
        internal WorkspaceReview WorkspaceReview { get; }
        internal AnswerSession AnswerSession { get; }
        internal HistoryCommands HistoryCommands { get; }
        internal RootEdits RootEdits { get; }
        internal ContextSelectionCommands ContextSelection { get; }
        internal ConstraintNotices ConstraintNotices { get; }
        internal TransferCommands TransferCommands { get; }
        internal OutputCommands OutputCommands { get; }
        internal CollectionCommands CollectionCommands { get; }
        internal SecretOperations SecretOperations { get; }
        internal NativeProfiles NativeProfiles { get; }
        internal BrowserProfiles BrowserProfiles { get; }
        internal ImportSession Imports { get; }
        internal DocumentLease Documents { get; }

        internal FormLifetime(DefinitionFormModel form, DefinitionSessionPrivacy sessionPrivacy,
            DefinitionEditorVisibilityPolicy editorVisibility)
        {
            Form = form;
            PreparationDefinition definition = form.Definition;
            ViewCommands = new(this);
            FieldChanges = new(this);
            EditorQueries = new(this, new DefinitionEditorDisplay(Localization));
            WorkspaceReview = new(this);
            AnswerSession = new(this);
            HistoryCommands = new(this);
            EditorStateQueries = new(this);
            FieldValidationQueries = new(this);
            RootEdits = new(this);
            ContextSelection = new(this);
            ConstraintNotices = new(this);
            TransferCommands = new(this);
            OutputCommands = new(this);
            CollectionCommands = new(this);
            SecretOperations = new(this);
            NativeProfiles = new(this);
            BrowserProfiles = new(this);
            Imports = new(this);
            Documents = new(this);
            Mutations = new(HistoryCommands.CaptureUndo, HistoryCommands.SettleMutation);
            Editing = new(definition.Fields, sessionPrivacy, (field, readState) =>
                new DefinitionFieldInput(field, Gate, readState, FieldChanges.Edit,
                    (text, value) => FieldChanges.AllowsValue(field, text, value),
                    () => Disposed ? null : EditorQueries.ReadEffectiveValue([field.Id.ToString()]),
                    EditorStateQueries.RecordOverride, Mutations.Notify));
            Display = new(definition);
            View = new(definition.Presentation?.DefaultExperience ?? "configure", editorVisibility)
            {
                Locale = Localization.DefaultLocale
            };
            Index = new DefinitionFormIndex(form.ViewIdentity, definition, Display.Sections, Display.Experiences);
            Rendering = new(form, Editing, View);
            WorkspaceBaseline = new(definition, Editing, Display.Sections, EditorQueries.DataPath);
        }

        internal void InvalidateView()
        {
            Rendering.InvalidatePresentation();
            PublishView(null);
        }

        internal void PublishView(DefinitionFormProjection? updatedProjection)
        {
            Rendering.Invalidate(updatedProjection);
            Form.OnPropertyChanged(nameof(Form.Projection));
            Form.OnPropertyChanged(nameof(Form.VisibleFields));
            Form.OnPropertyChanged(nameof(Form.OptionalEditorsExpanded));
            Mutations.Notify(() => Form.ViewChanged?.Invoke(Form, EventArgs.Empty));
        }

        internal void PublishInput()
        {
            Form.BumpScalarStampEpoch();
            BrowserProfiles.DiscardOutput();
            NativeProfiles.RetireProfilePreparation();
            UndoHistory.MarkChanged();
            SecretOperations.Retire();
            Documents.Retire();
            Imports.Retire();
            Facts = null;
            Display.InvalidateEntries();
            Rendering.Invalidate();
            WorkspaceBaseline.Invalidate();
            Editing.AdvanceRevision();
            OutputCommands.RetireOutputWorkflow(clearHistory: false);
            TransferCommands.RetireTransferReviews();
            Form.OnPropertyChanged(nameof(Form.InputRevision));
            Form.OnPropertyChanged(nameof(Form.HasInputErrors));
            Form.OnPropertyChanged(nameof(Form.HasWorkspaceChanges));
            Form.OnPropertyChanged(nameof(Form.HasAnswerBudgetError));
            Form.OnPropertyChanged(nameof(Form.VisibleFields));
            Mutations.Notify(RaiseInputChanged);
            Form.OnPropertyChanged(nameof(Form.ConfigurationContext));
            Form.OnPropertyChanged(nameof(Form.ConfigurationScopes));
            Form.OnPropertyChanged(nameof(Form.EligibleArtifacts));
        }

        private void RaiseInputChanged()
        {
            List<Exception>? failures = null;
            foreach (EventHandler subscriber in Form.InputChanged?.GetInvocationList() ?? [])
            {
                try { subscriber(Form, EventArgs.Empty); }
                catch (Exception exception) when (Configurator.Core.ExceptionPolicy.IsRecoverable(exception))
                {
                    // Containment reason: Let every input-change subscriber run before propagating the collected observer failures.
                    (failures ??= []).Add(exception);
                }
            }
            if (failures is not null) throw new AggregateException(failures);
        }

        public void Dispose()
        {
            using var mutation = Form.BeginMutation();
            if (Disposed) return;
            Disposed = true;
            NativeProfiles.Dispose();
            OutputCommands.RetireOutputWorkflow(clearHistory: true);
            TransferCommands.RetireTransferReviews();
            UndoHistory.Clear();
            UndoHistory.DiscardPendingEdit();
            WorkspaceBaseline.Retire();
            SecretOperations.Retire();
            SecretOperations.NotifySessions(SecretSessionRetirement.FormDisposed);
            Documents.Dispose();
            Imports.Dispose();
            Editing.Clear();
            Omitted.Clear();
            Display.InvalidateLocalizedLayout();
            Facts = null;
            Rendering.Retire();
            Index = null;
            View.Clear();
            Form.InputChanged = null;
            Form.ViewChanged = null;
            Form.ImportComparisonChanged = null;
        }
    }
}
