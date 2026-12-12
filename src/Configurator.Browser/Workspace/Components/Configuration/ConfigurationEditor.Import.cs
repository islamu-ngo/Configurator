namespace Configurator.Browser.Components.Configuration;

using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

public partial class ConfigurationEditor
{
    private sealed class FileImport(ConfigurationEditor editor)
    {
        public void RefreshImportArtifacts()
        {
            editor.ImportArtifacts = editor.CurrentForm!.EligibleArtifacts.ToArray();
            AnswerSnapshot snapshot;
            try { snapshot = editor.CurrentForm.Snapshot(); }
            catch (DefinitionException)
            {
                editor._importCapabilities = new Dictionary<string, DefinitionImportCapability>();
                return;
            }
            editor._importCapabilities = editor.ImportArtifacts.ToDictionary(artifact => artifact.Id,
                artifact => DefinitionImport.GetCapability(editor.Definition.Preparation, artifact.Id, snapshot), StringComparer.Ordinal);
        }

        public void ChangeImportFormat(ChangeEventArgs args)
        {
            string? artifactId = args.Value?.ToString();
            if (!editor.ImportArtifacts.Any(item => item.Id == artifactId)) return;
            editor._lifetime.InvalidateImport();
            editor._importArtifact = artifactId!;
            editor._status = new(code: "import-format-changed", resourceKey: "ImportFormatChangedStatus");
        }
        public void SelectCurrentImportArtifact()
        {
            editor._importOutputSelection = editor._layout.OutputSelection;
            var artifacts = editor.ImportArtifacts.Select(artifact => artifact.Id).ToArray();
            if (editor.OutputSelector is { } selector)
            {
                artifacts = editor.CurrentForm!.Validate().TryGetEffectiveValue(selector.Location, out var value)
                    ? selector.Options.FirstOrDefault(option => option.Value == value.GetString())?.ArtifactIds
                        .Where(id => artifacts.Contains(id, StringComparer.Ordinal)).ToArray() ?? []
                    : [];
            }
            editor._importArtifact = editor.CurrentForm!.ConfigurationContext?.PrimaryArtifactId is { } primary && artifacts.Contains(primary, StringComparer.Ordinal)
                ? primary : artifacts.Length == 1 ? artifacts[0] : string.Empty;
        }
        public void ChangeImportPurpose(ChangeEventArgs args)
        {
            if (args.Value is not ("compare" or "fill")) return;
            editor._lifetime.InvalidateImport();
            editor._importPurpose = (string)args.Value;
            editor._status = new(code: "import-purpose-changed", resourceKey: "ImportPurposeChangedStatus");
        }
        private void ClearComparison()
        {
            editor._lifetime.InvalidateImport();
            editor._status = new(code: "import-cleared", resourceKey: "ImportClearedStatus");
            editor._focus.RequestFocus(FocusTarget.Import);
        }
        public void ClearComparison(DefinitionImportFacts report)
        {
            if (ReferenceEquals(objA: editor.CurrentForm?.ImportComparison, objB: report)) ClearComparison();
        }
        public void CancelComparison(long generation)
        {
            if (generation == editor._generation) ClearComparison();
        }
        public async Task AdoptComparison(DefinitionImportFacts report)
        {
            if (editor._importPending) return;
            var cancellation = new CancellationTokenSource();
            Action cancel = cancellation.Cancel;
            editor._readCancellation = cancel;
            editor._importPending = true;
            editor._navigation?.RefreshWork(editor, editor._navigationLease);
            editor.StateHasChanged();
            try { await AdoptComparisonAsync(report, cancellation.Token).ConfigureAwait(continueOnCapturedContext: true); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            finally
            {
                if (ReferenceEquals(objA: editor._readCancellation, objB: cancel))
                {
                    editor._readCancellation = null;
                    editor._importPending = false;
                    editor._navigation?.RefreshWork(editor, editor._navigationLease);
                }
                cancellation.Dispose();
                if (!editor._disposed) editor.StateHasChanged();
            }
        }
        public async Task AdoptComparisonAsync(DefinitionImportFacts report, CancellationToken cancellationToken)
        {
            if (editor._disposed || !editor._ready || !ReferenceEquals(objA: editor.CurrentForm!.ImportComparison, objB: report)) return;
            DefinitionFormModel form = editor.CurrentForm!;
            long generation = editor._generation;
            long revision = form.InputRevision;
            await YieldComparisonAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            DefinitionImportResult result = await form.AdoptImportComparisonAsync(YieldComparisonAsync, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            if (editor._disposed || !editor._ready || !ReferenceEquals(objA: form, objB: editor.CurrentForm)) return;
            if (!OwnsAdoption(form, result, generation: generation, revision: revision, cancellationToken)) return;
            ReportAdoption(form, result);
        }

        // Adoption itself raises InputChanged, retiring this operation exactly once.
        private bool OwnsAdoption(DefinitionFormModel form, DefinitionImportResult result, long generation, long revision,
            CancellationToken cancellationToken) => result.Succeeded
            ? editor._generation == generation + 1 && form.InputRevision == revision + 1
            : editor._generation == generation && !cancellationToken.IsCancellationRequested;

        private void ReportAdoption(DefinitionFormModel form, DefinitionImportResult result)
        {
            if (result.Succeeded)
            {
                editor._status = new(code: "imported", resourceKey: "ImportedStatus", result.Code);
                ++editor._fileKey;
                editor._focus.RequestFocus(FocusTarget.Import);
            }
            else if (form.ExplainImportSchema(result.Schema) is { } conflict)
            {
                string conflictLabel = form.GetEditorPresentation(conflict.Path)?.Title ?? conflict.Title;
                string conflictLocation = $"{conflictLabel} ({string.Join(" / ", conflict.Path)})";
                editor._status = new(code: result.Code, resourceKey: "AutofillRefusedWithLocationStatus", result.Code, conflictLocation);
            }
            else
            {
                editor._status = new(code: result.Code, resourceKey: "AutofillRefusedStatus", result.Code);
            }
        }
        public async ValueTask YieldComparisonAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            editor._comparisonRendering ??= editor.Javascript.InvokeAsync<IJSObjectReference>("import", "./js/configuration-rendering.js").AsTask();
            IJSObjectReference module = await editor._comparisonRendering.ConfigureAwait(continueOnCapturedContext: true);
            cancellationToken.ThrowIfCancellationRequested();
            await module.InvokeVoidAsync("nextTask").ConfigureAwait(continueOnCapturedContext: true);
            cancellationToken.ThrowIfCancellationRequested();
        }
        private bool CanReadImport()
        {
            if (editor._disposed || !editor._ready) return false;
            if (editor.CurrentForm!.SessionPrivacy != DefinitionSessionPrivacy.BrowserSecretsEnabled)
            {
                editor._importConsentRequired = true;
                editor._status = new(code: "import-secret-consent-required", resourceKey: "ImportConsentRequiredStatus");
                return false;
            }
            if (editor.ImportCapability is not { InspectionSupported: true } ||
                editor._importPurpose == "fill" && !editor.ImportCapability.StrictAutofillSupported)
            {
                editor._status = new(code: editor.ImportCapability?.Code ?? "inverse-unsupported", resourceKey: "ImportUnsupportedStatus");
                return false;
            }
            return true;
        }
        public Task ImportAsync(InputFileChangeEventArgs args)
        {
            if (!editor._disposed && editor._ready && args.File.Size > MaximumImportBytes)
            {
                editor._lifetime.InvalidateImport(releaseFileControl: false);
                if (CanReadImport())
                {
                    editor._status = new(code: "import-too-large", resourceKey: "ImportTooLargeStatus");
                }
                ++editor._fileKey;
                editor._focus.RequestFocus(FocusTarget.Import);
                editor.StateHasChanged();
                return Task.CompletedTask;
            }
            return LoadAsync(async (buffer, token) =>
            {
                Stream stream = args.File.OpenReadStream(MaximumImportBytes, token);
                await using var lifetime = stream.ConfigureAwait(continueOnCapturedContext: true);
                return await ReadBoundedAsync(stream, buffer, token).ConfigureAwait(continueOnCapturedContext: true);
            });
        }

        public Task LoadAsync(Stream stream) =>
            LoadAsync((buffer, token) => ReadBoundedAsync(stream, buffer, token));

        private static async Task<int> ReadBoundedAsync(Stream stream, Memory<byte> buffer, CancellationToken token)
        {
            int length = 0;
            while (length < buffer.Length)
            {
                int read = await stream.ReadAsync(buffer[length..], token).ConfigureAwait(continueOnCapturedContext: true);
                if (read == 0) break;
                length += read;
            }
            return length;
        }
#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
        private Task LoadAsync(Func<Memory<byte>, CancellationToken, Task<int>> read)
        {
            Task operation = LoadOwnershipObservedAsync(read);
            Configurator.Engineering.ImportComparisonOwnershipProbe.ObserveTask(operation, handler: true);
            return operation;
        }
        private async Task LoadOwnershipObservedAsync(Func<Memory<byte>, CancellationToken, Task<int>> read)
#else
        private async Task LoadAsync(Func<Memory<byte>, CancellationToken, Task<int>> read)
#endif
        {
            if (editor._disposed || !editor._ready) return;
            editor._lifetime.InvalidateImport(releaseFileControl: false);
            if (!CanReadImport())
            {
                ++editor._fileKey;
                editor._focus.RequestFocus(FocusTarget.Import);
                editor.StateHasChanged();
                return;
            }
            var operation = new ImportRead(editor, editor.CurrentForm!, artifactId: editor._importArtifact, purpose: editor._importPurpose, editor._generation);
            await operation.ExecuteAsync(read).ConfigureAwait(continueOnCapturedContext: true);
        }
    }
}
