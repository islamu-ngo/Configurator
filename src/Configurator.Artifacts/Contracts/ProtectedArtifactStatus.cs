namespace Configurator.Artifacts;

public enum ProtectedArtifactStatus
{
    Written,
    InvalidRequest,
    TargetExists,
    UnsafeTarget,
    TargetChanged,
    PermissionDenied,
    IoFailure,
    UnsupportedPlatform
}
