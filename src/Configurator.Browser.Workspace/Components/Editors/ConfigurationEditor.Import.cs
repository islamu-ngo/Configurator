namespace Configurator.Browser.Components.Editors;

using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

public partial class ConfigurationEditor
{
    private static partial class ImportPanelBindings
    {
        internal static void RefreshImportArtifacts(ConfigurationEditor editor)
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

        internal static void ChangeImportFormat(ConfigurationEditor editor, ChangeEventArgs args)
        {
            string? artifactId = args.Value?.ToString();
            if (!editor.ImportArtifacts.Any(item => item.Id == artifactId)) return;
            editor._lifetime.InvalidateImport();
            editor._importArtifact = artifactId!;
            editor._status = new(code: "import-format-changed", resourceKey: "ImportFormatChangedStatus");
        }
        internal static void SelectCurrentImportArtifact(ConfigurationEditor editor)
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
        internal static void ChangeImportPurpose(ConfigurationEditor editor, ChangeEventArgs args)
        {
            if (args.Value is not ("compare" or "fill")) return;
            editor._lifetime.InvalidateImport();
            editor._importPurpose = (string)args.Value;
            editor._status = new(code: "import-purpose-changed", resourceKey: "ImportPurposeChangedStatus");
        }
        internal static void ClearComparison(ConfigurationEditor editor)
        {
            editor._lifetime.InvalidateImport();
            editor._status = new(code: "import-cleared", resourceKey: "ImportClearedStatus");
            editor._focus.RequestFocus(FocusTarget.Import);
        }
        internal static void ClearComparison(ConfigurationEditor editor, DefinitionImportFacts report)
        {
            if (ReferenceEquals(objA: editor.CurrentForm?.ImportComparison, objB: report)) ClearComparison(editor);
        }
        internal static void CancelComparison(ConfigurationEditor editor, long generation)
        {
            if (generation == editor._authority.Generation) ClearComparison(editor);
        }
        internal static void ReportAdoption(ConfigurationEditor editor, DefinitionFormModel form, DefinitionImportResult result)
        {
            if (result.Succeeded)
            {
                editor._status = new(code: "imported", resourceKey: "ImportedStatus", result.Code);
                ++editor._fileKey;
                editor._focus.RequestFocus(FocusTarget.Import);
                // InputChanged already detached this attempt and rendered the edit.
                editor.StateHasChanged();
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
        private static bool IsImportFailure(Exception exception) =>
            exception is IOException or OperationCanceledException or InvalidOperationException or DefinitionException or JSException;

        internal static bool CanReadImport(ConfigurationEditor editor)
        {
            if (editor._disposed || !editor._authority.Ready) return false;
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
        internal static Task ImportAsync(ConfigurationEditor editor, InputFileChangeEventArgs args)
        {
            if (!editor._disposed && editor._authority.Ready && args.File.Size > BrowserImportAttempt.MaximumBytes)
            {
                editor._lifetime.InvalidateImport(releaseFileControl: false);
                if (CanReadImport(editor))
                {
                    editor._status = new(code: "import-too-large", resourceKey: "ImportTooLargeStatus");
                }
                ++editor._fileKey;
                editor._focus.RequestFocus(FocusTarget.Import);
                editor.StateHasChanged();
                return Task.CompletedTask;
            }
            return LoadAsync(editor, async (attempt, token) =>
            {
                Stream stream = args.File.OpenReadStream(BrowserImportAttempt.MaximumBytes, token);
                await using var lifetime = stream.ConfigureAwait(continueOnCapturedContext: true);
                return await attempt.ReadBoundedAsync(stream, token).ConfigureAwait(continueOnCapturedContext: true);
            });
        }


#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
        internal static Task LoadAsync(ConfigurationEditor editor, Func<BrowserImportAttempt, CancellationToken, Task<int>> read)
        {
            Task operation = LoadOwnershipObservedAsync(editor, read);
            Configurator.Engineering.ImportComparisonOwnershipProbe.ObserveTask(operation, handler: true);
            return operation;
        }
        internal static async Task LoadOwnershipObservedAsync(ConfigurationEditor editor, Func<BrowserImportAttempt, CancellationToken, Task<int>> read)
#else
        internal static async Task LoadAsync(ConfigurationEditor editor, Func<BrowserImportAttempt, CancellationToken, Task<int>> read)
#endif
        {
            if (editor._disposed || !editor._authority.Ready) return;
            editor._lifetime.InvalidateImport(releaseFileControl: false);
            if (!CanReadImport(editor))
            {
                ++editor._fileKey;
                editor._focus.RequestFocus(FocusTarget.Import);
                editor.StateHasChanged();
                return;
            }
            using var attempt = BeginImport(editor);
#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
            Configurator.Engineering.ImportComparisonOwnershipProbe.ObserveInput(attempt.ObserveBuffer(), editor: editor,
                form: attempt.Form, attempt.Generation, readEditor: ReadEditorOwnership, readForm: static owner =>
                    ((DefinitionFormModel)owner).ReadImportOwnershipProbeState());
#endif
            try
            {
                await CompareImportAsync(editor, attempt, read).ConfigureAwait(continueOnCapturedContext: true);
            }
            catch (Exception exception) when (IsImportFailure(exception))
            {
                // Containment reason: A failed file may clear only its own form and generation.
                if (!OwnsImport(editor, attempt)) return;
                if (editor._comparisonRendering?.IsFaulted == true) editor._comparisonRendering = null;
                attempt.Form.ClearImportComparison();
                editor._status = new(code: "import-read-failed", resourceKey: "ImportReadFailedStatus");
            }
            finally { FinishImport(editor, attempt, releaseFileControl: true); }
        }

        internal static async Task CompareImportAsync(ConfigurationEditor editor, BrowserImportAttempt attempt, Func<BrowserImportAttempt, CancellationToken, Task<int>> read)
        {
            BrowserOperationYield rendering = editor.OperationYield();
            DefinitionImportComparisonResult result = await attempt.CompareAsync(read, rendering.NextAsync).ConfigureAwait(continueOnCapturedContext: true);
            if (result.Succeeded) await rendering.NextAsync(attempt.Token).ConfigureAwait(continueOnCapturedContext: true);
            if (!OwnsImport(editor, attempt)) return;
            if (attempt.TooLarge)
            {
                editor._status = new(code: "import-too-large", resourceKey: "ImportTooLargeStatus");
                return;
            }
            editor._status = new(code: result.Code, resourceKey: result.Succeeded ? "ImportComparedStatus" : "ImportRefusedStatus", result.Code);
            if (result.Succeeded && attempt.Purpose == "fill")
                await AdoptComparisonAsync(editor, attempt, result.Report!, rendering).ConfigureAwait(continueOnCapturedContext: true);
        }
    }
}
