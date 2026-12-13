namespace Configurator.BrowserQualification;

internal static class QualificationContract
{
    internal static readonly IReadOnlyList<string> RequiredCheckIds =
    [
        "Q01-boot-and-package",
        "Q02-definition-admission",
        "Q03-typed-presence-omission",
        "Q04-secret-consent-and-hosted-custody",
        "Q05-complete-and-draft-outputs",
        "Q06-nested-import-conflicts",
        "Q07-deliberate-reveal-copy-download",
        "Q08-invalid-edit-fencing",
        "Q09-settings-and-explore-reloads",
        "Q10-offline-retry-delete-and-capacity",
        "Q11-custody-sink-canary-checks",
        "Q12-two-tab-update-safety",
        "Q13-keyboard-focus-rtl-and-mobile-reflow",
        "Q14-wave2-contrast-and-focus-rings",
        "Q15-scale-definition-admission-and-discovery",
        "Q16-host-healthz-headers-and-method-policy"
    ];

    internal static readonly IReadOnlyList<string> DefaultEngines = ["chromium", "firefox", "webkit"];

    /// <summary>
    /// Enforces fail-closed gate rules across requested engines and required check counts.
    /// </summary>
    internal static (bool Passed, string? FailureCode) ValidateRunGate(
        QualificationReport report,
        int minimumExpectedChecks,
        IReadOnlyList<string> expectedEngines)
    {
        if (minimumExpectedChecks < RequiredCheckIds.Count)
            return (false, "minimum-checks-below-contract");
        if (expectedEngines.Count == 0)
            return (false, "engines-empty");

        if (report.Format != QualificationReceiptWriter.ReportFormat || report.MinimumExpectedChecks != minimumExpectedChecks)
            return (false, "report-contract");
        if (report.Engines.Select(engine => engine.Engine).Distinct(StringComparer.Ordinal).Count() != report.Engines.Count)
            return (false, "engine-duplicate");
        if (new[] { expectedEngines, report.RequestedEngines, report.Engines.Select(engine => engine.Engine).ToArray() }
            .Any(names => names.Count != DefaultEngines.Count || !DefaultEngines.All(names.Contains)))
            return (false, "engine-missing");

        var byEngine = report.Engines.ToDictionary(engine => engine.Engine, StringComparer.Ordinal);
        foreach (string expected in expectedEngines)
        {
            if (!byEngine.TryGetValue(expected, out EngineRunSummary? summary))
                return (false, "engine-missing");
            if (!summary.Launched)
                return (false, "engine-launch-failed");
            if (summary.LaunchFailureCode is not null || !Version.TryParse(summary.EngineVersion, out _))
                return (false, "engine-version");

            var distinctChecks = summary.Checks
                .Select(check => check.CheckId)
                .Distinct(StringComparer.Ordinal)
                .ToHashSet(StringComparer.Ordinal);

            if (distinctChecks.Count < minimumExpectedChecks)
                return (false, "insufficient-checks");

            foreach (string requiredId in RequiredCheckIds)
                if (!distinctChecks.Contains(requiredId))
                    return (false, "missing-required-check");

            if (summary.Checks.Count != RequiredCheckIds.Count || summary.Checks.Any(check => check.Engine != expected
                || check.Locale != "en" || !double.IsFinite(check.DurationMs) || check.DurationMs < 0))
                return (false, "check-observation");
            if (summary.Checks.Any(check => !check.Passed || check.DiagnosticCode is not null))
                return (false, "check-failed");
        }

        return (true, null);
    }
}
