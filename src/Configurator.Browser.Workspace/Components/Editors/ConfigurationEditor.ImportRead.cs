namespace Configurator.Browser.Components.Editors;

using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.JSInterop;

public partial class ConfigurationEditor
{
    private BrowserOperationYield OperationYield() => new(_comparisonRendering ??=
        Javascript.InvokeAsync<IJSObjectReference>("import", "./js/configuration-rendering.js").AsTask());

    private static partial class ImportPanelBindings
    {
        internal static BrowserImportAttempt BeginImport(ConfigurationEditor editor)
        {
            var attempt = new BrowserImportAttempt(editor.CurrentForm!, artifactId: editor._importArtifact, purpose: editor._importPurpose, editor._authority.Generation);
            editor._retireImport = attempt.Retire;
            editor._navigation?.RefreshWork(editor, editor._navigationLease);
            editor.StateHasChanged();
            return attempt;
        }

        internal static bool OwnsImport(ConfigurationEditor editor, BrowserImportAttempt attempt) => !editor._disposed && editor._authority.Ready &&
            editor._retireImport == attempt.Retire && attempt.IsCurrent(editor.CurrentForm, editor._authority.Generation);

        internal static void FinishImport(ConfigurationEditor editor, BrowserImportAttempt attempt, bool releaseFileControl)
        {
            if (editor._retireImport != attempt.Retire) return;
            editor._retireImport = null;
            editor._navigation?.RefreshWork(editor, editor._navigationLease);
            if (releaseFileControl)
            {
                ++editor._fileKey;
                editor._focus.RequestFocus(FocusTarget.Import);
            }
            if (!editor._disposed) editor.StateHasChanged();
        }

        internal static async Task AdoptComparison(ConfigurationEditor editor, DefinitionImportFacts report)
        {
            if (editor._disposed || !editor._authority.Ready || editor.ImportPending || !ReferenceEquals(objA: editor.CurrentForm?.ImportComparison, objB: report)) return;
            using var attempt = BeginImport(editor);
            try { await AdoptComparisonAsync(editor, attempt, report, editor.OperationYield()).ConfigureAwait(continueOnCapturedContext: true); }
            catch (OperationCanceledException) when (attempt.Token.IsCancellationRequested) { }
            finally { FinishImport(editor, attempt, releaseFileControl: false); }
        }

        internal static async Task AdoptComparisonAsync(ConfigurationEditor editor, BrowserImportAttempt attempt, DefinitionImportFacts report, BrowserOperationYield rendering)
        {
            await rendering.NextAsync(attempt.Token).ConfigureAwait(continueOnCapturedContext: true);
            if (!OwnsImport(editor, attempt) || !ReferenceEquals(objA: attempt.Form.ImportComparison, objB: report)) return;
            DefinitionImportResult result = await attempt.Form.AdoptImportComparisonAsync(rendering.NextAsync, attempt.Token)
                .ConfigureAwait(continueOnCapturedContext: true);
            if (editor._disposed || !editor._authority.Ready || !ReferenceEquals(objA: attempt.Form, objB: editor.CurrentForm)) return;
            // A successful adoption raises InputChanged and retires its own generation exactly once.
            if (result.Succeeded
                ? editor._authority.Generation == attempt.Generation + 1 && attempt.Form.InputRevision == attempt.Revision + 1
                : OwnsImport(editor, attempt))
                ReportAdoption(editor, attempt.Form, result);
        }

#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
        private static long[] ReadEditorOwnership(object owner)
        {
            var component = (ConfigurationEditor)owner;
            var active = component._retireImport?.Target as BrowserImportAttempt;
            return [component._authority.Generation, active?.OwnsBuffer == true ? 1 : 0,
                component.ImportPending ? 1 : 0, active?.Token.CanBeCanceled == true ? 1 : 0, component._disposed ? 1 : 0];
        }
#endif
    }
}
