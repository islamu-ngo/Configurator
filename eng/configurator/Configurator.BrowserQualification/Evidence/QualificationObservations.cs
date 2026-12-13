namespace Configurator.BrowserQualification;

/// <summary>
/// Value-free outcome of a single qualification check executed in a real browser engine.
/// </summary>
internal sealed record CheckOutcome
{
    public required string CheckId { get; init; }
    public required string Engine { get; init; }
    public required string Locale { get; init; }
    public required bool Passed { get; init; }
    public required double DurationMs { get; init; }
    public required string? DiagnosticCode { get; init; }
}

/// <summary>
/// Per-engine launch and check execution summary.
/// </summary>
internal sealed record EngineRunSummary
{
    public required string Engine { get; init; }
    public required bool Launched { get; init; }
    public string? EngineVersion { get; init; }
    public string? LaunchFailureCode { get; init; }
    public required IReadOnlyList<CheckOutcome> Checks { get; init; }

    internal static EngineRunSummary LaunchFailed(string engine, string code) =>
        new() { Engine = engine, Launched = false, LaunchFailureCode = code, Checks = [] };
}

/// <summary>
/// Complete multi-engine browser qualification report.
/// </summary>
internal sealed record QualificationReport
{
    public required string Format { get; init; }
    public required string BaseUrl { get; init; }
    public required string RecordedAt { get; init; }
    public required int MinimumExpectedChecks { get; init; }
    public required IReadOnlyList<string> RequestedEngines { get; init; }
    public required bool Passed { get; init; }
    public required IReadOnlyList<EngineRunSummary> Engines { get; init; }
}

/// <summary>
/// Independently supplied digests bound into emitted support qualification receipts.
/// </summary>
internal sealed record ReceiptIdentity
{
    internal required string ProductSourceInputsDigest { get; init; }
    internal required string BuildRecipeDigest { get; init; }
    internal required string PayloadDigest { get; init; }
    internal required string Commit { get; init; }
    internal required string? DirtyInputsDigest { get; init; }
    internal required string HostDigest { get; init; }
    internal required string TestRunnerRid { get; init; }
}
