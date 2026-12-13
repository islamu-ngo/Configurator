namespace Configurator.Desktop.Operations;

using System.Security.Cryptography;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Core.Artifacts;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Messages;
using Configurator.Presentation;

/// <summary>Consumes a single prepared artifact and settles the publication even on cancellation or writer failure.</summary>
internal sealed class DesktopArtifactSave(IPublicationPanel publisher, bool protectedSaveAvailable, IMessenger messenger,
    Func<string, ReadOnlyMemory<byte>, CancellationToken, Task<ProtectedArtifactCommitResult>> save,
    DesktopPublicationHistory history)
{
    private sealed class CapturedArtifact
    {
        internal required DefinitionFormModel? Form { get; init; }
        internal required bool Retained { get; init; }
        internal required byte[]? Bytes { get; init; }
        internal required string ArtifactId { get; init; }
        internal required DefinitionOutputExportContext? ExportContext { get; init; }
        internal required string FileName { get; init; }
        internal required string Directory { get; init; }
    }

    internal Task<ProtectedArtifactCommitResult> SaveAsync(DefinitionFormModel? form,
        DesktopOutputPreparation prepared, Action<DesktopPublicationOperation>? started, CancellationToken cancellationToken)
    {
        string? profileArtifactId = prepared.ProfileArtifactId;
        bool retained = HasRetainedOutput(form, profileArtifactId);
        if (publisher.IsBusy || !HasOutput(retained, prepared))
            return Task.FromResult(ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.InvalidRequest));
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("capture-start");
#endif
        var captured = new CapturedArtifact
        {
            Form = form,
            Retained = retained,
            Bytes = retained ? null : prepared.Outcome!.Output.ToArray(),
            ArtifactId = retained ? profileArtifactId! : publisher.Preparation!.ArtifactId,
            ExportContext = prepared.ExportContext,
            FileName = publisher.FileName,
            Directory = publisher.OutputDirectory
        };
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("capture-end");
#endif
        prepared.Clear(form, invalidateExports: false);
        publisher.PreparationChanged();
        DesktopOperation? operation = DesktopOperation.Begin(messenger, "save", cancellationToken);
        if (operation is null)
        {
            if (captured.Bytes is { } bytes) CryptographicOperations.ZeroMemory(bytes);
            if (retained) form!.DiscardPreparedProfileOutput();
            return Task.FromResult(ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.InvalidRequest));
        }
        DesktopPublicationOperation publication = history.BeginPublication(publisher.Local is not null, [captured.ArtifactId], captured.Bytes);
        started?.Invoke(publication);
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("dispatch");
#endif
        return Task.Run(() => PublishAsync(operation, publication, captured), CancellationToken.None);
    }

    private static bool HasRetainedOutput(DefinitionFormModel? form, string? artifactId) =>
        artifactId is not null && form?.HasPreparedProfileOutput(artifactId) == true;

    private bool HasOutput(bool retained, DesktopOutputPreparation prepared) =>
        retained || (publisher.Preparation is { Succeeded: true } && prepared.Outcome is not null);

    private async Task<ProtectedArtifactCommitResult> PublishAsync(DesktopOperation operation,
        DesktopPublicationOperation publication, CapturedArtifact captured)
    {
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("worker-start");
        Configurator.Engineering.MeasureNativePreparation.Mark("consumer-start");
#endif
        Action? completion = null;
        try
        {
            ProtectedArtifactCommitResult result = await WriteAsync(captured, operation.Token)
                .ConfigureAwait(continueOnCapturedContext: false);
            publication.Complete([new(captured.ArtifactId, result)], operation.Token.IsCancellationRequested
                ? ProtectedArtifactBundleCompletionCode.Cancelled : ProtectedArtifactBundleCompletionCode.Completed);
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            Configurator.Engineering.MeasureNativePreparation.Mark("consumer-end");
#endif
            completion = () => Report(captured.Form, captured.ExportContext, captured.ArtifactId, operation, result);
            return result;
        }
        catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
        {
            publication.MarkUnknown(DesktopPublicationInterruption.Cancelled);
            return ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.InvalidRequest);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Containment reason: Mark publication unknown on I/O or path failures instead of inferring whether installation occurred.
            publication.MarkUnknown(DesktopPublicationInterruption.Failed);
            completion = () => messenger.Send(new StatusChangedMessage("save-failed:IoFailure",
                operation.Generation, DesktopStatusGuidance.SaveFailed));
            return ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.IoFailure);
        }
        catch (Exception)
        {
            // Containment reason: Settle the receipt as unknown before propagating an unexpected single-artifact publication fault.
            publication.MarkUnknown(DesktopPublicationInterruption.Failed);
            throw;
        }
        finally
        {
            try
            {
                try { if (captured.Retained) captured.Form!.DiscardPreparedProfileOutput(); }
                finally { publication.Dispose(); }
            }
            finally { operation.Finish(completion); }
        }
    }

    private async Task<ProtectedArtifactCommitResult> WriteAsync(CapturedArtifact captured, CancellationToken cancellationToken)
    {
        if (!protectedSaveAvailable)
            return ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.UnsupportedPlatform);
        if (!SafeFileName(captured.FileName) || string.IsNullOrWhiteSpace(captured.Directory))
            return ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.UnsafeTarget);
        if (cancellationToken.IsCancellationRequested)
            return ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.InvalidRequest);
        string target = Path.Combine(path1: captured.Directory, path2: captured.FileName);
        return captured.Retained
            ? await SaveRetainedAsync(captured.Form!, target, cancellationToken).ConfigureAwait(continueOnCapturedContext: false)
            : await save(target, captured.Bytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
    }

    private void Report(DefinitionFormModel? form, DefinitionOutputExportContext? exportContext, string artifactId,
        DesktopOperation operation, ProtectedArtifactCommitResult result)
    {
        if (result is { InstallationEstablished: true, VerificationSucceeded: true } &&
            publisher.IsCurrent(form) && exportContext is not null)
            form!.RecordOutputExport(exportContext, [artifactId], DefinitionOutputDeliveryKind.NativeSaveVerified);
        messenger.Send(new StatusChangedMessage(result.Succeeded ? "save-complete"
        : "save-" + DesktopPublicationHistory.FormatCommitResult(result), operation.Generation,
        result.Succeeded ? DesktopStatusGuidance.General : !result.InstallationEstablished
            ? DesktopStatusGuidance.SaveFailed : result.VerificationSucceeded
                ? DesktopStatusGuidance.SaveInstalledVerified : DesktopStatusGuidance.SaveInstalledUnverified));
    }

    private async Task<ProtectedArtifactCommitResult> SaveRetainedAsync(
        DefinitionFormModel form, string target, CancellationToken cancellationToken)
    {
        ProtectedArtifactCommitResult? result = null;
        await form.WriteProfileOutputToNativeSaveAsync(async (bytes, token) =>
            result = await save(target, bytes, token).ConfigureAwait(continueOnCapturedContext: false), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        return result ?? ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.InvalidRequest);
    }

    private static bool SafeFileName(string value) =>
        value.Length is > 0 and <= 128 && value is not "-" and not "." and not ".." &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-');
}
