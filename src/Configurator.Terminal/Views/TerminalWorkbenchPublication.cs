namespace Configurator.Terminal;

using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Presentation;

/// <summary>Runs preparation and save, adopting receipts only for the current workbench generation.</summary>
internal sealed class TerminalWorkbenchPublication(TerminalWindow host,
    TerminalArtifactOperation operation, PresentationWorkspace workspace)
{
    private int _outcomeIndex;
    private int _publicationRefreshQueued;
    internal ProtectedArtifactPublicationReceipt? Receipt { get; private set; }
    internal bool IsPreparing { get; private set; }
    internal Task SaveCompletion { get; private set; } = Task.CompletedTask;
    internal Task PreparationCompletion { get; private set; } = Task.CompletedTask;

    internal void Prepare()
    {
        if (IsPreparing || host.IsImportBusy || operation.IsPublishing || host.Lifetime.IsClosing) return;
        if (!host.CommitField()) return;
        IsPreparing = true;
        host.Status("Preparing");
        Task<TerminalPreparationOutcome> preparation = operation.PrepareAsync(
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            Configurator.Engineering.MeasureNativePreparation.RequestedToken ??
#endif
            host.Lifetime.PreparationToken);
        PreparationCompletion = ObservePreparationAsync(preparation, host.Lifetime.CaptureCallback());
        TerminalWorkbenchLifetime.Observe(PreparationCompletion);
        host.RefreshCommands();
    }

    private static async Task ObservePreparationAsync(Task<TerminalPreparationOutcome> preparation, TerminalWindowCallback callback)
    {
        TerminalPreparationOutcome outcome = await preparation.ConfigureAwait(continueOnCapturedContext: false);
        callback.Post(window =>
        {
            if (window.Lifetime.IsClosing) return;
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            Configurator.Engineering.MeasureNativePreparation.Mark("adoption-start");
#endif
            window.Publication.IsPreparing = false;
            window.Status(window.Operation.AdoptPreparation(outcome) switch
            {
                TerminalPreparationCode.Ready => "PreviewReady",
                TerminalPreparationCode.Invalid => "DraftInvalid",
                TerminalPreparationCode.Cancelled => "PreparationCancelled",
                TerminalPreparationCode.Retired => "PreparationRetired",
                _ => "PreparationFailed"
            });
            window.RefreshCommands();
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            Configurator.Engineering.MeasureNativePreparation.Mark("adoption-end");
#endif
        });
    }

    internal void Save()
    {
        if (host.IsImportBusy || operation.IsPublishing || host.Lifetime.IsClosing) return;
        if (!operation.IsPrepared) { host.Status("InvalidOutput"); return; }
        host.ExitCode = 4;
        Receipt = null;
        host.Status("Writing");
        Task execution = workspace.ExecuteAsync(Guid.CreateVersion7());
        SaveCompletion = ObserveSaveAsync(execution, host.Lifetime.CaptureCallback());
        TerminalWorkbenchLifetime.Observe(SaveCompletion);
        UpdatePublication();
        host.RefreshCommands();
    }

    private static async Task ObserveSaveAsync(Task execution, TerminalWindowCallback callback)
    {
        try { await execution.ConfigureAwait(continueOnCapturedContext: false); }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception) && (execution.IsFaulted || execution.IsCanceled))
        {
            // Containment reason: Refresh the receipt on a still-live window when the save task faults or is cancelled.
            callback.Post(static window =>
            {
                if (window.Lifetime.IsClosing) return;
                window.Publication.UpdatePublication();
                if (window.Publication.Receipt is null)
                {
                    window.Controls.Footer.Status.Text = window.LocalizedText("InvalidOutput");
                    window.StatusCode = "terminal-operation-failed";
                }
                window.RefreshCommands();
            });
        }
    }

    internal void PublicationChanged(object? sender, EventArgs args)
    {
        if (Interlocked.Exchange(ref _publicationRefreshQueued, 1) != 0) return;
        host.Lifetime.DispatchToOwner(static window =>
        {
            Interlocked.Exchange(ref window.Publication._publicationRefreshQueued, 0);
            if (window.Lifetime.IsClosing) return;
            window.Publication.UpdatePublication();
            window.RefreshCommands();
        });
    }

    private IReadOnlyList<ProtectedArtifactPublicationReceipt> PublicationReceipts()
    {
        IReadOnlyList<ProtectedArtifactPublicationReceipt> history = operation.PublicationHistory;
        return operation.CurrentPublication is { } current ? [.. history, current] : history;
    }

    internal void UpdatePublication()
    {
        IReadOnlyList<ProtectedArtifactPublicationReceipt> receipts = PublicationReceipts();
        ProtectedArtifactPublicationReceipt? receipt = receipts.FirstOrDefault(item => item.AttemptId == Receipt?.AttemptId)
            ?? (receipts.Count == 0 ? null : receipts[^1]);
        if (receipt is null) return;
        operation.AcknowledgePublication(receipt);
        if (Receipt?.AttemptId != receipt.AttemptId) _outcomeIndex = 0;
        Receipt = receipt;
        ShowOutcome();
    }

    internal void UpdateResult()
    {
        if (workspace.Result is TerminalArtifactResult result)
        {
            host.ExitCode = result.Succeeded ? 0 : 4;
            UpdatePublication();
            host.Editing.UpdateInputs(() =>
            {
                host.MaskedInput.ClearSensitiveState();
                host.ImportPathInput.Text = string.Empty;
            });
            host.ShowField();
        }
        host.RefreshCommands();
    }

    internal void PresentReceipt(ProtectedArtifactPublicationReceipt receipt)
    {
        Receipt = receipt;
        _outcomeIndex = 0;
        ShowOutcome();
    }

    internal void NextAttempt()
    {
        IReadOnlyList<ProtectedArtifactPublicationReceipt> receipts = PublicationReceipts();
        if (receipts.Count == 0) return;
        int index = receipts.ToList().FindIndex(item => item.AttemptId == Receipt?.AttemptId);
        PresentReceipt(receipts[(index + receipts.Count - 1) % receipts.Count]);
    }

    internal void NextOutcome()
    {
        if (Receipt is null || Receipt.Outcomes.Count == 0) return;
        _outcomeIndex = (_outcomeIndex + 1) % Receipt.Outcomes.Count;
        ShowOutcome();
    }

    private void ShowOutcome()
    {
        if (Receipt is null) return;
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        ProbePublicationDrawState("receipt-before");
#endif
        host.Controls.Footer.Status.Text = TerminalStrings.FormatReceipt(Receipt, _outcomeIndex, operation.Form.Locale);
        host.Controls.Files.Receipt.Text = host.Controls.Footer.Status.Text;
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        ProbePublicationDrawState("receipt-status");
#endif
        host.Controls.Files.NextOutcome.Enabled = Receipt.Outcomes.Count > 1;
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        ProbePublicationDrawState("receipt-outcome");
#endif
        host.Controls.Files.NextAttempt.Enabled = true;
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        ProbePublicationDrawState("receipt-attempt");
#endif
        host.Controls.Footer.Status.SetNeedsDraw();
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        host.ObserveProbeStatusMutation(progress: false);
#endif
    }

#if CONFIGURATOR_NATIVE_IMPORT_PROBE
    private void ProbePublicationDrawState(string stage) =>
        Configurator.Engineering.MeasureNativePreparation.Mark(
            $"{stage}-{host.NeedsLayout}-{host.Controls.Editor.Value.NeedsLayout}-{host.Controls.Editor.Value.NeedsDraw}");
#endif
}
