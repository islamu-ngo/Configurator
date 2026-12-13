namespace Configurator.Terminal.Operations;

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

    internal static bool Succeeded(ProtectedArtifactPublicationReceipt receipt) =>
        receipt is
        {
            IsSettled: true, Failed: false, IsUnknown: false, CleanupFailed: false, Outcomes.Count: > 0,
            CompletionCode: ProtectedArtifactBundleCompletionCode.Completed
        }
        && receipt.Outcomes.All(item => item.Result is { Succeeded: true });

    internal ProtectedArtifactPublicationReceipt CreateReceipt(Guid attemptId, ProtectedArtifactPublicationReceipt? current) =>
        new(attemptId, Result?.Outcomes ?? current?.Outcomes ?? [],
            isSettled: true, CompletionCode, cleanupFailed: Result?.CleanupFailed == true,
            isUnknown: IsFailed, failed: IsFailed);

    internal static TerminalPublicationSettlement Returned(TerminalArtifactResult result) => new(result, result.CompletionCode);
    internal static TerminalPublicationSettlement Cancelled => new(result: null, ProtectedArtifactBundleCompletionCode.Cancelled);
    internal static TerminalPublicationSettlement Failed => default;
}
