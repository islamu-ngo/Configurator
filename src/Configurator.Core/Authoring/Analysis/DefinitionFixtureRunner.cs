namespace Configurator.Core.Definitions.Authoring;

using System.Collections.ObjectModel;
using Configurator.Core.Artifacts;

public enum DefinitionFixtureCaseOutcome
{
    Passed,
    PassedExpectedRefusal,
    Failed
}

public sealed record DefinitionFixtureCaseResult
{
    public required string CaseId { get; init; }
    public required string Kind { get; init; }
    public required bool ExpectedRefusal { get; init; }
    public required string? FailureCode { get; init; }
    public DefinitionFixtureCaseOutcome Outcome => FailureCode is not null
        ? DefinitionFixtureCaseOutcome.Failed
        : ExpectedRefusal ? DefinitionFixtureCaseOutcome.PassedExpectedRefusal : DefinitionFixtureCaseOutcome.Passed;

    public required IReadOnlyList<string> ObservedDiagnosticCodes
    {
        get;
        init => field = Array.AsReadOnly(value.ToArray());
    }

    public required IReadOnlyList<string> ObservedArtifactIds
    {
        get;
        init => field = Array.AsReadOnly(value.ToArray());
    }
}

public sealed class DefinitionFixtureRunReport
{
    internal DefinitionFixtureRunReport(
        Definition definition,
        DefinitionFixtureDocument suite,
        IReadOnlyList<DefinitionFixtureCaseResult> results)
    {
        DefinitionDigest = definition.Digest.Value;
        FixtureDigest = suite.Digest.Value;
        EngineVersion = ConfiguratorVersion.Current;
        Scope = DefinitionFixtureRunner.ConformanceScope;
        ClaimBoundary = DefinitionFixtureRunner.DefaultClaimBoundary;
        Results = results;
        TotalCases = results.Count;
        int passed = 0;
        int failed = 0;
        int expectedRefusals = 0;
        foreach (DefinitionFixtureCaseResult result in results)
        {
            if (result.Outcome == DefinitionFixtureCaseOutcome.Failed) failed++;
            else passed++;
            if (result.Outcome == DefinitionFixtureCaseOutcome.PassedExpectedRefusal) expectedRefusals++;
        }
        PassedCases = passed;
        FailedCases = failed;
        ExpectedRefusalCases = expectedRefusals;
        Passed = TotalCases > 0 && FailedCases == 0;
    }

    public string DefinitionDigest { get; }
    public string FixtureDigest { get; }
    public string EngineVersion { get; }
    public string Scope { get; }
    public string ClaimBoundary { get; }
    public int TotalCases { get; }
    public int PassedCases { get; }
    public int FailedCases { get; }
    public int ExpectedRefusalCases { get; }
    public bool Passed { get; }
    public IReadOnlyList<DefinitionFixtureCaseResult> Results { get; }
}

/// <summary>
/// Executes bounded data-only synthetic fixture suites against an admitted definition using the
/// standard offline preparation and import engines. Never executes external tools or claims target acceptance.
/// </summary>
public static class DefinitionFixtureRunner
{
    public const string ConformanceScope = "synthetic-data-only-local-conformance";
    public const string DefaultClaimBoundary =
        "Exercises only the declared synthetic fixture cases against the local offline engine; grants no target runtime acceptance, security approval, or publication authority.";

    public static DefinitionFixtureRunReport Run(
        Definition definition,
        DefinitionFixtureDocument suite,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(suite);
        cancellationToken.ThrowIfCancellationRequested();

        var results = new List<DefinitionFixtureCaseResult>(suite.Cases.Count);
        foreach (DefinitionFixtureCase fixtureCase in suite.Cases)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DefinitionFixtureCaseResult result = fixtureCase.Kind == DefinitionFixtureCaseKind.Prepare
                ? RunPrepareCase(definition, fixtureCase, cancellationToken)
                : RunImportCase(definition, fixtureCase, cancellationToken);
            results.Add(result);
        }

        return new DefinitionFixtureRunReport(definition, suite, results.AsReadOnly());
    }

    private static DefinitionFixtureCaseResult RunPrepareCase(
        Definition definition,
        DefinitionFixtureCase fixtureCase,
        CancellationToken cancellationToken)
    {
        DefinitionFixtureExpectation expect = fixtureCase.Expect;
        bool expectsRefusal = expect.Refusal is not null;

        try
        {
            if (fixtureCase.Draft)
            {
                using DefinitionDraftBundleResult draft = fixtureCase.ArtifactId is { } draftId
                    ? DefinitionDraftArtifactComposer.ComposeBundle(definition.Preparation, [draftId], fixtureCase.Answers!, cancellationToken)
                    : DefinitionDraftArtifactComposer.ComposeActiveBundle(definition.Preparation, fixtureCase.Answers!, cancellationToken);
                return VerifyPreparation(fixtureCase, draft.Succeeded, draft.Diagnostics, draft.Artifacts, draft.Completions);
            }

            using DefinitionBundleResult bundle = fixtureCase.ArtifactId is { } selectedId
                ? DefinitionBundleComposer.Compose(definition.Preparation, [selectedId], fixtureCase.Answers!, cancellationToken)
                : DefinitionBundleComposer.ComposeActive(definition.Preparation, fixtureCase.Answers!, cancellationToken);
            return VerifyPreparation(fixtureCase, bundle.Succeeded, bundle.Diagnostics, bundle.Artifacts, []);
        }
        catch (DefinitionException exception)
        {
            string[] observedCodes = [exception.Code];
            if (expectsRefusal && string.Equals(a: expect.Refusal, b: exception.Code, StringComparison.Ordinal)
                && expect.Ready != true
                && MatchesDiagnostics(expectedCodes: expect.DiagnosticCodes, observedCodes: observedCodes))
            {
                return CaseResult(caseId: fixtureCase.Id, kind: "prepare", expectsRefusal: true, null, observedCodes: observedCodes, observedArtifacts: []);
            }

            return CaseResult(caseId: fixtureCase.Id, kind: "prepare", expectsRefusal,
                expectsRefusal ? "refusal-mismatch" : exception.Code, observedCodes: observedCodes, observedArtifacts: Array.Empty<string>());
        }
    }

    private static DefinitionFixtureCaseResult VerifyPreparation(
        DefinitionFixtureCase fixtureCase,
        bool succeeded,
        IReadOnlyList<DefinitionDiagnostic> diagnostics,
        IReadOnlyList<DefinitionArtifact> artifacts,
        IReadOnlyList<DefinitionDraftCompletion> completions)
    {
        IReadOnlyList<string> observedCodes = DistinctCodes(diagnostics);
        string[] observedIds = artifacts.Select(static item => item.ArtifactId).ToArray();
        string? refusal = succeeded ? null : ResolvePrepareRefusal(diagnostics);

        string? failure = VerifyReadiness(fixtureCase, succeeded, refusal, observedCodes)
            ?? VerifyArtifacts(fixtureCase.Expect.Artifacts, artifacts, completions);
        return CaseResult(caseId: fixtureCase.Id, kind: "prepare", fixtureCase.Expect.Refusal is not null,
            failure, observedCodes: observedCodes, observedArtifacts: observedIds);
    }

    private static string? VerifyReadiness(
        DefinitionFixtureCase fixtureCase, bool succeeded, string? refusal, IReadOnlyList<string> observedCodes)
    {
        DefinitionFixtureExpectation expect = fixtureCase.Expect;
        if (expect.Ready is { } expectedReady && succeeded != expectedReady)
            return "readiness-mismatch";

        if (expect.Refusal is { } expectedRefusal)
        {
            if (!MatchesRefusal(expectedRefusal: expectedRefusal, observedRefusal: refusal, observedCodes))
                return "refusal-mismatch";
        }
        else if (!fixtureCase.Draft && refusal is not null && expect.Ready != false && expect.DiagnosticCodes.Count == 0)
        {
            return refusal;
        }

        return MatchesDiagnostics(expectedCodes: expect.DiagnosticCodes, observedCodes: observedCodes)
            ? null : "diagnostic-mismatch";
    }

    private static DefinitionFixtureCaseResult RunImportCase(
        Definition definition,
        DefinitionFixtureCase fixtureCase,
        CancellationToken cancellationToken)
    {
        DefinitionFixtureExpectation expect = fixtureCase.Expect;
        bool expectsRefusal = expect.Refusal is not null;

        using DefinitionImportAssessment<DefinitionImportReport> assessment = DefinitionImport.Inspect(
            definition,
            fixtureCase.ArtifactId!,
            fixtureCase.ImportBytes!.Value,
            fixtureCase.ContextAnswers,
            cancellationToken);

        DefinitionImportReport report = assessment.Report;
        IReadOnlyList<string> observedCodes = DistinctCodes(report);
        string[] observedArtifacts = [fixtureCase.ArtifactId!];

        if (expect.ImportCompatibility is { } expectedCompat && report.Compatibility != expectedCompat)
            return CaseResult(caseId: fixtureCase.Id, kind: "import", expectsRefusal, "import-compatibility-mismatch", observedCodes: observedCodes, observedArtifacts: observedArtifacts);

        if (expect.ImportReady is { } expectedImportReady && report.AutofillEligible != expectedImportReady)
            return CaseResult(caseId: fixtureCase.Id, kind: "import", expectsRefusal, "readiness-mismatch", observedCodes: observedCodes, observedArtifacts: observedArtifacts);

        if (expectsRefusal && (report.Compatibility == DefinitionImportCompatibility.Compatible ||
            !string.Equals(a: expect.Refusal, b: report.Code, StringComparison.Ordinal)))
            return CaseResult(caseId: fixtureCase.Id, kind: "import", expectsRefusal: true, "refusal-mismatch", observedCodes: observedCodes, observedArtifacts: observedArtifacts);

        if (!MatchesDiagnostics(expectedCodes: expect.DiagnosticCodes, observedCodes: observedCodes))
            return CaseResult(caseId: fixtureCase.Id, kind: "import", expectsRefusal, "diagnostic-mismatch", observedCodes: observedCodes, observedArtifacts: observedArtifacts);

        return CaseResult(caseId: fixtureCase.Id, kind: "import", expectsRefusal, null, observedCodes: observedCodes, observedArtifacts: observedArtifacts);
    }

    private static ReadOnlyCollection<string> DistinctCodes(DefinitionImportReport report)
    {
        var observedCodesList = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(report.Code) && seen.Add(report.Code))
            observedCodesList.Add(report.Code);
        foreach (DefinitionImportFinding finding in report.Findings)
            if (seen.Add(finding.Code))
                observedCodesList.Add(finding.Code);
        return observedCodesList.AsReadOnly();
    }

    private static string? VerifyArtifacts(
        IReadOnlyList<DefinitionFixtureArtifactExpectation> expected,
        IReadOnlyList<DefinitionArtifact> actual,
        IReadOnlyList<DefinitionDraftCompletion> completions)
    {
        if (expected.Count == 0) return null;
        var actualMap = new Dictionary<string, DefinitionArtifact>(StringComparer.Ordinal);
        foreach (DefinitionArtifact artifact in actual)
            actualMap[artifact.ArtifactId] = artifact;

        var deferredArtifactIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (DefinitionDraftCompletion completion in completions)
            deferredArtifactIds.Add(completion.ArtifactId);

        foreach (DefinitionFixtureArtifactExpectation expectation in expected)
        {
            if (!actualMap.TryGetValue(expectation.Id, out DefinitionArtifact? artifact))
                return "artifact-missing";
            string? mismatch = VerifyArtifact(expectation, artifact, deferredArtifactIds.Contains(artifact.ArtifactId));
            if (mismatch is not null) return mismatch;
        }

        return null;
    }

    private static string? VerifyArtifact(
        DefinitionFixtureArtifactExpectation expectation, DefinitionArtifact artifact, bool isDeferred)
    {
        if (expectation.FileName is not null && !string.Equals(a: artifact.FileName, b: expectation.FileName, StringComparison.Ordinal))
            return "artifact-filename-mismatch";
        if (expectation.Deferred is { } expectedDeferred && isDeferred != expectedDeferred)
            return "artifact-deferred-mismatch";
        if (expectation.ExpectedSha256 is not null
            && !string.Equals(a: artifact.Digest.Value, b: expectation.ExpectedSha256, StringComparison.Ordinal))
            return "artifact-digest-mismatch";
        if (!expectation.MatchesBytes(artifact.Bytes.Span))
            return "artifact-content-mismatch";
        return null;
    }

    private static string ResolvePrepareRefusal(IReadOnlyList<DefinitionDiagnostic> diagnostics) =>
        diagnostics.Count > 0 ? "validation-failed" : "preparation-failed";

    private static bool MatchesRefusal(string expectedRefusal, string? observedRefusal, IReadOnlyList<string> observedCodes) =>
        string.Equals(a: expectedRefusal, b: observedRefusal, StringComparison.Ordinal)
        || observedCodes.Contains(expectedRefusal, StringComparer.Ordinal);

    private static bool MatchesDiagnostics(IReadOnlyList<string> expectedCodes, IReadOnlyList<string> observedCodes)
    {
        foreach (string expected in expectedCodes)
            if (!observedCodes.Contains(expected, StringComparer.Ordinal))
                return false;
        return true;
    }

    private static IReadOnlyList<string> DistinctCodes(IReadOnlyList<DefinitionDiagnostic> diagnostics)
    {
        if (diagnostics.Count == 0) return Array.Empty<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<string>(diagnostics.Count);
        foreach (DefinitionDiagnostic diagnostic in diagnostics)
            if (seen.Add(diagnostic.Code))
                ordered.Add(diagnostic.Code);
        return ordered.AsReadOnly();
    }

    private static DefinitionFixtureCaseResult CaseResult(
        string caseId,
        string kind,
        bool expectsRefusal,
        string? failureCode,
        IReadOnlyList<string> observedCodes,
        IReadOnlyList<string> observedArtifacts) =>
        new()
        {
            CaseId = caseId,
            Kind = kind,
            ExpectedRefusal = expectsRefusal,
            FailureCode = failureCode,
            ObservedDiagnosticCodes = observedCodes,
            ObservedArtifactIds = observedArtifacts
        };
}
