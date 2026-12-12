namespace Configurator.Artifacts;

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Configurator.Core;
using Configurator.Core.Artifacts;

public static class ProtectedArtifactBundlePublisher
{
    /// <summary>Prepares every destination before create-only commits; observes established outcomes before cancellation and retains them across observer or cleanup failure.</summary>
    public static async Task<ProtectedArtifactBundleResult> PublishAsync(IProtectedArtifactWriter writer,
        IReadOnlyList<DefinitionArtifact> artifacts, string directory,
        Action<ProtectedArtifactBundleOutcome>? outcomeObserver = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(artifacts);
        ArgumentNullException.ThrowIfNull(directory);
        if (artifacts.Count is < 1 or > 64) return new([]);
        DefinitionArtifact[] selected = artifacts.ToArray();
        if (selected.Any(item => item is null)) return new([]);

        var publication = new Publication(writer, selected, directory, outcomeObserver, cancellationToken);
        return await publication.ExecuteAsync().ConfigureAwait(continueOnCapturedContext: false);
    }

    private sealed class Publication(
        IProtectedArtifactWriter writer, DefinitionArtifact[] selected, string directory,
        Action<ProtectedArtifactBundleOutcome>? outcomeObserver, CancellationToken cancellationToken)
    {
        private readonly List<ProtectedArtifactPreparation> _prepared = new(selected.Length);
        private readonly List<byte[]> _payloads = new(selected.Length);
        private readonly ProtectedArtifactBundleOutcome[] _outcomes = selected
            .Select(item => new ProtectedArtifactBundleOutcome(item.ArtifactId, null)).ToArray();
        private ProtectedArtifactBundleCompletionCode _completionCode = ProtectedArtifactBundleCompletionCode.Completed;
        private bool _cleanupFailed;

        internal async Task<ProtectedArtifactBundleResult> ExecuteAsync()
        {
            if (IsInvalid())
                FailAll(ProtectedArtifactStatus.InvalidRequest);
            else if (!writer.IsAvailable)
                FailAll(ProtectedArtifactStatus.UnsupportedPlatform);
            else
            {
                try { await PublishPreparedAsync().ConfigureAwait(continueOnCapturedContext: false); }
                finally { ReleasePreparations(); }
            }
            return new(_outcomes, _completionCode, _cleanupFailed);
        }

        private void ReleasePreparations()
        {
            try
            {
                foreach (ProtectedArtifactPreparation preparation in _prepared)
                {
                    try { preparation.Dispose(); }
                    catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
                    {
                        // Containment reason: Record each failed disposal without interrupting disposal of the remaining preparations.
                        _cleanupFailed = true;
                    }
                }
            }
            finally
            {
                foreach (byte[] payload in _payloads) CryptographicOperations.ZeroMemory(payload);
            }
        }

        private bool IsInvalid()
        {
            DefinitionArtifact first = selected[0];
            return string.IsNullOrWhiteSpace(directory)
                || selected.Select(item => item.ArtifactId).Distinct(StringComparer.Ordinal).Count() != selected.Length
                || selected.Select(item => item.FileName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != selected.Length
                || selected.Any(item => item.Sensitivity != ArtifactSensitivity.Restricted
                    || !item.IsFromSamePreparation(first)
                    || item.InputRevision != first.InputRevision);
        }

        private void RecordOutcome(int index, ProtectedArtifactCommitResult result)
        {
            _outcomes[index] = _outcomes[index] with { Result = result };
            if (_completionCode == ProtectedArtifactBundleCompletionCode.ObserverFailed) return;
            try { outcomeObserver?.Invoke(_outcomes[index]); }
            catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
            {
                // Containment reason: Record the outcome before invoking the observer, then stop notifying if the observer fails.
                _completionCode = ProtectedArtifactBundleCompletionCode.ObserverFailed;
            }
        }

        private void FailAll(ProtectedArtifactStatus status)
        {
            for (int index = 0; index < _outcomes.Length; index++)
                RecordOutcome(index, ProtectedArtifactCommitResult.NotInstalled(status));
        }

        private async Task PublishPreparedAsync()
        {
            for (int index = 0; index < selected.Length; index++)
            {
                if (Cancelled()) return;
                if (!await PrepareAsync(index).ConfigureAwait(continueOnCapturedContext: false)) return;
            }

            await CommitAsync().ConfigureAwait(continueOnCapturedContext: false);
        }

        private async Task<bool> PrepareAsync(int index)
        {
            DefinitionArtifact artifact = selected[index];
            string target;
            try { target = Path.Combine(path1: directory, path2: artifact.FileName); }
            catch (ArgumentException)
            {
                RecordOutcome(index, ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.InvalidRequest));
                return false;
            }
            ProtectedArtifactPreparation preparation;
            try
            {
                ReadOnlyMemory<byte> payload = artifact.Bytes;
                if (!MemoryMarshal.TryGetArray(payload, out ArraySegment<byte> segment) || segment.Array is null)
                    throw new InvalidOperationException("artifact-payload-not-array");
                _payloads.Add(segment.Array);
                preparation = await writer.PrepareAsync(ArtifactKind.Configuration,
                    target, payload, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _completionCode = ProtectedArtifactBundleCompletionCode.Cancelled;
                return false;
            }
            catch (ObjectDisposedException)
            {
                RecordOutcome(index, ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.InvalidRequest));
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                RecordOutcome(index, ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.PermissionDenied));
                return false;
            }
            catch (IOException)
            {
                RecordOutcome(index, ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.IoFailure));
                return false;
            }
            _prepared.Add(preparation);
            if (preparation.RejectionStatus is { } rejection)
            {
                RecordOutcome(index, ProtectedArtifactCommitResult.NotInstalled(rejection));
                return false;
            }
            return true;
        }

        private async Task CommitAsync()
        {
            for (int index = 0; index < _prepared.Count; index++)
            {
                if (Cancelled()) return;
                ProtectedArtifactPreparation preparation = _prepared[index];
                ProtectedArtifactCommitResult result;
                try
                {
                    result = await preparation.CommitAsync(cancellationToken)
                        .ConfigureAwait(continueOnCapturedContext: false);
                }
                catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception)
                    && preparation.EstablishedResult is not null)
                {
                    // Containment reason: Retain the per-artifact installation fact already recorded when the commit delegate throws.
                    result = preparation.EstablishedResult;
                    if (cancellationToken.IsCancellationRequested)
                        _completionCode = ProtectedArtifactBundleCompletionCode.Cancelled;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    _completionCode = ProtectedArtifactBundleCompletionCode.Cancelled;
                    return;
                }
                catch (UnauthorizedAccessException)
                {
                    result = ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.PermissionDenied);
                }
                catch (IOException)
                {
                    result = ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.IoFailure);
                }
                finally { _cleanupFailed |= preparation.CleanupFailed; }
                _cleanupFailed |= result.CleanupFailed;
                RecordOutcome(index, result);
                if (!result.Succeeded || _cleanupFailed || _completionCode == ProtectedArtifactBundleCompletionCode.Cancelled
                    || _completionCode == ProtectedArtifactBundleCompletionCode.ObserverFailed) return;
            }
        }

        private bool Cancelled()
        {
            if (!cancellationToken.IsCancellationRequested) return false;
            _completionCode = ProtectedArtifactBundleCompletionCode.Cancelled;
            return true;
        }
    }
}
