namespace Configurator.Desktop.Operations;

using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Messages;
using Configurator.Presentation;

/// <summary>Owns the prepared result until the active form invalidates it or the save operation consumes it.</summary>
internal sealed class DesktopOutputPreparation(IPublicationPanel publisher, IMessenger messenger)
{
    internal LocalPreparationReceipt? LocalReceipt { get; set; }
    internal PresentationOutcome? Outcome { get; private set; }
    internal DefinitionOutputExportContext? ExportContext { get; set; }
    internal string[]? BundleSelection { get; set; }
    internal string? ProfileArtifactId { get; private set; }
    internal long BundleInputRevision { get; private set; }

    internal void Clear(DefinitionFormModel? form, bool invalidateExports)
    {
        LocalReceipt = null;
        ExportContext = null;
        ProfileArtifactId = null;
        if (invalidateExports) form?.DiscardPreparedProfileOutput();
        if (invalidateExports) form?.InvalidateOutputExports();
        BundleSelection = null;
        Outcome?.Dispose();
        Outcome = null;
    }

    private bool Validate()
    {
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("owner-validation-start");
#endif
        bool ready = false;
        messenger.Send(new FormValidationRequestedMessage(value => ready = value));
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("owner-validation-end");
#endif
        return ready;
    }

    internal async Task<DesktopPreparationOutcome> PrepareRetainedOutputAsync(
        DefinitionFormModel form, string artifactId, CancellationToken cancellationToken)
    {
        if (publisher.IsBusy) return DesktopPreparationOutcome.Busy;
        if (cancellationToken.IsCancellationRequested) return DesktopPreparationOutcome.Cancelled;
        messenger.Send(new InputsInvalidatedMessage());
        if (form.HasInputErrors) return DesktopPreparationOutcome.Invalid;
        using DesktopOperation? operation = DesktopOperation.Begin(messenger, "prepare", cancellationToken);
        if (operation is null) return DesktopPreparationOutcome.Busy;
        long revision = form.InputRevision;
        bool prepared = false;
        Action? failure = null;
        try
        {
            var diagnostics = await form.PrepareProfileOutputAsync(artifactId, operation.Token).ConfigureAwait(continueOnCapturedContext: false);
            bool applied = await operation.TryApplyAsync(() =>
                prepared = AdoptProfile(form, artifactId, revision, diagnostics, operation)).ConfigureAwait(continueOnCapturedContext: false);
            prepared &= applied;
            return ProfileOutcome(operation, applied: applied, prepared: prepared);
        }
        catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
        {
            return operation.WasCancelled ? DesktopPreparationOutcome.Cancelled : DesktopPreparationOutcome.Retired;
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: Settle profile preparation as faulted and publish a value-free status for that operation generation.
            failure = () => messenger.Send(new StatusChangedMessage("preparation-fault", operation.Generation));
            return DesktopPreparationOutcome.Faulted;
        }
        finally
        {
            try { if (!prepared) form.DiscardPreparedProfileOutput(); }
            finally { operation.Finish(failure); }
        }
    }

    private bool AdoptProfile(DefinitionFormModel form, string artifactId, long revision,
        IReadOnlyList<string> diagnostics, DesktopOperation operation)
    {
        if (!publisher.IsCurrent(form) || form.InputRevision != revision) return false;
        bool ready = form.HasPreparedProfileOutput(artifactId);
        if (ready) ProfileArtifactId = artifactId;
        messenger.Send(new StatusChangedMessage(ready ? "artifact-ready" :
            "preparation-invalid:" + string.Join(",", diagnostics), operation.Generation,
            ready ? DesktopStatusGuidance.General : DesktopStatusGuidance.PreparationInvalid));
        publisher.PreparationChanged();
        return ready;
    }

    private static DesktopPreparationOutcome ProfileOutcome(DesktopOperation operation, bool applied, bool prepared) =>
        operation.WasCancelled ? DesktopPreparationOutcome.Cancelled :
            !applied ? DesktopPreparationOutcome.Retired :
            prepared ? DesktopPreparationOutcome.Prepared : DesktopPreparationOutcome.Invalid;

    internal Task<DesktopPreparationOutcome> PrepareOutputAsync(bool bundle, CancellationToken cancellationToken,
        string[]? selected = null)
    {
        publisher.ThrowIfDisposed();
        if (publisher.IsBusy) return Task.FromResult(DesktopPreparationOutcome.Busy);
        if (cancellationToken.IsCancellationRequested) return Task.FromResult(DesktopPreparationOutcome.Cancelled);
        messenger.Send(new InputsInvalidatedMessage());
        if (!Validate() || publisher.Form is not { } form || (!bundle && selected is null && publisher.ArtifactId is null))
            return Task.FromResult(DesktopPreparationOutcome.Invalid);
        return Capture(form, bundle, selected, cancellationToken);
    }

    private Task<DesktopPreparationOutcome> Capture(DefinitionFormModel form, bool bundle, string[]? selected,
        CancellationToken cancellationToken)
    {
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("capture-start");
#endif
        PreparationDefinition definition = form.Definition;
        AnswerSnapshot answers = form.Snapshot();
        string[] selection = selected ?? (bundle ? publisher.SelectedArtifactIds.ToArray() : [publisher.ArtifactId!]);
        LocalEnvWorkspace? local = publisher.Local;
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("capture-end");
#endif
        DesktopOperation? operation = DesktopOperation.Begin(messenger, "prepare", cancellationToken);
        if (operation is null) return Task.FromResult(DesktopPreparationOutcome.Busy);
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("dispatch");
#endif
        var work = new DesktopComposition(definition, answers, selection, local, bundle);
        return Task.Run(() => PrepareAsync(form, work, operation), CancellationToken.None);
    }

    private async Task<DesktopPreparationOutcome> PrepareAsync(DefinitionFormModel form, DesktopComposition work,
        DesktopOperation operation)
    {
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.Mark("worker-start");
#endif
        Action? failure = null;
        try
        {
            await work.ComposeAsync(operation.Token).ConfigureAwait(continueOnCapturedContext: false);
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            Configurator.Engineering.MeasureNativePreparation.Mark("composition-end");
#endif
            bool accepted = false;
            bool current = await operation.TryApplyAsync(() =>
                accepted = Adopt(form, work, operation)).ConfigureAwait(continueOnCapturedContext: false);
            return current && accepted
                ? work.Succeeded ? DesktopPreparationOutcome.Prepared : DesktopPreparationOutcome.Invalid
                : operation.WasCancelled ? DesktopPreparationOutcome.Cancelled : DesktopPreparationOutcome.Retired;
        }
        catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
        {
            return operation.WasCancelled ? DesktopPreparationOutcome.Cancelled : DesktopPreparationOutcome.Retired;
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: Settle the preparation command as faulted without exposing composition or UI callback details.
            failure = () => messenger.Send(new StatusChangedMessage("preparation-fault", operation.Generation));
            return DesktopPreparationOutcome.Faulted;
        }
        finally
        {
            work.Dispose();
            operation.Finish(failure);
        }
    }

    private bool Adopt(DefinitionFormModel form, DesktopComposition work, DesktopOperation operation)
    {
        if (!publisher.IsCurrent(form) || form.InputRevision != work.InputRevision) return false;
        try
        {
            if (work.Succeeded && !work.IsLocal)
                ExportContext = form.CaptureOutputExportContext(work.InputRevision,
                    form.EligibleArtifacts.Select(artifact => artifact.Id));
            if (work.UsesBundle && work.Succeeded)
            {
                BundleSelection = work.Selection;
                BundleInputRevision = work.InputRevision;
                LocalReceipt = work.LocalReceipt;
            }
            else if (!work.UsesBundle)
                Outcome = work.TakeOutcome();
            messenger.Send(new StatusChangedMessage(work.Status(publisher.Preparation), operation.Generation,
                work.Succeeded ? DesktopStatusGuidance.General : DesktopStatusGuidance.PreparationInvalid));
            publisher.PreparationChanged();
            return true;
        }
        catch (Exception)
        {
            // Containment reason: Clear preparation that could not be fully adopted before propagating the adoption failure.
            Clear(publisher.Form, invalidateExports: true);
            publisher.PreparationChanged();
            throw;
        }
    }
}

/// <summary>Holds the pinned worker inputs and disposes any result the owner did not adopt.</summary>
internal sealed class DesktopComposition(PreparationDefinition definition, AnswerSnapshot answers,
    string[] selection, LocalEnvWorkspace? local, bool bundle) : IDisposable
{
    private PresentationOutcome? _single;
    private DefinitionBundleResult? _bundle;
    private IReadOnlyList<string> _diagnostics = [];
    internal bool IsLocal => local is not null;
    internal bool UsesBundle => bundle || IsLocal;
    internal long InputRevision => answers.InputRevision;
    internal string[] Selection => selection;
    internal bool Succeeded { get; private set; }
    internal LocalPreparationReceipt? LocalReceipt { get; private set; }

    internal async Task ComposeAsync(CancellationToken cancellationToken)
    {
        if (local is not null)
        {
            LocalReceipt = await local.PrepareAsync(selection, draft: false, cancellationToken: cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            Succeeded = LocalReceipt is { Succeeded: true, IsDraft: false };
            _diagnostics = LocalReceipt?.DiagnosticCodes ?? [];
        }
        else if (bundle)
        {
            _bundle = DefinitionBundleComposer.Compose(definition, selection, answers, cancellationToken);
            Succeeded = _bundle.Succeeded;
            _diagnostics = _bundle.Diagnostics.Select(item => item.Code).ToArray();
        }
        else
        {
            _single = await new DefinitionPresentationOperation(definition, selection[0], answers)
                .ExecuteAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            var metadata = (DefinitionPreparationMetadata)_single.CoreResult;
            Succeeded = metadata.Succeeded;
            _diagnostics = metadata.DiagnosticCodes;
        }
    }

    internal string Status(DefinitionPreparationMetadata? metadata)
    {
        if (!Succeeded)
            return (bundle ? "bundle-invalid:" : "preparation-invalid:") + string.Join(",", _diagnostics);
        return UsesBundle ? $"bundle-selected:{selection.Length}"
            : $"artifact-ready:{metadata!.ArtifactId}:{metadata.Digest?.Value}";
    }

    internal PresentationOutcome? TakeOutcome()
    {
        PresentationOutcome? result = _single;
        _single = null;
        return result;
    }

    public void Dispose()
    {
        _single?.Dispose();
        _bundle?.Dispose();
    }
}
