namespace Configurator.Desktop.ViewModels.Shell;

using Configurator.Desktop.Resources;

/// <summary>Maps diagnostic prefixes to fixed resources without rendering their private arguments.</summary>
internal static class DesktopStatusDisplay
{
    internal static string Resolve(string? status, DesktopStrings strings)
    {
        if (string.IsNullOrWhiteSpace(status)) return string.Empty;

        string code = status.Trim();
        int colonIndex = code.IndexOf(':', StringComparison.Ordinal);
        string prefix = colonIndex >= 0 ? code[..colonIndex] : code;

        string? resourceKey = ResourceKey(prefix);
        return resourceKey is not null ? strings.Read(resourceKey) : string.Empty;
    }

    private static string? ResourceKey(string prefix) => prefix switch
    {
        "definition-required" => "StatusCodeDefinitionRequired",
        "definition-loaded" => "StatusCodeDefinitionLoaded",
        "definition-invalid" => "StatusCodeDefinitionInvalid",
        "definition-revision-conflict" => "WorkspaceRevisionConflict",
        "definition-admission-limit" => "WorkspaceAdmissionLimit",
        "workspace-discard-denied" => "WorkspaceDiscardDenied",
        "workspace-discard-stale" => "WorkspaceDiscardStale",
        "definition-unreadable" => "StatusCodeDefinitionUnreadable",
        "path-empty" => "StatusCodePathEmpty",
        "load-cancelled" => "StatusCodeLoadCancelled",
        "inputs-changed" => "StatusCodeInputsChanged",
        "operation-cancelled" => "StatusCodeOperationCancelled",
        "close-failed" => "StatusCodeCloseFailed",
        "startup-failed" => "StatusCodeStartupFailed",
        "review-cancellation-requested" => "StatusCodeReviewCancellationRequested",
        "review-preparation-discarded" => "StatusCodeReviewPreparationDiscarded",
        "validation-ready" => "StatusCodeValidationReady",
        "validation-invalid" => "StatusCodeValidationInvalid",
        "artifact-ready" => "StatusCodePreparationReady",
        "artifact-incomplete" => "StatusCodePreparationIncomplete",
        "artifact-invalid" => "StatusCodePreparationInvalid",
        "preparation-fault" => "StatusCodePreparationFault",
        "save-complete" => "StatusCodeSaveComplete",
        "bundle-save-complete" => "StatusCodeBundleSaveComplete",
        "bundle-save-partial" => "StatusCodeBundleSavePartial",
        "bundle-save-blocked" => "StatusCodeBundleSaveBlocked",
        "bundle-invalid" => "StatusCodeBundleInvalid",
        "import-ready" => "StatusCodeImportReady",
        "import-comparison-ready" => "StatusCodeImportComparisonReady",
        "document-preview-ready" => "StatusCodeDocumentPreviewReady",
        "document-applied" => "StatusCodeDocumentApplied",
        "document-stale" => "StatusCodeDocumentStale",
        "selection-unavailable" => "StatusCodeSelectionUnavailable",
        "selection-nonlocal" => "StatusCodeSelectionNonlocal",
        _ when prefix.StartsWith("save-", StringComparison.Ordinal) => "StatusCodeSaveFailed",
        _ when prefix.StartsWith("bundle-save-", StringComparison.Ordinal) => "StatusCodeBundleSaveBlocked",
        _ when prefix.StartsWith("import-", StringComparison.Ordinal) => "StatusCodeImportFailed",
        _ when prefix.StartsWith("document-", StringComparison.Ordinal) => "StatusCodeDocumentError",
        _ when prefix.StartsWith("remote-", StringComparison.Ordinal) => "StatusCodeRemoteError",
        _ when prefix.StartsWith("store-", StringComparison.Ordinal) => "StatusCodeStoreOpenFailed",
        _ => null
    };
}
