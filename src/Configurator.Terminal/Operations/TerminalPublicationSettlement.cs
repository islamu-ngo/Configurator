namespace Configurator.Terminal;

using Configurator.Artifacts;

internal readonly struct TerminalPublicationSettlement
{
    private TerminalPublicationSettlement(TerminalArtifactResult? result, ProtectedArtifactBundleCompletionCode? completionCode)
    {
        Result = result;
        CompletionCode = completionCode;
    }

    private TerminalArtifactResult? Result { get; }
    private ProtectedArtifactBundleCompletionCode? CompletionCode { get; }
    private bool IsFailed => CompletionCode is null;

    internal ProtectedArtifactPublicationReceipt CreateReceipt(Guid attemptId, ProtectedArtifactPublicationReceipt? current) =>
        new(attemptId, Result?.Outcomes ?? current?.Outcomes ?? [],
            isSettled: true, CompletionCode, cleanupFailed: Result?.CleanupFailed == true,
            isUnknown: IsFailed, failed: IsFailed);

    internal static TerminalPublicationSettlement Returned(TerminalArtifactResult result) => new(result, result.CompletionCode);
    internal static TerminalPublicationSettlement Cancelled => new(result: null, ProtectedArtifactBundleCompletionCode.Cancelled);
    internal static TerminalPublicationSettlement Failed => default;
}
