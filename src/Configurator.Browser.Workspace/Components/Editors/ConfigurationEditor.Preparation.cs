namespace Configurator.Browser.Components.Editors;

using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Presentation;

public partial class ConfigurationEditor
{
    private Action? _retirePreparation;

    private static partial class FilePanelBindings
    {
        internal static async Task PrepareFilesAsync(ConfigurationEditor editor, DefinitionFormModel form, bool draft)
        {
            Task retirement = editor._lifetime.InvalidateOutputAsync();
            using var attempt = new BrowserPreparationAttempt(form, draft, editor._authority.Generation, editor._mountCancellation.Token);
            editor._retirePreparation = attempt.Retire;
            try
            {
                await retirement.ConfigureAwait(continueOnCapturedContext: true);
                if (!OwnsPreparation(editor, attempt)) return;
                editor._activeWorkflowStage = WorkspaceStage.Files;
                if (CaptureAnswers(editor, form, draft) is not { } answers) return;
                using DefinitionPreparationResult prepared = await attempt.PrepareAsync(answers, editor.OperationYield().NextAsync)
                    .ConfigureAwait(continueOnCapturedContext: true);
                if (!OwnsPreparation(editor, attempt) || !Accept(editor, prepared, draft)) return;
                var diagnostics = new List<string>();
                bool staged = await attempt.StageAsync(editor._session, prepared, diagnostics).ConfigureAwait(continueOnCapturedContext: true);
                if (!OwnsPreparation(editor, attempt)) return;
                if (!staged)
                {
                    editor._diagnostics.AddRange(diagnostics);
                    editor._status = new(code: "preparation-rejected", resourceKey: "PreparationRetryStatus");
                    return;
                }
                Publish(editor, attempt, form, answers, draft);
            }
            catch (OperationCanceledException) when (!OwnsPreparation(editor, attempt)) { }
            finally
            {
                if (editor._retirePreparation == attempt.Retire) editor._retirePreparation = null;
            }
        }

        internal static bool OwnsPreparation(ConfigurationEditor editor, BrowserPreparationAttempt attempt) => !editor._disposed && editor._authority.Ready &&
            editor._retirePreparation == attempt.Retire && attempt.IsCurrent(editor.CurrentForm, editor._authority.Generation);

        internal static AnswerSnapshot? CaptureAnswers(ConfigurationEditor editor, DefinitionFormModel form, bool draft)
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

        internal static bool Accept(ConfigurationEditor editor, DefinitionPreparationResult prepared, bool draft)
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

        internal static void Publish(ConfigurationEditor editor, BrowserPreparationAttempt attempt, DefinitionFormModel form, AnswerSnapshot answers, bool draft)
        {
            DefinitionOutputExportContext context = form.CaptureOutputExportContext(
                answers.InputRevision, form.EligibleArtifacts.Select(artifact => artifact.Id));
            attempt.Adopt((metadata, workspace) => editor._prepared.Add(new PreparedArtifact(metadata, workspace, editor.Javascript)));
            editor._hadPreparedOutput = true;
            editor._outputExportContext = context;
            editor._navigation?.RefreshWork(editor, editor._navigationLease);
            bool incompleteDraft = draft && (editor._prepared.Any(item => item.Metadata.IsDraft) ||
                editor._diagnostics.Contains("draft-dependency-unresolved"));
            editor._status = ConfigurationEditorStatus.Prepared(editor._prepared.Count, incompleteDraft);
        }
    }
}
