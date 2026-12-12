namespace Configurator.Browser.Components.Configuration;

using System.Security.Cryptography;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.JSInterop;

public partial class ConfigurationEditor
{
    /// <summary>One read owns its buffer and cancellation even if another file replaces the selection.</summary>
    private sealed class ImportRead(ConfigurationEditor editor, DefinitionFormModel form, string artifactId, string purpose, long generation)
    {
        private bool _tooLarge;

        public async Task ExecuteAsync(Func<Memory<byte>, CancellationToken, Task<int>> read)
        {
            var cancellation = new CancellationTokenSource();
            Action cancel = cancellation.Cancel;
            editor._readCancellation = cancel;
            byte[] buffer = new byte[MaximumImportBytes + 1];
            editor._readBuffer = buffer;
#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
            Configurator.Engineering.ImportComparisonOwnershipProbe.ObserveInput(buffer, editor: editor, form: form,
                generation, readEditor: ReadEditorOwnership, readForm: static owner =>
                    ((DefinitionFormModel)owner).ReadImportOwnershipProbeState());
#endif
            editor._importPending = true;
            editor._navigation?.RefreshWork(editor, editor._navigationLease);
            editor.StateHasChanged();
            try
            {
                await CompareAsync(read, buffer, cancellation.Token).ConfigureAwait(continueOnCapturedContext: true);
            }
            catch (Exception exception) when (exception is IOException or OperationCanceledException or InvalidOperationException or DefinitionException or JSException)
            {
                // Containment reason: A failed file may clear only its own form and generation.
                if (editor._comparisonRendering?.IsFaulted == true) editor._comparisonRendering = null;
                if (generation == editor._generation && ReferenceEquals(objA: form, objB: editor.CurrentForm))
                {
                    form.ClearImportComparison();
                    editor._status = new(code: "import-read-failed", resourceKey: "ImportReadFailedStatus");
                }
            }
            finally
            {
                Retire(buffer, cancel);
                cancellation.Dispose();
                if (!editor._disposed) await editor.InvokeAsync(editor.StateHasChanged).ConfigureAwait(continueOnCapturedContext: true);
#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
                Configurator.Engineering.ImportComparisonOwnershipProbe.CompleteInput(buffer);
#endif
            }
        }

#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
        private static long[] ReadEditorOwnership(object owner)
        {
            var component = (ConfigurationEditor)owner;
            return [component._generation, component._readBuffer is null ? 0 : 1,
                component._importPending ? 1 : 0, component._readCancellation is null ? 0 : 1, component._disposed ? 1 : 0];
        }
#endif

        private async Task CompareAsync(Func<Memory<byte>, CancellationToken, Task<int>> read, byte[] buffer, CancellationToken cancellation)
        {
            await editor._imports.YieldComparisonAsync(cancellation).ConfigureAwait(continueOnCapturedContext: true);
            var comparison = form.CompareAsync(artifactId, async token =>
            {
                int length = await read(buffer, token).ConfigureAwait(continueOnCapturedContext: true);
                if (length > MaximumImportBytes)
                {
                    _tooLarge = true;
                    throw new IOException();
                }
                return buffer.AsMemory(start: 0, length: length);
            }, editor._imports.YieldComparisonAsync, cancellation);
#if CONFIGURATOR_IMPORT_OWNERSHIP_PROBE
            Configurator.Engineering.ImportComparisonOwnershipProbe.ObserveTask(comparison, handler: false);
#endif
            DefinitionImportComparisonResult result = await comparison.ConfigureAwait(continueOnCapturedContext: true);
            // Paint the detached report before remounting the file control and restoring focus.
            if (result.Succeeded) await editor._imports.YieldComparisonAsync(cancellation).ConfigureAwait(continueOnCapturedContext: true);
            if (!IsCurrent(cancellation)) return;
            if (_tooLarge)
            {
                editor._status = new(code: "import-too-large", resourceKey: "ImportTooLargeStatus");
                return;
            }
            editor._status = new(code: result.Code, resourceKey: result.Succeeded ? "ImportComparedStatus" : "ImportRefusedStatus", result.Code);
            if (result.Succeeded && purpose == "fill")
                await editor._imports.AdoptComparisonAsync(result.Report!, cancellation).ConfigureAwait(continueOnCapturedContext: true);
        }

        private bool IsCurrent(CancellationToken cancellation) => !editor._disposed && editor._ready &&
            ReferenceEquals(objA: form, objB: editor.CurrentForm) && generation == editor._generation && !cancellation.IsCancellationRequested;

        private void Retire(byte[] buffer, Action cancel)
        {
            CryptographicOperations.ZeroMemory(buffer);
            if (ReferenceEquals(objA: editor._readBuffer, objB: buffer)) editor._readBuffer = null;
            if (!ReferenceEquals(objA: editor._readCancellation, objB: cancel)) return;
            editor._readCancellation = null;
            editor._importPending = false;
            editor._navigation?.RefreshWork(editor, editor._navigationLease);
            ++editor._fileKey;
            editor._focus.RequestFocus(FocusTarget.Import);
        }
    }
}
