using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;
using static Configurator.BrowserQualification.CompoundRootBenchmarks;

namespace Configurator.BrowserQualification;

internal static class BenchmarkExecution
{
    /// <summary>
    /// Executes Chromium CDP 1x and 4x trusted-input cohorts across all 9 mandatory core journeys
    /// plus any available extended compound-root/compact fixtures, and optionally captures <c>QF01</c> preparation timings.
    /// </summary>
    internal static async Task<(string InteractionJson, string Qf01Json, bool Qf01Passed)> RunAsync(
        Uri baseUrl,
        string? fixturesDirectory,
        string fixtureDigest,
        string payloadDigest,
        string hostDigest,
        bool includeExtended)
    {
        if (!QualificationReceiptWriter.IsHex(fixtureDigest, 64)
            || !QualificationReceiptWriter.IsHex(payloadDigest, 64)
            || !QualificationReceiptWriter.IsHex(hostDigest, 64))
        {
            throw new ArgumentException("Benchmark identity digests must be 64-character lowercase hexadecimal.");
        }

        string baseOrigin = baseUrl.GetLeftPart(UriPartial.Authority);
        byte[] standardDefinition = QualificationFixtures.BuildStandardDefinitionBytes();

        using IPlaywright playwright = await Playwright.CreateAsync().ConfigureAwait(continueOnCapturedContext: false);
        IBrowser browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true
        }).ConfigureAwait(continueOnCapturedContext: false);
        await using var browserLifetime = browser.ConfigureAwait(continueOnCapturedContext: false);

        var cohorts = new JsonArray();
        var qf01Measurements = new JsonArray();
        bool qf01Passed = includeExtended;

        // Run all 9 mandatory core journeys on a clean Chromium context with CDP CPU throttling.
        await QualificationChecks.InContextAsync(browser, async coreContext =>
        {
            IPage page = await coreContext.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
            ICDPSession cdp = await coreContext.NewCDPSessionAsync(page).ConfigureAwait(continueOnCapturedContext: false);

            await WorkspaceActions.OpenSyntheticWorkspaceAsync(page, baseOrigin, standardDefinition).ConfigureAwait(continueOnCapturedContext: false);
            await page.EvaluateAsync(MeasurementBootstrapScript).ConfigureAwait(continueOnCapturedContext: false);

            foreach (int rate in CpuRates)
            {
                await SetCpuThrottleAsync(cdp, rate).ConfigureAwait(continueOnCapturedContext: false);
                foreach (string journey in CoreJourneys)
                {
                    (JsonObject forward, JsonObject reverse) = await MeasureCoreJourneyPairAsync(page, journey, rate).ConfigureAwait(continueOnCapturedContext: false);
                    cohorts.Add(forward);
                    cohorts.Add(reverse);
                    Console.WriteLine($"INTERACTIVE_COHORT journey={journey} rate={rate}x directions=forward,reverse samples={RequiredSamplesPerCohort}");
                }
            }

            await SetCpuThrottleAsync(cdp, 1).ConfigureAwait(continueOnCapturedContext: false);
        }).ConfigureAwait(continueOnCapturedContext: false);

        // Run extended compound-root and compact journeys if requested and fixtures exist.
        if (includeExtended && !Directory.Exists(fixturesDirectory))
            throw new InvalidOperationException("Extended benchmark fixtures are unavailable.");
        if (includeExtended && !string.IsNullOrWhiteSpace(fixturesDirectory) && Directory.Exists(fixturesDirectory))
        {
            foreach (string journey in ExtendedCompoundJourneys)
            {
                string definitionPath = Path.Combine(path1: fixturesDirectory, path2: journey, path3: "definition.json");
                if (!File.Exists(definitionPath)) throw new InvalidOperationException("Extended benchmark fixture is missing.");
                byte[] definitionBytes = await File.ReadAllBytesAsync(definitionPath).ConfigureAwait(continueOnCapturedContext: false);

                await QualificationChecks.InContextAsync(browser, async context =>
                {
                    IPage page = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
                    ICDPSession cdp = await context.NewCDPSessionAsync(page).ConfigureAwait(continueOnCapturedContext: false);

                    await WorkspaceActions.OpenSyntheticWorkspaceAsync(page, baseOrigin, definitionBytes, journey + ".json").ConfigureAwait(continueOnCapturedContext: false);
                    await page.EvaluateAsync(MeasurementBootstrapScript).ConfigureAwait(continueOnCapturedContext: false);

                    foreach (int rate in CpuRates)
                    {
                        await SetCpuThrottleAsync(cdp, rate).ConfigureAwait(continueOnCapturedContext: false);
                        (JsonObject forward, JsonObject reverse) = await MeasureExtendedJourneyPairAsync(page, journey, rate).ConfigureAwait(continueOnCapturedContext: false);
                        cohorts.Add(forward);
                        cohorts.Add(reverse);
                        Console.WriteLine($"INTERACTIVE_COHORT journey={journey} rate={rate}x directions=forward,reverse samples={RequiredSamplesPerCohort}");
                    }

                    // Capture QF01 near-limit preparation latency when a valid expected artifact is available for autofill.
                    string expectedArtifactPath = Path.Combine(path1: fixturesDirectory, path2: journey, path3: "expected-diagnostic-00.json");
                    if (journey != "compact-600" && File.Exists(expectedArtifactPath))
                    {
                        await SetCpuThrottleAsync(cdp, 1).ConfigureAwait(continueOnCapturedContext: false);
                        byte[] artifactBytes = await File.ReadAllBytesAsync(expectedArtifactPath).ConfigureAwait(continueOnCapturedContext: false);
                        bool autofilled = await TryAutofillFixtureAnswersAsync(page, artifactBytes).ConfigureAwait(continueOnCapturedContext: false);
                        if (autofilled)
                        {
                            foreach (int rate in CpuRates)
                            {
                                await SetCpuThrottleAsync(cdp, rate).ConfigureAwait(continueOnCapturedContext: false);
                                (JsonObject qf01Row, bool rowPassed) = await MeasureQf01PreparationAsync(page, journey, rate).ConfigureAwait(continueOnCapturedContext: false);
                                qf01Measurements.Add(qf01Row);
                                qf01Passed &= rowPassed;
                            }
                        }
                    }

                    await SetCpuThrottleAsync(cdp, 1).ConfigureAwait(continueOnCapturedContext: false);
                }).ConfigureAwait(continueOnCapturedContext: false);
            }
        }

        qf01Passed &= qf01Measurements.Count == 8;
        var interactionRoot = new JsonObject
        {
            ["format"] = InteractionFormat,
            ["synthetic"] = true,
            ["fixture"] = fixtureDigest,
            ["payload"] = payloadDigest,
            ["host"] = hostDigest,
            ["status"] = "complete",
            ["cohorts"] = cohorts
        };

        var qf01Root = new JsonObject
        {
            ["format"] = Qf01Format,
            ["recordedAt"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            ["budget1xMs"] = Qf01Budget1xMs,
            ["budget4xMs"] = Qf01Budget4xMs,
            ["passed"] = qf01Passed,
            ["measurements"] = qf01Measurements
        };

        var jsonOptions = new JsonSerializerOptions { WriteIndented = true };
        return (interactionRoot.ToJsonString(jsonOptions) + "\n", qf01Root.ToJsonString(jsonOptions) + "\n", qf01Passed);
    }
}
