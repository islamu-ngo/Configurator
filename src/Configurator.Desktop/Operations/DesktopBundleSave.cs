namespace Configurator.Desktop.Operations;

using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Messages;
using Configurator.Presentation;

/// <summary>Recomposes the captured bundle or exports a local receipt before settling each artifact's outcome.</summary>
internal sealed class DesktopBundleSave(IPublicationPanel publisher, bool protectedSaveAvailable, IMessenger messenger,
    Func<IReadOnlyList<DefinitionArtifact>, string, Action<ProtectedArtifactBundleOutcome>, CancellationToken,
        Task<ProtectedArtifactBundleResult>> publishBundle, DesktopPublicationHistory history)
{
    private Action? _completion;
    private bool _consumerStarted;

    private sealed class CapturedBundle
    {
        internal required DefinitionFormModel Form { get; init; }
        internal required LocalEnvWorkspace? Local { get; init; }
        internal required LocalPreparationReceipt? LocalReceipt { get; init; }
        internal required DefinitionOutputExportContext? ExportContext { get; init; }
        internal required string[] Selection { get; init; }
        internal required long InputRevision { get; init; }
        internal required string Directory { get; init; }
        internal required PreparationDefinition Definition { get; init; }
        internal required AnswerSnapshot Answers { get; init; }
    }

    internal Task<ProtectedArtifactBundleResult?> SaveAsync(DefinitionFormModel? form, LocalEnvWorkspace? local,
        DesktopOutputPreparation prepared, Action<DesktopPublicationOperation>? started, CancellationToken cancellationToken)
    {
        if (publisher.IsBusy || prepared.BundleSelection is null || form is null)
            return Task.FromResult<ProtectedArtifactBundleResult?>(null);
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("capture-start");
#endif
        string[] selection = prepared.BundleSelection;
        LocalPreparationReceipt? localReceipt = prepared.LocalReceipt;
        prepared.LocalReceipt = null;
        DefinitionOutputExportContext? exportContext = prepared.ExportContext;
        prepared.ExportContext = null;
        var captured = new CapturedBundle
        {
            Form = form,
            Local = local,
            LocalReceipt = localReceipt,
            ExportContext = exportContext,
            Selection = selection,
            InputRevision = prepared.BundleInputRevision,
            Directory = publisher.OutputDirectory,
            Definition = form.Definition,
            Answers = form.Snapshot()
        };
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("capture-end");
#endif
        prepared.BundleSelection = null;
        DesktopOperation? operation = DesktopOperation.Begin(messenger, "save", cancellationToken);
        if (operation is null) return Task.FromResult<ProtectedArtifactBundleResult?>(null);
        DesktopPublicationOperation publication = history.BeginPublication(publisher.Local is not null, selection);
        started?.Invoke(publication);
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("dispatch");
#endif
        return Task.Run(() => PublishAsync(operation, publication, captured), CancellationToken.None);
    }

    private async Task<ProtectedArtifactBundleResult?> PublishAsync(DesktopOperation operation,
        DesktopPublicationOperation publication, CapturedBundle captured)
    {
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("worker-start");
#endif
        try
        {
            return await WriteAsync(operation, publication, captured).ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
        {
            if (_consumerStarted) publication.MarkUnknown(DesktopPublicationInterruption.Cancelled);
            else publication.Complete(captured.Selection.Select(id => new ProtectedArtifactBundleOutcome(id, null)),
                ProtectedArtifactBundleCompletionCode.Cancelled);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Containment reason: Record unknown bundle publication and report an I/O status without forwarding path or writer details.
            publication.MarkUnknown(DesktopPublicationInterruption.Failed);
            _completion = () => messenger.Send(new StatusChangedMessage("bundle-save-blocked:IoFailure",
                operation.Generation, DesktopStatusGuidance.SaveFailed));
            return null;
        }
        catch (Exception)
        {
            // Containment reason: Preserve recorded per-artifact outcomes and mark the unsettled bundle failed before rethrowing.
            publication.MarkUnknown(DesktopPublicationInterruption.Failed);
            throw;
        }
        finally
        {
            try { publication.Dispose(); }
            finally { operation.Finish(_completion); }
        }
    }

    private async Task<ProtectedArtifactBundleResult?> WriteAsync(DesktopOperation operation,
        DesktopPublicationOperation publication, CapturedBundle captured)
    {
        if (!protectedSaveAvailable)
        {
            publication.Complete(captured.Selection.Select(id => new ProtectedArtifactBundleOutcome(id, null)),
                ProtectedArtifactBundleCompletionCode.Completed);
            _completion = () => messenger.Send(new StatusChangedMessage("bundle-save-blocked:UnsupportedPlatform",
                operation.Generation, DesktopStatusGuidance.SaveFailed));
            return null;
        }
        operation.Token.ThrowIfCancellationRequested();
        if (captured.Answers.InputRevision != captured.InputRevision) return null;
        using DefinitionBundleResult? bundle = captured.Local is null
            ? DefinitionBundleComposer.Compose(captured.Definition, captured.Selection, captured.Answers, operation.Token) : null;
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("composition-end");
#endif
        if (bundle is { Succeeded: false })
        {
            string codes = string.Join(",", bundle.Diagnostics.Select(item => item.Code));
            publication.Complete(captured.Selection.Select(id => new ProtectedArtifactBundleOutcome(id, null)),
                ProtectedArtifactBundleCompletionCode.Completed);
            _completion = () => messenger.Send(new StatusChangedMessage("bundle-invalid:" + codes,
                operation.Generation, DesktopStatusGuidance.PreparationInvalid));
            return null;
        }
        operation.Token.ThrowIfCancellationRequested();
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("consumer-start");
#endif
        ProtectedArtifactBundleResult? result = await ExportAsync(operation, publication, captured, bundle)
            .ConfigureAwait(continueOnCapturedContext: false);
        if (result is null) return null;
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("consumer-end");
#endif
        publication.Complete(result.Outcomes, result.CompletionCode, result.CleanupFailed);
        _completion = () => Report(captured.Form, captured.ExportContext, operation, result);
        return result;
    }

    private async Task<ProtectedArtifactBundleResult?> ExportAsync(DesktopOperation operation,
        DesktopPublicationOperation publication, CapturedBundle captured, DefinitionBundleResult? bundle)
    {
        ProtectedArtifactBundleResult? result = null;
        if (captured.Local is { } local && captured.LocalReceipt is { } localReceipt)
        {
            await local.ExportAsync(localReceipt, async (artifacts, token) =>
            {
                token.ThrowIfCancellationRequested();
                _consumerStarted = true;
                result = await publishBundle(artifacts, captured.Directory, publication.Observe, token).ConfigureAwait(continueOnCapturedContext: false);
            }, operation.Token).ConfigureAwait(continueOnCapturedContext: false);
        }
        else if (bundle is not null)
        {
            _consumerStarted = true;
            result = await publishBundle(bundle.Artifacts, captured.Directory, publication.Observe, operation.Token).ConfigureAwait(continueOnCapturedContext: false);
        }
        return result;
    }

    private void Report(DefinitionFormModel form, DefinitionOutputExportContext? exportContext,
        DesktopOperation operation, ProtectedArtifactBundleResult result)
    {
        string[] verified = result.Outcomes.Where(item =>
            item.Result is { InstallationEstablished: true, VerificationSucceeded: true })
            .Select(item => item.ArtifactId).ToArray();
        if (publisher.IsCurrent(form) && exportContext is not null && verified.Length > 0)
            form.RecordOutputExport(exportContext, verified, DefinitionOutputDeliveryKind.NativeSaveVerified);
        messenger.Send(Status(operation, result));
    }

    private static StatusChangedMessage Status(DesktopOperation operation, ProtectedArtifactBundleResult result)
    {
        if (result.Succeeded) return new StatusChangedMessage("bundle-save-complete", operation.Generation, DesktopStatusGuidance.General);
        bool partial = result.Outcomes.Any(item => item.Result is { InstallationEstablished: true });
        string details = string.Join(",", result.Outcomes.Select(item =>
            $"{item.ArtifactId}:{(item.Result is { } commit ? DesktopPublicationHistory.FormatCommitResult(commit) : "not-attempted")}"));
        string status = (partial ? "bundle-save-partial:" : "bundle-save-blocked:") + details
            + (result.CleanupFailed ? ";cleanup-failed" : string.Empty);
        return new StatusChangedMessage(status, operation.Generation,
            partial ? DesktopStatusGuidance.BundleSavePartial : DesktopStatusGuidance.SaveFailed);
    }
}
