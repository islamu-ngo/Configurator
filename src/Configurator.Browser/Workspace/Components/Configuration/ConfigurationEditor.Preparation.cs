namespace Configurator.Browser.Components.Configuration;

using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Presentation;

public partial class ConfigurationEditor
{
    /// <summary>Stages a single revision privately until every artifact has a current, successful workspace.</summary>
    private sealed class Preparation(ConfigurationEditor editor, DefinitionFormModel form, bool draft)
    {
        private readonly DefinitionSessionPrivacy _privacy = form.SessionPrivacy;
        private readonly long _inputRevision = form.InputRevision;
        private readonly long _generation = editor._generation + 1;
        private readonly List<PreparedArtifact> _staged = [];

        private bool IsCurrent => !editor._disposed && editor._ready && _generation == editor._generation
            && ReferenceEquals(objA: form, objB: editor.CurrentForm)
            && form.InputRevision == _inputRevision && form.SessionPrivacy == _privacy;

        public async Task ExecuteAsync()
        {
            await editor._lifetime.InvalidateOutputAsync().ConfigureAwait(continueOnCapturedContext: true);
            if (!IsCurrent) return;
            editor._activeWorkflowStage = WorkspaceStage.Files;
            if (CaptureAnswers() is not { } answers) return;

            DefinitionPreparationResult? prepared = null;
            CancellationToken cancellation = editor._mountCancellation.Token;
            try
            {
                prepared = draft
                    ? await DefinitionPreparationSession.PrepareActiveDraftAsync(
                        editor.Definition.Preparation, answers, YieldAsync, cancellation).ConfigureAwait(continueOnCapturedContext: true)
                    : await DefinitionPreparationSession.PrepareActiveAsync(
                        editor.Definition.Preparation, answers, YieldAsync, cancellation).ConfigureAwait(continueOnCapturedContext: true);
                if (!IsCurrent || !Accept(prepared)) return;
                await StageBundleAsync(prepared, answers).ConfigureAwait(continueOnCapturedContext: true);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                foreach (PreparedArtifact artifact in _staged)
                    await artifact.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
                prepared?.Dispose();
            }
        }

        private AnswerSnapshot? CaptureAnswers()
        {
            AnswerSnapshot answers;
            try { answers = form.Snapshot(); }
            catch (DefinitionException)
            {
                editor._status = new(code: "answer-budget-exceeded", resourceKey: "AnswersBudgetExceededStatus");
                editor._diagnostics.Add("answer-budget-exceeded");
                return null;
            }
            if (form.HasAnswerBudgetError)
            {
                editor._status = new(code: "answer-budget-exceeded", resourceKey: "InputBudgetExceededStatus");
                editor._diagnostics.Add("answer-budget-exceeded");
                return null;
            }
            if (!form.HasInputErrors) return answers;
            editor._validation = draft ? DefinitionValidator.ValidateDraft(editor.Definition.Preparation, answers) : form.Validate();
            editor._stages.RevealCorrections();
            editor._diagnostics.Add("input-type-invalid");
            editor._status = new(code: "input-type-invalid", resourceKey: "InputTypeInvalidStatus");
            return null;
        }

        private async ValueTask YieldAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!IsCurrent) throw new OperationCanceledException(token);
            await editor._imports.YieldComparisonAsync(token).ConfigureAwait(continueOnCapturedContext: true);
            if (!IsCurrent) throw new OperationCanceledException(token);
        }

        private bool Accept(DefinitionPreparationResult prepared)
        {
            editor._validation = prepared.Validation;
            bool accepted = draft
                ? prepared.Artifacts.Count > 0 && prepared.Diagnostics.All(item => item.Code is "draft-dependency-unresolved" or "artifact-omitted")
                : prepared.Succeeded;
            if (!accepted)
            {
                editor._stages.RevealCorrections();
                editor._diagnostics.AddRange(prepared.Diagnostics.Select(item => $"{item.FieldId}: {item.Code}"));
                editor._status = new(code: "preparation-rejected", resourceKey: "PreparationRejectedStatus");
                return false;
            }
            if (draft) editor._diagnostics.AddRange(prepared.Diagnostics.Select(item => item.Code));
            return true;
        }

        private async Task StageBundleAsync(DefinitionPreparationResult prepared, AnswerSnapshot answers)
        {
            if (!IsCurrent) return;
            foreach (DefinitionArtifact artifact in prepared.Artifacts)
            {
                if (!await StageAsync(artifact, prepared).ConfigureAwait(continueOnCapturedContext: true)) return;
                if (!IsCurrent) return;
            }
            Publish(answers);
        }

        private async Task<bool> StageAsync(DefinitionArtifact artifact, DefinitionPreparationResult prepared)
        {
            using DefinitionPreparedAdoption operation = DefinitionPresentationOperation.Adopt(
                artifact, draft ? prepared.Completions : null);
            WorkspaceId.TryCreate(Guid.NewGuid().ToString("N"), out var workspaceId);
            var workspace = editor._session.CreateWorkspace(workspaceId, operation);
            bool retained = false;
            try
            {
                workspace.Activate();
                await workspace.ExecuteAsync(Guid.NewGuid()).ConfigureAwait(continueOnCapturedContext: true);
                if (!IsCurrent) return false;
                if (workspace.Result is not DefinitionPreparationMetadata { Succeeded: true } metadata)
                {
                    if (workspace.Result is DefinitionPreparationMetadata failure) editor._diagnostics.AddRange(failure.DiagnosticCodes);
                    editor._status = new(code: "preparation-rejected", resourceKey: "PreparationRetryStatus");
                    return false;
                }
                _staged.Add(new PreparedArtifact(metadata, workspace, editor.Javascript));
                retained = true;
                return true;
            }
            finally { if (!retained) workspace.Dispose(); }
        }

        private void Publish(AnswerSnapshot answers)
        {
            DefinitionOutputExportContext context = form.CaptureOutputExportContext(
                answers.InputRevision, form.EligibleArtifacts.Select(artifact => artifact.Id));
            editor._prepared.AddRange(_staged);
            editor._hadPreparedOutput = true;
            editor._outputExportContext = context;
            _staged.Clear();
            editor._navigation?.RefreshWork(editor, editor._navigationLease);
            bool incompleteDraft = draft && (editor._prepared.Any(item => item.Metadata.IsDraft) ||
                editor._diagnostics.Contains("draft-dependency-unresolved"));
            editor._status = ConfigurationEditorStatus.Prepared(editor._prepared.Count, incompleteDraft);
        }
    }
}
