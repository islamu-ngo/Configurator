using Configurator.Artifacts;

namespace Configurator.Cli.Execution.Results;

/// <summary>Retains established publication facts independently of later work and receipt delivery.</summary>
internal sealed class CliOutcomeLedger(int maximumOutputBytes)
{
    private CliCommandResult? _planned;
    private CliReceiptContext? _receipt;

    internal void Bind(CliReceiptContext receipt)
    {
        if (_receipt is not null) throw new InvalidOperationException("receipt-already-bound");
        _receipt = receipt;
    }

    internal bool Fits(CliCommandResult result) => CliResultPlan.Fits(maximumOutputBytes, Receipt, result);

    private CliReceiptContext Receipt => _receipt ?? throw new InvalidOperationException("receipt-not-bound");

    internal void Plan(CliCommandResult result)
    {
        if (_planned is not null) throw new InvalidOperationException("publication-plan-sealed");
        CliCommandResult reserved = result with
        {
            Artifacts = result.Artifacts.Select(artifact => artifact with { WriteStatus = "not-attempted" }).ToArray(),
            Cleanup = "unknown"
        };
        CliResultPlan.EnsureCapacity(maximumOutputBytes, Receipt, reserved);
        _planned = reserved;
    }

    internal void Record(int index, string status)
    {
        if (_planned is null) throw new InvalidOperationException("publication-plan-missing");
        CliMachineArtifact[] artifacts = _planned.Artifacts.ToArray();
        CliMachineArtifact artifact = artifacts[index];
        if (status == "unknown" && artifact.Installation == "established") return;
        artifacts[index] = artifact with
        {
            WriteStatus = status,
            Installation = status == "unknown" && artifact.Installation != "not-applicable" ? "unknown" : artifact.Installation,
            Verification = status == "unknown" && artifact.Verification != "not-applicable" ? "unknown" : artifact.Verification
        };
        _planned = _planned with { Artifacts = artifacts };
    }

    internal void Record(string artifactId, CliPublicationOutcome outcome)
    {
        if (_planned is null) throw new InvalidOperationException("publication-plan-missing");
        int index = Array.FindIndex(_planned.Artifacts.ToArray(), artifact => artifact.Id == artifactId);
        if (index < 0) throw new InvalidOperationException("publication-artifact-unknown");
        Record(index, outcome);
    }

    private void Record(int index, CliPublicationOutcome outcome)
    {
        if (_planned is null) throw new InvalidOperationException("publication-plan-missing");
        if (outcome.Result?.CleanupFailed == true) Cleanup("failed");
        CliMachineArtifact[] artifacts = _planned.Artifacts.ToArray();
        CliMachineArtifact artifact = artifacts[index];
        if (artifact.Installation == "established" && outcome.Result is not { InstallationEstablished: true }) return;
        artifacts[index] = artifact with
        {
            WriteStatus = WriteStatus(outcome),
            Installation = InstallationStatus(outcome),
            Verification = VerificationStatus(outcome)
        };
        _planned = _planned with { Artifacts = artifacts };
    }

    private static string WriteStatus(CliPublicationOutcome outcome)
    {
        if (outcome.DeliveredToStandardOutput || outcome.Result?.InstallationEstablished == true) return "written";
        return outcome.Unknown ? "unknown" : RejectionStatus(outcome.Result?.Status);
    }

    private static string RejectionStatus(ProtectedArtifactStatus? status) => status switch
    {
        ProtectedArtifactStatus.TargetExists or ProtectedArtifactStatus.TargetChanged => "conflict",
        ProtectedArtifactStatus.IoFailure => "failed",
        null => "not-attempted",
        ProtectedArtifactStatus.UnsupportedPlatform or ProtectedArtifactStatus.UnsafeTarget
            or ProtectedArtifactStatus.PermissionDenied or ProtectedArtifactStatus.InvalidRequest => "blocked",
        _ => "unknown"
    };

    private static string InstallationStatus(CliPublicationOutcome outcome)
    {
        if (outcome.DeliveredToStandardOutput) return "not-applicable";
        if (outcome.Result is { } result) return result.InstallationEstablished ? "established" : "not-established";
        return outcome.Unknown ? "unknown" : "not-attempted";
    }

    private static string VerificationStatus(CliPublicationOutcome outcome)
    {
        if (outcome.DeliveredToStandardOutput) return "not-applicable";
        if (outcome.Result is not { } result) return outcome.Unknown ? "unknown" : "not-attempted";
        if (!result.InstallationEstablished) return "not-attempted";
        return result.VerificationSucceeded ? "succeeded" : "failed";
    }

    internal void Cleanup(string status)
    {
        if (_planned is not null && _planned.Cleanup != "failed") _planned = _planned with { Cleanup = status };
    }

    internal void BeginPublication()
    {
        if (_planned is null) throw new InvalidOperationException("publication-plan-missing");
        for (int index = 0; index < _planned.Artifacts.Count; index++) Record(index, "unknown");
    }

    internal CliCommandResult Apply(CliPublicationResult publication, CliCommandResult result, bool blockedRejections = false)
    {
        if (_planned is null) throw new InvalidOperationException("publication-plan-missing");
        if (publication.Outcomes.Count != _planned.Artifacts.Count)
        {
            BeginPublication();
            Cleanup("unknown");
            return Preserve(CliResults.Failure(CliExitCode.Internal, "publication-status-invalid"));
        }
        for (int index = 0; index < publication.Outcomes.Count; index++)
            Record(index, publication.Outcomes[index]);
        bool cleanupFailed = publication.CleanupFailed || publication.Outcomes.Any(item => item.Result?.CleanupFailed == true);
        Cleanup(cleanupFailed ? "failed" : "completed");
        if (cleanupFailed || Failed(publication))
            result = Failure(publication, result, cleanupFailed: cleanupFailed, blockedRejections: blockedRejections);
        else if (publication.Cancelled)
            result = result with
            {
                Exit = CliExitCode.Cancelled,
                Completion = "cancelled",
                Diagnostics = [new(Code: "cancelled", Path: "", Severity: "error")]
            };
        return Preserve(result);
    }

    private static bool Failed(CliPublicationResult publication) =>
        publication.Outcomes.Any(item => item.Unknown || item.Result is { Succeeded: false })
        || !publication.Cancelled && publication.Outcomes.Any(item => item.Result is null && !item.DeliveredToStandardOutput);

    private static CliCommandResult Failure(CliPublicationResult publication, CliCommandResult result,
        bool cleanupFailed, bool blockedRejections) => result with
        {
            Exit = !cleanupFailed && blockedRejections
            && publication.Outcomes.Any(item => item.Result is { InstallationEstablished: false })
            && publication.Outcomes.All(IsKnownOrRejected)
            ? CliExitCode.Blocked : CliExitCode.Io,
            Completion = "failed",
            Diagnostics = [new(Code: cleanupFailed ? "publication-cleanup-failed" : "publication-failed", Path: "/output", Severity: "error")]
        };

    private static bool IsKnownOrRejected(CliPublicationOutcome outcome) =>
        !outcome.Unknown && outcome.Result is null or { Succeeded: true }
            or
        {
            InstallationEstablished: false, Status: ProtectedArtifactStatus.UnsupportedPlatform
                or ProtectedArtifactStatus.TargetExists or ProtectedArtifactStatus.TargetChanged
                or ProtectedArtifactStatus.PermissionDenied or ProtectedArtifactStatus.UnsafeTarget
                or ProtectedArtifactStatus.InvalidRequest
        };

    internal CliCommandResult Preserve(CliCommandResult result)
    {
        if (_planned is null) return result;
        bool cleanupFailed = _planned.Cleanup == "failed";
        bool verificationFailed = _planned.Artifacts.Any(artifact => artifact.Verification == "failed");
        if ((cleanupFailed || verificationFailed) && result.Exit is CliExitCode.Success or CliExitCode.Cancelled)
            result = result with
            {
                Exit = CliExitCode.Io,
                Completion = "failed",
                Diagnostics = [new(Code: cleanupFailed ? "publication-cleanup-failed" : "publication-failed", Path: "/output", Severity: "error")]
            };
        return result with
        {
            Artifacts = _planned.Artifacts,
            Cleanup = _planned.Cleanup,
            DefinitionDigest = _planned.DefinitionDigest,
            EnvSchemaReport = _planned.EnvSchemaReport,
            LocalOrigin = _planned.LocalOrigin,
            Coverage = _planned.Coverage,
            Readiness = _planned.Readiness,
            Preparation = _planned.Preparation
        };
    }

}
