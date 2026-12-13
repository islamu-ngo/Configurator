namespace Configurator.Desktop.Operations;

using Configurator.Artifacts;
using Configurator.Desktop.Resources;

/// <summary>Tracks the current publication and up to sixteen settled attempts, isolated across local workspaces.</summary>
internal sealed class DesktopPublicationHistory(Func<DesktopStrings> strings, Func<bool> disposed, Action changed)
{
    private DesktopStrings Strings => strings();
    private readonly object _receiptGate = new();
    private readonly Queue<ProtectedArtifactPublicationReceipt> _publicationHistory = new();
    private DesktopPublicationMonitor? _publication;
    internal IReadOnlyList<ProtectedArtifactPublicationReceipt> PublicationHistory
    {
        get { lock (_receiptGate) return Array.AsReadOnly(_publicationHistory.ToArray()); }
    }
    internal ProtectedArtifactPublicationReceipt? CurrentPublication
    {
        get { lock (_receiptGate) return _publication?.Receipt; }
    }
    internal ProtectedArtifactPublicationReceipt? LatestPublication
    {
        get { lock (_receiptGate) return _publication?.Receipt ?? _publicationHistory.LastOrDefault(); }
    }
    internal string PublicationSummary => LatestPublication is { } receipt ? FormatReceipt(receipt) : Strings["NoPublication"];
    internal IReadOnlyList<string> PreviousPublicationAttempts
    {
        get
        {
            ProtectedArtifactPublicationReceipt[] previous;
            lock (_receiptGate)
                previous = (_publication is null ? _publicationHistory.SkipLast(1) : _publicationHistory).ToArray();
            return Array.ConvertAll(previous, FormatReceipt);
        }
    }

    internal DesktopPublicationOperation BeginPublication(bool local, IEnumerable<string> artifactIds, byte[]? bytes = null)
    {
        SynchronizationContext? owner = SynchronizationContext.Current;
        var publication = new DesktopPublicationOperation(artifactIds, receipt => PublicationChanged(receipt, owner, local), bytes);
        lock (_receiptGate) _publication = new DesktopPublicationMonitor(publication);
        NotifyPublication(owner);
        return publication;
    }

    private void PublicationChanged(ProtectedArtifactPublicationReceipt receipt, SynchronizationContext? owner, bool local)
    {
        if (receipt.IsSettled)
        {
            lock (_receiptGate)
            {
                if (local && _publication?.Receipt.AttemptId != receipt.AttemptId) return;
                _publicationHistory.Enqueue(receipt);
                while (_publicationHistory.Count > 16) _publicationHistory.Dequeue();
                if (_publication?.Receipt.AttemptId == receipt.AttemptId) _publication = null;
            }
        }
        NotifyPublication(owner);
    }

    private void NotifyPublication(SynchronizationContext? owner)
    {
        if (disposed()) return;
        if (owner is not null && !ReferenceEquals(objA: SynchronizationContext.Current, objB: owner))
        {
            owner.Post(_ => { if (!disposed()) changed(); }, null);
            return;
        }
        changed();
    }

    internal void Clear()
    {
        lock (_receiptGate)
        {
            _publicationHistory.Clear();
            _publication = null;
        }
        changed();
    }

    internal void MarkPublicationUnknown()
    {
        DesktopPublicationMonitor? publication;
        lock (_receiptGate) publication = _publication;
        publication?.MarkUnsettled();
    }

    private string FormatReceipt(ProtectedArtifactPublicationReceipt receipt) =>
        Strings.Format("PublicationAttempt", receipt.AttemptId.ToString("N")) + ": " +
        Strings[receipt.Failed ? "PublicationFailedUnknown" : !receipt.IsSettled || receipt.IsUnknown ? "PublicationUnknown" : "PublicationSettled"] +
        (receipt.CompletionCode is { } code ? $"; {code}" : string.Empty) +
        (receipt.CleanupFailed ? "; " + Strings["CleanupFailed"] : string.Empty) + "\n" +
        string.Join("\n", receipt.Outcomes.Select(outcome => outcome.ArtifactId + ": " + FormatOutcome(receipt, outcome)));

    private string FormatOutcome(ProtectedArtifactPublicationReceipt receipt, ProtectedArtifactBundleOutcome outcome)
    {
        if (outcome.Result is { } result) return FormatCommitDisplay(result);
        bool opaqueFailure = receipt.IsUnknown && !receipt.Outcomes.Any(item => item.IsUnknown);
        return Strings[!receipt.IsSettled || outcome.IsUnknown || opaqueFailure ? "PublicationUnknown" : "PublicationNotAttempted"];
    }

    private string FormatCommitDisplay(ProtectedArtifactCommitResult result) =>
        Strings[result.InstallationEstablished ? result.VerificationSucceeded ? "PublicationVerified" : "PublicationUnverified" : "PublicationFailed"] +
        ": " + result.Status + (result.InstallationEstablished ? "; " + Strings["PublicationReview"] : string.Empty) +
        (result.CleanupFailed ? "; " + Strings["CleanupFailed"] : string.Empty);

    internal static string FormatCommitResult(ProtectedArtifactCommitResult result) =>
        (result.InstallationEstablished
            ? (result.VerificationSucceeded ? "installed-verified:" : "installed-unverified:") + result.Status
                + ";current-integrity-not-guaranteed;manual-review-required"
            : "failed:" + result.Status)
        + (result.CleanupFailed ? ";cleanup-failed" : string.Empty);
}
