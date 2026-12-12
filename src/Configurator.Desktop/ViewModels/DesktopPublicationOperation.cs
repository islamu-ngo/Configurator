namespace Configurator.Desktop.ViewModels;

using System.Security.Cryptography;
using Configurator.Artifacts;

internal enum DesktopPublicationInterruption
{
    Unsettled,
    Cancelled,
    Failed
}

/// <summary>The UI can report uncertainty without releasing bytes still borrowed by the native writer.</summary>
internal readonly struct DesktopPublicationMonitor(DesktopPublicationOperation publication)
{
    internal ProtectedArtifactPublicationReceipt Receipt => publication.Receipt;
    internal void MarkUnsettled() => publication.MarkUnknown(DesktopPublicationInterruption.Unsettled);
}

/// <summary>Retains borrowed publication storage and copied facts until the native consumer and cleanup settle.</summary>
internal sealed class DesktopPublicationOperation : IDisposable
{
    private readonly object _gate = new();
    private readonly byte[]? _bytes;
    private readonly Action<ProtectedArtifactPublicationReceipt> _changed;
    private ProtectedArtifactPublicationReceipt _receipt;
    private bool _disposed;

    internal DesktopPublicationOperation(IEnumerable<string> artifactIds,
        Action<ProtectedArtifactPublicationReceipt> changed, byte[]? bytes = null)
    {
        _bytes = bytes;
        _changed = changed;
        _receipt = new(Guid.CreateVersion7(),
            artifactIds.Select(id => new ProtectedArtifactBundleOutcome(id, null)), isSettled: false);
    }

    internal ProtectedArtifactPublicationReceipt Receipt { get { lock (_gate) return _receipt; } }

    internal void Observe(ProtectedArtifactBundleOutcome outcome)
    {
        ProtectedArtifactPublicationReceipt receipt;
        lock (_gate)
        {
            receipt = new(_receipt.AttemptId, _receipt.Outcomes.Select(item =>
                item.ArtifactId == outcome.ArtifactId ? outcome : item), isSettled: false,
                _receipt.CompletionCode, cleanupFailed: _receipt.CleanupFailed, isUnknown: _receipt.IsUnknown, failed: _receipt.Failed);
            _receipt = receipt;
        }
        _changed(receipt);
    }

    internal void Complete(IEnumerable<ProtectedArtifactBundleOutcome> outcomes,
        ProtectedArtifactBundleCompletionCode completionCode = ProtectedArtifactBundleCompletionCode.Completed,
        bool cleanupFailed = false)
    {
        lock (_gate)
            _receipt = new(_receipt.AttemptId, outcomes, isSettled: false, completionCode, cleanupFailed);
    }

    internal void MarkUnknown(DesktopPublicationInterruption reason)
    {
        ProtectedArtifactPublicationReceipt receipt;
        lock (_gate)
        {
            (ProtectedArtifactBundleCompletionCode? completion, bool failed) = reason switch
            {
                DesktopPublicationInterruption.Unsettled => (_receipt.CompletionCode, _receipt.Failed),
                DesktopPublicationInterruption.Cancelled => (ProtectedArtifactBundleCompletionCode.Cancelled, _receipt.Failed),
                DesktopPublicationInterruption.Failed => (_receipt.CompletionCode, true),
                _ => throw new ArgumentOutOfRangeException(nameof(reason))
            };
            receipt = new(_receipt.AttemptId, _receipt.Outcomes, isSettled: false,
                completion, _receipt.CleanupFailed, isUnknown: true, failed);
            _receipt = receipt;
        }
        _changed(receipt);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_bytes is not null) CryptographicOperations.ZeroMemory(_bytes);
        }
        finally
        {
            ProtectedArtifactPublicationReceipt receipt;
            lock (_gate)
            {
                receipt = new(_receipt.AttemptId, _receipt.Outcomes, isSettled: true, _receipt.CompletionCode,
                    cleanupFailed: _receipt.CleanupFailed, isUnknown: _receipt.IsUnknown, failed: _receipt.Failed);
                _receipt = receipt;
            }
            _changed(receipt);
        }
    }
}
