using System.Text.Json.Nodes;

namespace Configurator.BrowserQualification;

internal static class QualificationSelfTest
{
    private const string SyntheticDigestA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string SyntheticDigestB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string SyntheticCommit = "1111111111111111111111111111111111111111";

    internal static int Run()
    {
        int failures = 0;

        void AssertCase(string name, bool condition)
        {
            Console.WriteLine($"SELF_TEST case={name} passed={condition}");
            if (!condition) failures++;
        }

        // 1. Complete 16-check multi-engine report passes run gate and receipt validation.
        QualificationReport completeReport = BuildSyntheticReport(engines: QualificationContract.DefaultEngines, checkIds: QualificationContract.RequiredCheckIds, allPassed: true);
        (bool gatePassed, string? gateError) = QualificationContract.ValidateRunGate(completeReport, 16, QualificationContract.DefaultEngines);
        AssertCase("complete-16-checks-three-engines-passes", gatePassed && gateError is null);

        var identity = new ReceiptIdentity
        {
            ProductSourceInputsDigest = SyntheticDigestA,
            BuildRecipeDigest = SyntheticDigestA,
            PayloadDigest = SyntheticDigestA,
            Commit = SyntheticCommit,
            DirtyInputsDigest = null,
            HostDigest = SyntheticDigestA,
            TestRunnerRid = "linux-x64"
        };
        string validReceipt = QualificationReceiptWriter.BuildSupportReceiptJson(completeReport, identity);
        AssertCase("valid-support-receipt-passes",
            QualificationReceiptWriter.ValidateReceiptContract(json: validReceipt, expectedSource: SyntheticDigestA, expectedBuild: SyntheticDigestA, expectedPayload: SyntheticDigestA));
        AssertCase("skipped-interaction-and-human-checks-remain-unexecuted",
            JsonNode.Parse(validReceipt)!["records"]!.AsArray()
                .Where(row => row!["scenario"]!.GetValue<string>() is "interactive-response" or "assistive-technology")
                .Count(row => row!["status"]!.GetValue<string>() == "unexecuted") == 4);
        AssertCase("scalar-editing-does-not-qualify-collection-editing",
            JsonNode.Parse(validReceipt)!["records"]!.AsArray()
                .Where(row => row!["scenario"]!.GetValue<string>() is "root-map" or "root-variant")
                .Count(row => row!["status"]!.GetValue<string>() == "unexecuted") == 4);
        var syntheticRun = completeReport with
        {
            Engines = completeReport.Engines.Select(engine => engine with { EngineVersion = "0.0.1-synthetic" }).ToArray()
        };
        AssertCase("synthetic-engine-cannot-qualify",
            !QualificationContract.ValidateRunGate(syntheticRun, 16, QualificationContract.DefaultEngines).Passed);

        // 2. Fewer than 16 checks must fail closed.
        QualificationReport fifteenChecks = BuildSyntheticReport(
            engines: QualificationContract.DefaultEngines,
            checkIds: QualificationContract.RequiredCheckIds.Take(15).ToArray(),
            allPassed: true);
        (bool fifteenPassed, string? fifteenError) = QualificationContract.ValidateRunGate(fifteenChecks, 16, QualificationContract.DefaultEngines);
        AssertCase("missing-check-id-fails-closed", !fifteenPassed && fifteenError == "insufficient-checks");

        // 3. Skipped / missing engine must fail closed.
        QualificationReport skippedEngine = BuildSyntheticReport(engines: ["chromium", "firefox"], checkIds: QualificationContract.RequiredCheckIds, allPassed: true);
        (bool skippedPassed, string? skippedError) = QualificationContract.ValidateRunGate(skippedEngine, 16, QualificationContract.DefaultEngines);
        AssertCase("skipped-engine-fails-closed", !skippedPassed && skippedError == "engine-missing");
        AssertCase("narrowed-engine-request-cannot-qualify",
            !QualificationContract.ValidateRunGate(skippedEngine, 16, skippedEngine.RequestedEngines).Passed);
        var mixedEngine = completeReport.Engines[0] with
        {
            Checks = completeReport.Engines[0].Checks.Select(check => check with { Engine = "firefox" }).ToArray()
        };
        AssertCase("contradictory-engine-observations-rejected",
            !QualificationContract.ValidateRunGate(completeReport with
            {
                Engines = [mixedEngine, .. completeReport.Engines.Skip(1)]
            }, 16, QualificationContract.DefaultEngines).Passed);

        // 4. Unlaunched engine must fail closed.
        QualificationReport failedLaunch = completeReport with
        {
            Engines =
            [
                completeReport.Engines[0],
                completeReport.Engines[1],
                EngineRunSummary.LaunchFailed(engine: "webkit", code: "engine-launch-failed")
            ]
        };
        (bool failedLaunchPassed, string? failedLaunchError) = QualificationContract.ValidateRunGate(failedLaunch, 16, QualificationContract.DefaultEngines);
        AssertCase("unlaunched-engine-fails-closed", !failedLaunchPassed && failedLaunchError == "engine-launch-failed");

        // 5. Digest mismatch on support receipt must fail closed.
        AssertCase("receipt-payload-digest-mismatch-fails-closed",
            !QualificationReceiptWriter.ValidateReceiptContract(json: validReceipt, expectedSource: SyntheticDigestA, expectedBuild: SyntheticDigestA, expectedPayload: SyntheticDigestB));
        JsonObject conflictingHost = JsonNode.Parse(validReceipt)!.AsObject();
        conflictingHost["records"]![0]!["hostDigest"] = SyntheticDigestB;
        AssertCase("receipt-contradictory-host-digest-fails-closed",
            !QualificationReceiptWriter.ValidateReceiptContract(json: conflictingHost.ToJsonString(), expectedSource: SyntheticDigestA, expectedBuild: SyntheticDigestA, expectedPayload: SyntheticDigestA));

        // 6. Malformed receipt JSON and false AT claim must fail closed.
        AssertCase("malformed-receipt-fails-closed",
            !QualificationReceiptWriter.ValidateReceiptContract(json: "{not-json", expectedSource: SyntheticDigestA, expectedBuild: SyntheticDigestA, expectedPayload: SyntheticDigestA));
        JsonObject atMutated = JsonNode.Parse(validReceipt)!.AsObject();
        foreach (JsonNode? node in atMutated["records"]!.AsArray())
        {
            if (node?["scenario"]?.GetValue<string>() == "assistive-technology")
            {
                node["status"] = "passed";
                node["exitCode"] = 0;
                node["passedCount"] = 1;
                break;
            }
        }
        AssertCase("automated-assistive-tech-claim-fails-closed",
            !QualificationReceiptWriter.ValidateReceiptContract(json: atMutated.ToJsonString(), expectedSource: SyntheticDigestA, expectedBuild: SyntheticDigestA, expectedPayload: SyntheticDigestA));

        // 7. Synthetic 36-cohort x 46-sample interaction payload passes; < 36 cohorts, < 46 samples, untrusted, or unordered clocks fail closed.
        JsonObject validInteraction = BuildSyntheticInteractionPayload();
        static bool ValidateInteractionPayload(string input) => InteractionEvidence.Validate(
            System.Text.Encoding.UTF8.GetBytes(input), fixture: SyntheticDigestA, payload: SyntheticDigestA,
            host: SyntheticDigestA, TextWriter.Null) == 0;
        AssertCase("valid-36-cohort-46-sample-interaction-passes",
            ValidateInteractionPayload(validInteraction.ToJsonString()));

        JsonObject tooFewCohorts = validInteraction.DeepClone().AsObject();
        tooFewCohorts["cohorts"]!.AsArray().RemoveAt(0);
        AssertCase("under-36-cohorts-fails-closed",
            !ValidateInteractionPayload(tooFewCohorts.ToJsonString()));

        JsonObject tooFewSamples = validInteraction.DeepClone().AsObject();
        tooFewSamples["cohorts"]![0]!["samples"]!.AsArray().RemoveAt(45);
        AssertCase("under-46-samples-fails-closed",
            !ValidateInteractionPayload(tooFewSamples.ToJsonString()));
        JsonObject partialExtended = validInteraction.DeepClone().AsObject();
        JsonObject isolated = partialExtended["cohorts"]![0]!.DeepClone().AsObject();
        isolated["journey"] = "compact-600";
        partialExtended["cohorts"]!.AsArray().Add(isolated);
        AssertCase("missing-extended-directions-rates-rejected",
            !ValidateInteractionPayload(partialExtended.ToJsonString()));
        JsonObject missingWarmup = validInteraction.DeepClone().AsObject();
        missingWarmup["cohorts"]![0]!["samples"]![5]!["phase"] = "measured";
        AssertCase("warmup-replaced-with-measurement-rejected",
            !ValidateInteractionPayload(missingWarmup.ToJsonString()));

        JsonObject untrustedSample = validInteraction.DeepClone().AsObject();
        untrustedSample["cohorts"]![0]!["samples"]![6]!["trusted"] = false;
        AssertCase("untrusted-sample-fails-closed",
            !ValidateInteractionPayload(untrustedSample.ToJsonString()));

        JsonObject unorderedClocks = validInteraction.DeepClone().AsObject();
        unorderedClocks["cohorts"]![0]!["samples"]![6]!["feedbackMs"] = 5000;
        AssertCase("unordered-clocks-fails-closed",
            !ValidateInteractionPayload(unorderedClocks.ToJsonString()));

        Console.WriteLine($"BROWSER_QUALIFICATION_SELF_TEST failures={failures}");
        return failures == 0 ? 0 : 1;
    }

    private static QualificationReport BuildSyntheticReport(
        IReadOnlyList<string> engines,
        IReadOnlyList<string> checkIds,
        bool allPassed)
    {
        var summaries = new List<EngineRunSummary>(engines.Count);
        foreach (string engine in engines)
        {
            var checks = checkIds
                .Select(id => new CheckOutcome
                {
                    CheckId = id,
                    Engine = engine,
                    Locale = "en",
                    Passed = allPassed,
                    DurationMs = 12.5,
                    DiagnosticCode = allPassed ? null : "synthetic-failure"
                })
                .ToArray();
            summaries.Add(new EngineRunSummary
            {
                Engine = engine,
                Launched = true,
                EngineVersion = "1.2.3",
                Checks = checks
            });
        }

        return new QualificationReport
        {
            Format = QualificationReceiptWriter.ReportFormat,
            BaseUrl = "http://127.0.0.1:8080",
            RecordedAt = "2026-11-23T00:00:00Z",
            MinimumExpectedChecks = 16,
            RequestedEngines = engines,
            Passed = allPassed,
            Engines = summaries
        };
    }

    private static JsonObject BuildSyntheticInteractionPayload()
    {
        var cohorts = new JsonArray();
        foreach (string journey in CompoundRootBenchmarks.CoreJourneys)
            foreach (int rate in new[] { 1, 4 })
                foreach (string direction in new[] { "forward", "reverse" })
                {
                    var samples = new JsonArray();
                    for (int index = 0; index < CompoundRootBenchmarks.RequiredSamplesPerCohort; index++)
                    {
                        double baseMs = index * 1000.0;
                        samples.Add(new JsonObject
                        {
                            ["phase"] = index == 0 ? "first" : index <= 5 ? "warmup" : "measured",
                            ["index"] = index == 0 ? 1 : index <= 5 ? index : index - 5,
                            ["trusted"] = true,
                            ["status"] = "complete",
                            ["startMs"] = baseMs,
                            ["feedbackMs"] = baseMs + 10,
                            ["contentMs"] = baseMs + 20,
                            ["completionMs"] = baseMs + 30,
                            ["settledMs"] = baseMs + 40,
                            ["maximumTaskMs"] = 12
                        });
                    }

                    cohorts.Add(new JsonObject
                    {
                        ["journey"] = journey,
                        ["direction"] = direction,
                        ["rate"] = rate,
                        ["status"] = "complete",
                        ["warmups"] = 5,
                        ["contentBudgetMs"] = 100 * rate,
                        ["samples"] = samples
                    });
                }

        return new JsonObject
        {
            ["format"] = CompoundRootBenchmarks.InteractionFormat,
            ["synthetic"] = true,
            ["fixture"] = SyntheticDigestA,
            ["payload"] = SyntheticDigestA,
            ["host"] = SyntheticDigestA,
            ["status"] = "complete",
            ["cohorts"] = cohorts
        };
    }

}
