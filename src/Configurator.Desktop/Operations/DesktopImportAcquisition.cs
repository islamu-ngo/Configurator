namespace Configurator.Desktop.Operations;

using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Messages;
using Configurator.Presentation;

/// <summary>Owns selected input until comparison completes and fences adoption against later edits.</summary>
internal sealed class DesktopImportAcquisition(
    IMessenger messenger,
    IStorageDialogService dialogs,
    Func<CancellationToken, ValueTask> cooperativeYield,
    Func<DefinitionFormModel, bool> isAttached)
{
    internal long Generation { get; set; }
    internal long ReviewGeneration { get; set; }
    internal bool ComparingInput { get; private set; }

    internal async Task<bool> ReadAsync(DefinitionFormModel form, string artifactId,
        Func<CancellationToken, Task<ReadOnlyMemory<byte>>> read, bool compare, DesktopOperation operation, Action? cleanup)
    {
        ComparingInput = compare;
        try
        {
            return await ReviewInputAsync(form, artifactId, read, compare, operation).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally
        {
            ComparingInput = false;
            cleanup?.Invoke();
        }
    }

    private async Task<bool> ReviewInputAsync(DefinitionFormModel form, string artifactId,
        Func<CancellationToken, Task<ReadOnlyMemory<byte>>> read, bool compare, DesktopOperation operation)
    {
        try
        {
            DefinitionImportComparisonResult comparison = await form.CompareAsync(
                artifactId, read, cooperativeYield, operation.Token).ConfigureAwait(continueOnCapturedContext: true);
            if (!isAttached(form) || !operation.IsCurrent) return false;
            if (compare || !comparison.Succeeded)
            {
                messenger.Send(new StatusChangedMessage(comparison.Code == "import-read-failed"
                    ? "import-unreadable" : comparison.Code, operation.Generation, ImportGuidance(comparison.Code)));
                return comparison.Succeeded;
            }
            return await AdoptImportComparisonAsync(form, operation).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            // Containment reason: Return an unreadable-import status instead of exposing the selected file or input details.
            messenger.Send(new StatusChangedMessage("import-unreadable", operation.Generation, DesktopStatusGuidance.ImportUnreadable));
            return false;
        }
    }

    internal async Task<bool> AdoptImportComparisonAsync(DefinitionFormModel form, DesktopOperation operation)
    {
        DefinitionImportResult result = await form.AdoptImportComparisonAsync(cooperativeYield, operation.Token).ConfigureAwait(continueOnCapturedContext: true);
        if (!isAttached(form)) return false;
        // Adoption itself changes input once and cancels this lease; later edits must keep their own status and focus.
        if (result.Succeeded && Generation == operation.Generation + 1)
        {
            long generation = Generation;
            messenger.Send(new StatusChangedMessage(result.Code, generation, ImportGuidance(result.Code)));
            if (Generation == generation && isAttached(form))
                messenger.Send(new FormFocusRequestedMessage());
        }
        else if (!result.Succeeded && operation.IsCurrent)
            messenger.Send(new StatusChangedMessage(result.Code, operation.Generation, ImportGuidance(result.Code)));
        return result.Succeeded;
    }

    private static DesktopStatusGuidance ImportGuidance(string code) => code switch
    {
        "import-read-failed" => DesktopStatusGuidance.ImportUnreadable,
        "import-unsupported" or "inverse-unsupported" or "inverse-ambiguous" => DesktopStatusGuidance.ImportUnsupported,
        "answer-conflict" => DesktopStatusGuidance.AnswerConflict,
        "input-invalid" or "input-ambiguous" or "import-field-invalid" => DesktopStatusGuidance.InputInvalid,
        _ => DesktopStatusGuidance.General
    };

    internal async Task<bool> SelectAsync(DefinitionFormModel form, string artifact, bool compare, DesktopOperation operation)
    {
        long generation = ReviewGeneration;
        ComparingInput = compare;
        BoundedFileInput? input = null;
        try
        {
            StorageSelection<BoundedFileInput> selected = await dialogs.ReadImportAsync(operation.Token).ConfigureAwait(continueOnCapturedContext: true);
            input = selected.Value;
            if (!CanRead(selected.Status, operation) || input is null ||
                generation != ReviewGeneration || !isAttached(form)) return false;
            return await ReviewInputAsync(form, artifact, _ => Task.FromResult(input.Bytes), compare, operation).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Containment reason: Reject an unreadable selected import without disclosing its path or contents.
            messenger.Send(new StatusChangedMessage("import-unreadable", operation.Generation, DesktopStatusGuidance.ImportUnreadable));
            return false;
        }
        catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException)
        {
            // Containment reason: Report a picker that cannot complete as unavailable rather than opening an import review.
            messenger.Send(new StatusChangedMessage("selection-unavailable", operation.Generation, DesktopStatusGuidance.SelectionUnavailable));
            return false;
        }
        finally
        {
            ComparingInput = false;
            input?.Dispose();
        }
    }

    private bool CanRead(StorageSelectionStatus status, DesktopOperation operation)
    {
        if (!operation.IsCurrent) return false;
        if (status is StorageSelectionStatus.Nonlocal or StorageSelectionStatus.Unavailable)
        {
            messenger.Send(new StatusChangedMessage(status == StorageSelectionStatus.Nonlocal
                ? "selection-nonlocal" : "selection-unavailable", operation.Generation,
                status == StorageSelectionStatus.Nonlocal
                    ? DesktopStatusGuidance.SelectionNonlocal : DesktopStatusGuidance.SelectionUnavailable));
        }
        return status == StorageSelectionStatus.Selected && operation.IsCurrent;
    }
}
