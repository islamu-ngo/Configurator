namespace Configurator.Browser.Components.Configuration;

using Configurator.Browser.Services;
using Configurator.Presentation;

public partial class ConfigurationEditor
{
    private sealed class FilePublication(ConfigurationEditor editor)
    {
        public string Readiness
        {
            get
            {
                if (editor.CurrentForm!.RequiresBrowserProfileComposition) return "blocked";
                WorkspaceProgressSummary summary = editor.CurrentForm!.Projection.ProgressSummary;
                return editor.CurrentForm.ConfigurationContext is { IsReady: false } || editor.CurrentForm.HasInputErrors || editor.CurrentForm.HasAnswerBudgetError ||
                       summary.TotalInvalidCount > 0 || summary.MissingRequired > summary.DeferredSecretCount
                    ? "blocked" : summary.DeferredSecretCount > 0 ? "deferred" : "complete";
            }
        }

        public async Task PrepareAsync(bool draft)
        {
            if (editor._disposed || !editor._ready) return;
            if (editor.CurrentForm!.RequiresBrowserProfileComposition)
            {
                editor._status = new(code: "profile-private-output-required", resourceKey: "ProfilePrivateOutputRequired");
                return;
            }
            if (editor._activeWorkflowStage != WorkspaceStage.Files)
                editor._stages.SelectWorkflowStage(WorkspaceStage.Files);
            DefinitionFormModel form = editor.CurrentForm!;
            var operation = new Preparation(editor, form, draft);
            await operation.ExecuteAsync().ConfigureAwait(continueOnCapturedContext: true);
        }

        public async Task ExportAllAsync(bool archive)
        {
            DefinitionFormModel form = editor.CurrentForm!;
            long view = editor._viewGeneration;
            if (!editor.IsCurrentView(form, view) || !editor._ready || !editor.IsFilesSurfaceActive
                || editor._prepared.Count == 0 || editor._outputExportContext is not { } exportContext) return;
            editor._lastAggregateExportWasArchive = archive;
            if (editor._prepared.Count == 1)
            {
                if (archive) await DownloadAsync(editor._prepared[0]).ConfigureAwait(continueOnCapturedContext: true);
                else await CopyAsync(editor._prepared[0]).ConfigureAwait(continueOnCapturedContext: true);
                return;
            }
            await ExportBundleAsync(form, view, exportContext, archive).ConfigureAwait(continueOnCapturedContext: true);
        }

        private async Task ExportBundleAsync(DefinitionFormModel form, long view, DefinitionOutputExportContext exportContext, bool archive)
        {
            editor._lifetime.InvalidateImport();
            long generation = editor._generation;
            editor._bundleExport ??= new BrowserArtifactBundleExport(editor.Javascript);
            var snapshot = editor._prepared.ToArray();
            var entries = snapshot.Select(artifact => (artifact.Metadata.FileName!, artifact.Workspace.Output)).ToArray();
            if (!editor._bundleExport.SetOutput(entries, archive, editor._mountCancellation.Token))
            {
                editor._status = new(code: "aggregate-export-rejected", resourceKey: "AggregateExportRejectedStatus");
                return;
            }
            bool exposed = archive
                ? await editor._bundleExport.DownloadAsync().ConfigureAwait(continueOnCapturedContext: true)
                : await editor._bundleExport.CopyAsync().ConfigureAwait(continueOnCapturedContext: true);
            if (!IsCurrentBundle(form, view: view, generation: generation, snapshot)) return;
            if (exposed)
                form.RecordOutputExport(exportContext, snapshot.Select(artifact => artifact.Metadata.ArtifactId!),
                    archive ? DefinitionOutputDeliveryKind.DownloadRequested : DefinitionOutputDeliveryKind.ClipboardCopied);
            editor._status = archive ? ConfigurationEditorStatus.ArchiveExport(exposed) : ConfigurationEditorStatus.ClipboardExport(exposed);
        }

        private bool IsCurrentBundle(DefinitionFormModel form, long view, long generation, PreparedArtifact[] snapshot) =>
            editor.IsCurrentView(form, view) && editor._ready && generation == editor._generation && snapshot.Length == editor._prepared.Count
            && snapshot.SequenceEqual(editor._prepared);

        public async Task CopyAsync(PreparedArtifact artifact)
        {
            DefinitionFormModel form = editor.CurrentForm!;
            long view = editor._viewGeneration;
            if (!IsCurrentExport(artifact, form, view) || editor._outputExportContext is not { } exportContext) return;
            editor._lifetime.InvalidateImport();
            if (!artifact.Export.HasOutput) artifact.Export.SetOutput(artifact.Workspace.Output);
            bool copied = await artifact.Export.CopyAsync().ConfigureAwait(continueOnCapturedContext: true);
            if (!IsCurrentExport(artifact, form, view)) return;
            if (copied) form.RecordOutputExport(exportContext, [artifact.Metadata.ArtifactId!], DefinitionOutputDeliveryKind.ClipboardCopied);
            artifact.StatusKey = copied ? "ArtifactCopiedStatus" : "ClipboardUnavailableStatus";
            artifact.StatusCode = copied ? "copied" : "clipboard-unavailable";
        }
        public async Task DownloadAsync(PreparedArtifact artifact)
        {
            DefinitionFormModel form = editor.CurrentForm!;
            long view = editor._viewGeneration;
            if (!IsCurrentExport(artifact, form, view) || editor._outputExportContext is not { } exportContext) return;
            editor._lifetime.InvalidateImport();
            if (!artifact.Export.HasOutput) artifact.Export.SetOutput(artifact.Workspace.Output);
            bool downloaded = await artifact.Export.DownloadAsync(artifact.Metadata.FileName!, artifact.Metadata.MediaType!).ConfigureAwait(continueOnCapturedContext: true);
            if (!IsCurrentExport(artifact, form, view)) return;
            if (downloaded) form.RecordOutputExport(exportContext, [artifact.Metadata.ArtifactId!], DefinitionOutputDeliveryKind.DownloadRequested);
            artifact.StatusKey = downloaded ? "DownloadRequestedStatus" : "DownloadUnavailableStatus";
            artifact.StatusCode = downloaded ? "download-requested" : "download-unavailable";
        }
        public async Task RevealAsync(PreparedArtifact artifact)
        {
            DefinitionFormModel form = editor.CurrentForm!;
            long view = editor._viewGeneration;
            if (!IsCurrentExport(artifact, form, view)) return;
            editor._lifetime.InvalidateImport();
            if (artifact.Revealed)
            {
                artifact.Revealed = false;
                await artifact.Export.InvalidateAsync().ConfigureAwait(continueOnCapturedContext: true);
                if (!IsCurrentExport(artifact, form, view)) return;
                artifact.StatusKey = "PreviewHiddenStatus";
                artifact.StatusCode = "preview-hidden";
                return;
            }
            if (artifact.View?.PreviewElement is not { } preview) return;
            if (!artifact.Export.HasOutput) artifact.Export.SetOutput(artifact.Workspace.Output);
            artifact.Revealed = true;
            editor.StateHasChanged();
            bool revealed = await artifact.Export.RevealAsync(preview).ConfigureAwait(continueOnCapturedContext: true);
            if (!IsCurrentExport(artifact, form, view)) return;
            artifact.Revealed = revealed;
            artifact.StatusKey = revealed ? "PreviewRevealedStatus" : "PreviewUnavailableStatus";
            artifact.StatusCode = revealed ? "preview-revealed" : "preview-unavailable";
        }
        private bool IsCurrentExport(PreparedArtifact artifact, DefinitionFormModel form, long view) =>
            editor.IsCurrentView(form, view) && editor._ready && editor.IsFilesSurfaceActive && editor._prepared.Contains(artifact);
    }
}
