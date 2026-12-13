namespace Configurator.Artifacts.Profiles;

using System.Security.Cryptography;
using Configurator.Core;
using Configurator.Core.Composition;
using Configurator.Core.Profiles;

/// <summary>Immutable opaque revision files, each published through the protected writer's commit barrier.</summary>
public sealed class LocalProfileVaultStore : IProfileVaultStore
{
    private readonly string _root;
    private readonly IProtectedArtifactWriter _writer;
    private readonly Action? _afterFileObservation;

    public LocalProfileVaultStore(string root, IProtectedArtifactWriter? writer = null) : this(root, writer, null) { }

    internal LocalProfileVaultStore(string root, IProtectedArtifactWriter? writer, Action? afterFileObservation)
    {
        try
        {
            if (root is not { Length: > 0 and <= 4096 } || !Path.IsPathFullyQualified(root))
                throw new ProfileVaultStoreException(ProtectedArtifactStatus.InvalidRequest);
            _root = Path.GetFullPath(root);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            // Containment reason: Reject vault path normalization failures without exposing the configured root.
            throw new ProfileVaultStoreException(ProtectedArtifactStatus.InvalidRequest);
        }
        _writer = writer ?? new ProtectedArtifactWriter();
        _afterFileObservation = afterFileObservation;
    }

    public async ValueTask<IReadOnlyList<ProfileRevisionDescriptor>> ListAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsLinux() || !_writer.IsAvailable)
            throw new ProfileVaultStoreException(ProtectedArtifactStatus.UnsupportedPlatform);
        return await Task.Run(() =>
        {
            try
            {
                ProfileFileReader.EnsureRoot(_root);
                return ProfileFileReader.List(_root, cancellationToken, _afterFileObservation);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CompositionException)
            {
                // Containment reason: Refuse to list vault revisions if access or filesystem checks fail, without returning vault paths.
                throw new ProfileVaultStoreException(ProtectedArtifactStatus.UnsafeTarget);
            }
        }, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
    }

    public async ValueTask<byte[]> ReadAsync(ProfileRevisionDescriptor revision, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(revision);
        if (!OperatingSystem.IsLinux() || !_writer.IsAvailable)
            throw new ProfileVaultStoreException(ProtectedArtifactStatus.UnsupportedPlatform);
        try
        {
            return await Task.Run(async () =>
                await ProfileFileReader.ReadAsync(_root, revision, _afterFileObservation, cancellationToken).ConfigureAwait(continueOnCapturedContext: false),
                cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CompositionException)
        {
            // Containment reason: Refuse the revision read without exposing vault paths or filesystem exception details.
            throw new ProfileVaultStoreException(ProtectedArtifactStatus.UnsafeTarget);
        }
    }

    public async Task<ProtectedArtifactBundleResult> SaveAsync(Guid profileId, Guid snapshotId, ProfileFileKind kind,
        ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default)
    {
        string name = ProfileRevisionDescriptor.NameOf(profileId: profileId, snapshotId: snapshotId, kind);
        if (!OperatingSystem.IsLinux() || !_writer.IsAvailable)
        {
            var unsupported = ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.UnsupportedPlatform);
            return new([new(name, unsupported)]);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (bytes.Length is 0 or > ProfileContainerPolicy.MaximumContainerBytes)
            throw new ProfileVaultStoreException(ProtectedArtifactStatus.InvalidRequest);
        return await SaveRevisionAsync(name, kind, bytes.ToArray(), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
    }

    private async Task<ProtectedArtifactBundleResult> SaveRevisionAsync(string name, ProfileFileKind kind,
        byte[] owned, CancellationToken cancellationToken)
    {
        ProtectedArtifactCommitResult? installed = null;
        var completion = ProtectedArtifactBundleCompletionCode.Completed;
        bool cleanupFailed = false;
        ProtectedArtifactPreparation? preparation = null;
        try
        {
            if (kind == ProfileFileKind.Encrypted) _ = ProfileContainerPolicy.Admit(owned);
            else _ = CompareBaselineCodec.ParseJson(owned);
            var rootIdentity = await Task.Run(() => ProfileFileReader.EnsureRoot(_root), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            preparation = await _writer.PrepareAsync(ArtifactKind.Configuration, Path.Combine(path1: _root, path2: name),
                owned, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            installed = await CommitRevisionAsync(preparation, rootIdentity, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
            if (cancellationToken.IsCancellationRequested) completion = ProtectedArtifactBundleCompletionCode.Cancelled;
        }
        catch (Exception exception) when (preparation?.CommitStarted == true &&
            CanReportInterruption(exception, preparation, cancellationToken))
        {
            // Containment reason: Keep established installation or mark the interrupted commit unknown, even if cleanup failed.
            installed = preparation.EstablishedResult;
            if (cancellationToken.IsCancellationRequested) completion = ProtectedArtifactBundleCompletionCode.Cancelled;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            completion = ProtectedArtifactBundleCompletionCode.Cancelled;
        }
        catch (ProfileVaultStoreException exception)
        {
            installed = ProtectedArtifactCommitResult.NotInstalled(exception.Status);
        }
        catch (UnauthorizedAccessException)
        {
            installed = ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.PermissionDenied);
        }
        catch (Exception exception) when (exception is IOException or CompositionException)
        {
            // Containment reason: Report filesystem failures as IoFailure when no installation receipt has been established.
            installed = ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.IoFailure);
        }
        finally
        {
            cleanupFailed = FinishPreparation(preparation, owned);
        }
        return new([new(name, installed) { IsUnknown = preparation?.CommitStarted == true && installed is null }],
            completion, cleanupFailed);
    }

    private static bool CanReportInterruption(Exception exception, ProtectedArtifactPreparation preparation,
        CancellationToken cancellationToken) =>
        preparation.EstablishedResult is not null ? ExceptionPolicy.IsRecoverable(exception)
            : exception is IOException or UnauthorizedAccessException or ProfileVaultStoreException or CompositionException
                || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested);

    private async Task<ProtectedArtifactCommitResult> CommitRevisionAsync(ProtectedArtifactPreparation preparation,
        Composition.LinuxDirectoryInterop.NativeIdentity rootIdentity, CancellationToken cancellationToken)
    {
        if (!await Task.Run(() => ProfileFileReader.RootMatches(_root, rootIdentity), cancellationToken).ConfigureAwait(continueOnCapturedContext: false))
            throw new ProfileVaultStoreException(ProtectedArtifactStatus.TargetChanged);
        ProtectedArtifactCommitResult installed = await preparation.CommitAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        if (installed.InstallationEstablished &&
            !await Task.Run(() => ProfileFileReader.RootMatches(_root, rootIdentity)).ConfigureAwait(continueOnCapturedContext: false))
            installed = installed.CleanupFailed
                ? ProtectedArtifactCommitResult.InstalledUnverified().WithCleanupFailure()
                : ProtectedArtifactCommitResult.InstalledUnverified();
        return installed;
    }

    private static bool FinishPreparation(ProtectedArtifactPreparation? preparation, byte[] owned)
    {
        try { preparation?.Dispose(); }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: Record preparation disposal failure without masking the save outcome or skipping the buffer wipe.
            return true;
        }
        finally { CryptographicOperations.ZeroMemory(owned); }
        return preparation?.CleanupFailed == true;
    }
}
