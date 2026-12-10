using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Configurator.Core;


namespace Configurator.Artifacts;

/// <summary>Historical installation and immediate verification facts, not a guarantee of continued destination integrity.</summary>
public sealed record ProtectedArtifactCommitResult
{
    private ProtectedArtifactCommitResult(ProtectedArtifactStatus status, bool installationEstablished,
        bool verificationSucceeded, bool cleanupFailed)
    {
        Status = status;
        InstallationEstablished = installationEstablished;
        VerificationSucceeded = verificationSucceeded;
        CleanupFailed = cleanupFailed;
    }

    public ProtectedArtifactStatus Status { get; }
    public bool InstallationEstablished { get; }
    public bool VerificationSucceeded { get; }
    public bool CleanupFailed { get; }
    public bool Succeeded => InstallationEstablished && VerificationSucceeded && !CleanupFailed;

    public static ProtectedArtifactCommitResult NotInstalled(ProtectedArtifactStatus status)
    {
        if (!Enum.IsDefined(status) || status == ProtectedArtifactStatus.Written)
            throw new ArgumentOutOfRangeException(nameof(status));
        return new(status, installationEstablished: false, verificationSucceeded: false, cleanupFailed: false);
    }

    public static ProtectedArtifactCommitResult InstalledVerified() =>
        new(ProtectedArtifactStatus.Written, installationEstablished: true, verificationSucceeded: true, cleanupFailed: false);

    public static ProtectedArtifactCommitResult InstalledUnverified() =>
        new(ProtectedArtifactStatus.TargetChanged, installationEstablished: true, verificationSucceeded: false, cleanupFailed: false);

    /// <summary>Records cleanup failure without changing the historical installation or verification facts.</summary>
    public ProtectedArtifactCommitResult WithCleanupFailure() =>
        new(Status, installationEstablished: InstallationEstablished, verificationSucceeded: VerificationSucceeded, cleanupFailed: true);
}
