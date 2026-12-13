namespace Configurator.Terminal.Views.Windows;

using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Presentation;
using Configurator.Terminal.Lifetime;
using Configurator.Terminal.Operations;
using Configurator.Terminal.Presenters;
using Configurator.Terminal.Resources;

/// <summary>Runs preparation and save, adopting receipts only for the current workbench generation.</summary>
internal sealed class TerminalWorkbenchPublication(TerminalWindow host,
    TerminalArtifactOperation operation, PresentationWorkspace workspace)
{
    internal TerminalPublicationPresenter Presenter { get; } = new(operation, workspace);
    private int _publicationRefreshQueued;
    internal ProtectedArtifactPublicationReceipt? Receipt => Presenter.Receipt;
    internal bool IsPreparing => Presenter.IsPreparing;
    internal bool Available => Presenter.Available(importing: host.IsImportBusy, closing: !host.Lifetime.IsInteractive, tooSmall: host.TooSmall);
    internal Task SaveCompletion { get; private set; } = Task.CompletedTask;
    internal Task PreparationCompletion { get; private set; } = Task.CompletedTask;

    internal void Prepare()
    {
        if (!Available || !host.CommitField()) return;
        host.Status("Preparing");
        Task<TerminalPreparationOutcome> preparation = Presenter.PrepareAsync(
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
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            Configurator.Engineering.MeasureNativePreparation.Mark("adoption-start");
#endif
            window.Status(window.Publication.Presenter.Adopt(outcome));
            window.RefreshCommands();
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
            Configurator.Engineering.MeasureNativePreparation.Mark("adoption-end");
#endif
        });
    }

    internal void Save()
    {
        if (!Available || !host.CommitField()) return;
        if (!Presenter.CanSave) { host.Status("InvalidOutput"); return; }
        host.ExitCode = 4;
        host.Status("Writing");
        Task execution = Presenter.SaveAsync();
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
            window.Publication.UpdatePublication();
            window.RefreshCommands();
        });
    }

    internal void UpdatePublication()
    {
        Presenter.Refresh();
        ShowOutcome();
    }

    internal void UpdateResult()
    {
        if (workspace.Result is ProtectedArtifactPublicationReceipt receipt)
        {
            host.ExitCode = Presenter.ExitCode(receipt);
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
        Presenter.Select(receipt);
        ShowOutcome();
    }

    internal void NextAttempt()
    {
        Presenter.NextAttempt();
        ShowOutcome();
    }

    internal void NextOutcome()
    {
        Presenter.NextOutcome();
        ShowOutcome();
    }

    private void ShowOutcome()
    {
        if (Receipt is null) return;
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        ProbePublicationDrawState("receipt-before");
#endif
        host.Controls.Footer.Status.Text = TerminalStrings.FormatReceipt(Receipt, Presenter.OutcomeIndex, operation.Form.Locale);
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
