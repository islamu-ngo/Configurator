namespace Configurator.Browser.Components.Configuration;

using System.Globalization;
using Configurator.Browser.Resources;
using Configurator.Presentation;

internal enum StatusRecoveryTarget { Correction, Consent, Import, Profile, RetryAggregateExport, Files, Context, Review }

internal sealed record StatusRecoveryAction(StatusRecoveryTarget Target, string LabelKey)
{
    internal string TargetToken => Target switch
    {
        StatusRecoveryTarget.Correction => "correction",
        StatusRecoveryTarget.Consent => "consent",
        StatusRecoveryTarget.Import => "import",
        StatusRecoveryTarget.Profile => "profile",
        StatusRecoveryTarget.RetryAggregateExport => "retry-aggregate-export",
        StatusRecoveryTarget.Files => "files",
        StatusRecoveryTarget.Context => "context",
        StatusRecoveryTarget.Review => "review",
        _ => throw new ArgumentOutOfRangeException(nameof(Target))
    };
}

/// <summary>Pairs the machine status with its recovery action and formats public metadata in the current locale.</summary>
internal sealed class ConfigurationEditorStatus
{
    private readonly string _resourceKey;
    private readonly object?[] _arguments;

    internal ConfigurationEditorStatus(string code, string resourceKey, params object?[] arguments)
    {
        Code = code;
        _resourceKey = resourceKey;
        _arguments = arguments;
        Recovery = code switch
        {
            "input-type-invalid" or "preparation-rejected" or "answer-budget-exceeded"
                => new(StatusRecoveryTarget.Correction, "RecoverCorrection"),
            "import-secret-consent-required"
                => new(StatusRecoveryTarget.Consent, "ReviewSecretConsent"),
            "import-too-large" or "import-read-failed" or "import-cancelled" or "inverse-unsupported"
                => new(StatusRecoveryTarget.Import, "RecoverImport"),
            _ when resourceKey is "ImportRefusedStatus" or "AutofillRefusedStatus" or "ImportUnsupportedStatus"
                => new(StatusRecoveryTarget.Import, "RecoverImport"),
            "profile-private-output-required"
                => new(StatusRecoveryTarget.Profile, "RecoverProfile"),
            "aggregate-export-unavailable"
                => new(StatusRecoveryTarget.RetryAggregateExport, "RetryFileExport"),
            "aggregate-export-rejected"
                => new(StatusRecoveryTarget.Files, "RecoverExportFiles"),
            "deployment-context-invalid"
                => new(StatusRecoveryTarget.Context, "ConfigurationContext"),
            "transfer-rejected"
                => new(StatusRecoveryTarget.Review, "WorkflowReview"),
            _ => null
        };
    }

    internal string Code { get; }
    internal StatusRecoveryAction? Recovery { get; }
    internal bool IsQuiet => Code == "workspace-ready" && Recovery is null;

    internal string Message(string locale) =>
        string.Format(CultureInfo.GetCultureInfo(locale), BrowserStrings.Get(key: _resourceKey, locale: locale), _arguments);

    internal static ConfigurationEditorStatus Ready(DefinitionSessionPrivacy privacy) =>
        new(code: "workspace-ready", resourceKey: privacy == DefinitionSessionPrivacy.BrowserSecretsEnabled
            ? "SecretEntryEnabledStatus" : "WorkspaceReadyStatus");

    internal static ConfigurationEditorStatus StartupFailed(bool offline) => offline
        ? new(code: "app-preparation-offline", resourceKey: "AppPreparationOfflineStatus")
        : new(code: "app-preparation-incomplete", resourceKey: "AppPreparationIncompleteStatus");

    internal static ConfigurationEditorStatus ConsentChanged(bool enabled) => enabled
        ? new(code: "secret-entry-enabled", resourceKey: "SecretEntryEnabledStatus")
        : new(code: "secret-entry-revoked", resourceKey: "SecretEntryRevokedStatus");

    internal static ConfigurationEditorStatus AnswersChanged(int previousRequired, int required) =>
        previousRequired == required
            ? new(code: "answers-changed", resourceKey: "AnswersChangedStatus")
            : new(code: "answers-changed", resourceKey: "RequiredWorkChangedStatus", previousRequired, required);

    internal static ConfigurationEditorStatus Prepared(int count, bool incompleteDraft)
    {
        string key = (incompleteDraft, count) switch
        {
            (true, 1) => "PreparedDraftStatus",
            (true, _) => "PreparedDraftsStatus",
            (false, 1) => "PreparedArtifactStatus",
            _ => "PreparedArtifactsStatus"
        };
        return new(code: "preparation-ready", resourceKey: key, count);
    }

    internal static ConfigurationEditorStatus ClipboardExport(bool copied) => copied
        ? new(code: "aggregate-copied", resourceKey: "AggregateCopiedStatus")
        : new(code: "aggregate-export-unavailable", resourceKey: "ClipboardUnavailableStatus");

    internal static ConfigurationEditorStatus ArchiveExport(bool downloaded) => downloaded
        ? new(code: "aggregate-download-requested", resourceKey: "AggregateDownloadedStatus")
        : new(code: "aggregate-export-unavailable", resourceKey: "DownloadUnavailableStatus");
}
