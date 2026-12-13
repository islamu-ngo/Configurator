using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Playwright;
using static Configurator.BrowserQualification.HostingChecks;
using static Configurator.BrowserQualification.IntakeChecks;
using static Configurator.BrowserQualification.KeyboardChecks;
using static Configurator.BrowserQualification.QualificationFixtures;
using static Configurator.BrowserQualification.WorkspaceActions;
using static Configurator.BrowserQualification.WorkspaceChecks;

namespace Configurator.BrowserQualification;

/// <summary>
/// Executes the 16 canonical published-browser qualification checks (<c>Q01</c> through <c>Q16</c>)
/// against a live static host using deterministic Playwright DOM/network waits (zero timing sleeps).
/// </summary>
internal static class QualificationChecks
{
    private const float ActionTimeoutMs = 30_000f;

    internal static async Task<int> RunStandaloneEnvSchemaAsync(Uri address)
    {
        string origin = address.GetLeftPart(UriPartial.Authority);
        using IPlaywright playwright = await Playwright.CreateAsync().ConfigureAwait(continueOnCapturedContext: false);
        IBrowser browser = await playwright.Chromium.LaunchAsync(new()
        {
            Headless = true,
            Args = ["--disable-background-networking", "--no-proxy-server",
                "--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1"]
        }).ConfigureAwait(continueOnCapturedContext: false);
        await using var browserLifetime = browser.ConfigureAwait(continueOnCapturedContext: false);
        IAPIRequestContext api = await playwright.APIRequest.NewContextAsync().ConfigureAwait(continueOnCapturedContext: false);
        await using var apiLifetime = api.ConfigureAwait(continueOnCapturedContext: false);
        IAPIResponse manifest = await api.GetAsync(origin + "/service-worker-assets.js", new() { MaxRedirects = 0 }).ConfigureAwait(continueOnCapturedContext: false);
        Require(manifest.Ok, "standalone-package-manifest-unavailable");
        string hash = Convert.ToHexStringLower(SHA256.HashData(await manifest.BodyAsync().ConfigureAwait(continueOnCapturedContext: false)));
        Console.WriteLine($"STANDALONE_PACKAGE manifestSha256={hash} chromium={browser.Version}");

        var checks = new (string Name, Func<Task> Run)[]
        {
            ("StandaloneEnvSchemaLocalCustody.en", () => InContextAsync(browser, context => CheckStandaloneKeyboardAsync(context, origin: origin, locale: "en"))),
            ("StandaloneEnvSchemaLocalCustody.ar", () => InContextAsync(browser, context => CheckStandaloneKeyboardAsync(context, origin: origin, locale: "ar"))),
            ("StandaloneEnvSchemaNativeBuildRemedy", () => InContextAsync(browser, context => CheckStandaloneNativeRemedyAsync(context, origin)))
        };
        int failures = 0;
        foreach (var (name, run) in checks)
        {
            try
            {
                await run().ConfigureAwait(continueOnCapturedContext: false);
                Console.WriteLine($"STANDALONE_CHECK name={name} status=passed");
            }
            catch (Exception exception) when (exception is PlaywrightException or TimeoutException or QualificationFailureException or IOException)
            {
                failures++;
                string code = exception is QualificationFailureException failure ? failure.DiagnosticCode : exception.GetType().Name;
                Console.WriteLine($"STANDALONE_CHECK name={name} status=failed code={code}");
            }
        }
        await Console.Out.WriteLineAsync("STANDALONE_SCOPE osFileChooser=unexecuted assistiveTechnology=unexecuted")
            .ConfigureAwait(continueOnCapturedContext: false);
        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// Launches each requested engine and runs <c>Q01–Q16</c> in isolated contexts without skipping failures.
    /// </summary>
    internal static async Task<QualificationReport> RunAllEnginesAsync(
        Uri baseUrl,
        IReadOnlyList<string> engines,
        int minimumExpectedChecks)
    {
        using IPlaywright playwright = await Playwright.CreateAsync().ConfigureAwait(continueOnCapturedContext: false);
        var engineSummaries = new List<EngineRunSummary>(engines.Count);

        foreach (string engineName in engines)
        {
            IBrowserType? browserType = ResolveBrowserType(playwright, engineName);
            if (browserType is null)
            {
                engineSummaries.Add(EngineRunSummary.LaunchFailed(engine: engineName, code: "engine-unsupported"));
                continue;
            }

            IBrowser? browser = null;
            try
            {
                browser = await browserType.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true }).ConfigureAwait(continueOnCapturedContext: false);
            }
            catch (PlaywrightException)
            {
                engineSummaries.Add(EngineRunSummary.LaunchFailed(engine: engineName, code: "engine-launch-failed"));
                continue;
            }

            try
            {
                string version = browser.Version;
                List<CheckOutcome> outcomes = await RunEngineSuiteAsync(playwright, browser, engineName, baseUrl).ConfigureAwait(continueOnCapturedContext: false);
                engineSummaries.Add(new EngineRunSummary
                {
                    Engine = engineName,
                    Launched = true,
                    EngineVersion = version,
                    Checks = outcomes
                });
            }
            finally
            {
                await browser.DisposeAsync().ConfigureAwait(continueOnCapturedContext: false);
            }
        }

        string recordedAt = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        var tentative = new QualificationReport
        {
            Format = QualificationReceiptWriter.ReportFormat,
            BaseUrl = baseUrl.GetLeftPart(UriPartial.Authority),
            RecordedAt = recordedAt,
            MinimumExpectedChecks = minimumExpectedChecks,
            RequestedEngines = engines,
            Passed = false,
            Engines = engineSummaries
        };

        (bool passed, _) = QualificationContract.ValidateRunGate(tentative, minimumExpectedChecks, engines);
        return tentative with { Passed = passed };
    }

    private static IBrowserType? ResolveBrowserType(IPlaywright playwright, string engineName) =>
        engineName switch
        {
            "chromium" => playwright.Chromium,
            "firefox" => playwright.Firefox,
            "webkit" => playwright.Webkit,
            _ => null
        };

    private static async Task<List<CheckOutcome>> RunEngineSuiteAsync(
        IPlaywright playwright,
        IBrowser browser,
        string engineName,
        Uri baseUrl)
    {
        string baseOrigin = baseUrl.GetLeftPart(UriPartial.Authority);
        byte[] standardDefinition = BuildStandardDefinitionBytes();
        byte[] importConflictDefinition = BuildImportConflictDefinitionBytes();
        byte[] scaleDefinition = BuildScaleDefinitionBytes(120);

        var checks = new (string Id, string Locale, Func<Task> Action)[]
        {
            ("Q01-boot-and-package", "en", () => InContextAsync(browser, context => CheckBootAndPackageAsync(context, baseOrigin))),
            ("Q02-definition-admission", "en", () => InContextAsync(browser, context => CheckDefinitionAdmissionAsync(context, baseOrigin, standardDefinition))),
            ("Q03-typed-presence-omission", "en", () => InContextAsync(browser, context => CheckTypedPresenceAndOmissionAsync(context, baseOrigin, standardDefinition))),
            ("Q04-secret-consent-and-hosted-custody", "en", () => InContextAsync(browser, context => CheckSecretConsentAndHostedCustodyAsync(context, baseOrigin, standardDefinition))),
            ("Q05-complete-and-draft-outputs", "en", () => InContextAsync(browser, context => CheckCompleteAndDraftOutputsAsync(context, baseOrigin, standardDefinition))),
            ("Q06-nested-import-conflicts", "en", () => InContextAsync(browser, context => CheckNestedImportConflictsAsync(context, baseOrigin, importConflictDefinition))),
            ("Q07-deliberate-reveal-copy-download", "en", () => InContextAsync(browser, context => CheckDeliberateRevealCopyDownloadAsync(context, baseOrigin, standardDefinition))),
            ("Q08-invalid-edit-fencing", "en", () => InContextAsync(browser, context => CheckInvalidEditFencingAsync(context, baseOrigin, standardDefinition))),
            ("Q09-settings-and-explore-reloads", "en", () => InContextAsync(browser, context => CheckSettingsAndExploreReloadsAsync(playwright, context, baseOrigin))),
            ("Q10-offline-retry-delete-and-capacity", "en", () => InContextAsync(browser, context => CheckOfflineRetryDeleteCapacityAsync(context, baseOrigin, standardDefinition))),
            ("Q11-custody-sink-canary-checks", "en", () => InContextAsync(browser, context => CheckCustodySinkCanariesAsync(context, baseOrigin, standardDefinition))),
            ("Q12-two-tab-update-safety", "en", () => InContextAsync(browser, context => CheckTwoTabUpdateSafetyAsync(context, baseOrigin, standardDefinition))),
            ("Q13-keyboard-focus-rtl-and-mobile-reflow", "en", () => InMobileContextsAsync(browser, (mobile, stepper) => CheckKeyboardRtlAndMobileReflowAsync(mobileContext: mobile, stepperContext: stepper, baseOrigin, definitionBytes: standardDefinition, multiSectionDefinitionBytes: scaleDefinition))),
            ("Q14-wave2-contrast-and-focus-rings", "en", () => InContextAsync(browser, context => CheckWave2ContrastAndFocusRingsAsync(context, baseOrigin, standardDefinition))),
            ("Q15-scale-definition-admission-and-discovery", "en", () => InContextAsync(browser, context => CheckScaleDefinitionAdmissionAsync(context, baseOrigin, scaleDefinition))),
            ("Q16-host-healthz-headers-and-method-policy", "en", () => CheckHostHealthzHeadersAndMethodsAsync(playwright, baseOrigin))
        };

        var outcomes = new List<CheckOutcome>(checks.Length);
        foreach ((string id, string locale, Func<Task> action) in checks)
        {
            var stopwatch = Stopwatch.StartNew();
            try
            {
                await action().ConfigureAwait(continueOnCapturedContext: false);
                stopwatch.Stop();
                outcomes.Add(new CheckOutcome
                {
                    CheckId = id,
                    Engine = engineName,
                    Locale = locale,
                    Passed = true,
                    DurationMs = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 2),
                    DiagnosticCode = null
                });
                Console.WriteLine($"QUALIFICATION_CHECK engine={engineName} check={id} status=passed durationMs={stopwatch.Elapsed.TotalMilliseconds:F1}");
            }
            catch (Exception exception) when (exception is PlaywrightException or TimeoutException or InvalidOperationException or JsonException or FormatException)
            {
                stopwatch.Stop();
                string code = exception is QualificationFailureException failure
                    ? failure.DiagnosticCode
                    : exception.GetType().Name;
                outcomes.Add(new CheckOutcome
                {
                    CheckId = id,
                    Engine = engineName,
                    Locale = locale,
                    Passed = false,
                    DurationMs = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 2),
                    DiagnosticCode = code
                });
                Console.WriteLine($"QUALIFICATION_CHECK engine={engineName} check={id} status=failed code={code} durationMs={stopwatch.Elapsed.TotalMilliseconds:F1}");
            }
        }

        return outcomes;
    }

    private static async Task<IBrowserContext> CreateContextAsync(IBrowser browser, int width = 1280, int height = 840)
    {
        IBrowserContext context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            IgnoreHTTPSErrors = true,
            AcceptDownloads = true,
            ViewportSize = new ViewportSize { Width = width, Height = height }
        }).ConfigureAwait(continueOnCapturedContext: false);
        context.SetDefaultTimeout(ActionTimeoutMs);
        context.SetDefaultNavigationTimeout(ActionTimeoutMs);
        return context;
    }

    internal static async Task InContextAsync(IBrowser browser, Func<IBrowserContext, Task> scenario)
    {
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var lifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        await scenario(context).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task InMobileContextsAsync(IBrowser browser, Func<IBrowserContext, IBrowserContext, Task> scenario)
    {
        IBrowserContext mobile = await CreateContextAsync(browser, width: 390, height: 844).ConfigureAwait(continueOnCapturedContext: false);
        await using var mobileLifetime = mobile.ConfigureAwait(continueOnCapturedContext: false);
        IBrowserContext stepper = await CreateContextAsync(browser, width: 390, height: 844).ConfigureAwait(continueOnCapturedContext: false);
        await using var stepperLifetime = stepper.ConfigureAwait(continueOnCapturedContext: false);
        await scenario(arg1: mobile, arg2: stepper).ConfigureAwait(continueOnCapturedContext: false);
    }
}
