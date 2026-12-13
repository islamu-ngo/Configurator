namespace Configurator.Terminal.Presenters;

using Configurator.Artifacts;
using Configurator.Presentation;
using Configurator.Terminal.Operations;

/// <summary>Decides when the owner may start work and which attempt and outcome it should display.</summary>
internal sealed class TerminalPublicationPresenter(TerminalArtifactOperation operation, PresentationWorkspace workspace)
{
    private Guid? _startedAttempt;
    internal bool IsPreparing { get; private set; }
    internal ProtectedArtifactPublicationReceipt? Receipt { get; private set; }
    internal int OutcomeIndex { get; private set; }
    internal bool CanSave => operation.ProtectedOutputAvailable && operation.IsPrepared;

    internal bool Available(bool importing, bool closing, bool tooSmall) =>
        !closing && !tooSmall && !importing && !IsPreparing && !workspace.IsBusy && !operation.IsPublishing;

    internal Task<TerminalPreparationOutcome> PrepareAsync(CancellationToken token)
    {
        IsPreparing = true;
        return operation.PrepareAsync(token);
    }

    internal string Adopt(TerminalPreparationOutcome outcome)
    {
        IsPreparing = false;
        return operation.AdoptPreparation(outcome) switch
        {
            TerminalPreparationCode.Ready => "PreviewReady",
            TerminalPreparationCode.Invalid => "DraftInvalid",
            TerminalPreparationCode.Cancelled => "PreparationCancelled",
            TerminalPreparationCode.Retired => "PreparationRetired",
            _ => "PreparationFailed"
        };
    }

    internal Task SaveAsync()
    {
        Receipt = null;
        Guid? previous = operation.LatestPublication?.AttemptId;
        Task execution = workspace.ExecuteAsync(Guid.CreateVersion7());
        Guid? current = operation.LatestPublication?.AttemptId;
        _startedAttempt = current == previous ? null : current;
        return execution;
    }

    /// <summary>A completed write can outlive workspace adoption and the last paint. Never use a browsed receipt.</summary>
    internal int ExitCode(ProtectedArtifactPublicationReceipt? receipt) =>
        receipt is not null && receipt.AttemptId == _startedAttempt && TerminalPublicationSettlement.Succeeded(receipt) ? 0 : 4;

    internal void Refresh()
    {
        var receipts = operation.Publications();
        var receipt = receipts.FirstOrDefault(item => item.AttemptId == Receipt?.AttemptId) ?? (receipts.Count == 0 ? null : receipts[^1]);
        if (receipt is null) return;
        operation.AcknowledgePublication(receipt);
        if (Receipt?.AttemptId != receipt.AttemptId) OutcomeIndex = 0;
        Receipt = receipt;
    }

    internal void Select(ProtectedArtifactPublicationReceipt receipt)
    {
        Receipt = receipt;
        OutcomeIndex = 0;
    }

    internal void NextAttempt()
    {
        var receipts = operation.Publications();
        if (receipts.Count == 0) return;
        int index = receipts.ToList().FindIndex(item => item.AttemptId == Receipt?.AttemptId);
        Select(receipts[(index + receipts.Count - 1) % receipts.Count]);
    }

    internal void NextOutcome()
    {
        if (Receipt is { Outcomes.Count: > 0 })
            OutcomeIndex = (OutcomeIndex + 1) % Receipt.Outcomes.Count;
    }
}
