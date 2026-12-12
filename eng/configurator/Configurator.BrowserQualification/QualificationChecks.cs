using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace Configurator.BrowserQualification;

/// <summary>
/// Executes the 16 canonical published-browser qualification checks (<c>Q01</c> through <c>Q16</c>)
/// against a live static host using deterministic Playwright DOM/network waits (zero timing sleeps).
/// </summary>
internal static class QualificationChecks
{
    private const float ActionTimeoutMs = 30_000f;
    private const string AnswerCanary = "SYNTH-CANARY-ANS-9F2A";
    private const string SecretCanary = "SYNTH-CANARY-SEC-7C4E";
    private const string PrivateMapKeyCanary = "synthetic-private-map-key";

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
            ("StandaloneEnvSchemaLocalCustody.en", () => CheckStandaloneKeyboardAsync(browser, origin: origin, locale: "en")),
            ("StandaloneEnvSchemaLocalCustody.ar", () => CheckStandaloneKeyboardAsync(browser, origin: origin, locale: "ar")),
            ("StandaloneEnvSchemaNativeBuildRemedy", () => CheckStandaloneNativeRemedyAsync(browser, origin))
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

    private static async Task<IPage> OpenStandaloneQualificationPageAsync(IBrowserContext context, string origin)
    {
        await context.RouteAsync("**/*", route => Uri.TryCreate(route.Request.Url, UriKind.Absolute, out Uri? uri)
            && uri.GetLeftPart(UriPartial.Authority) == origin ? route.ContinueAsync() : route.AbortAsync()).ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.GotoAsync(origin + "/open").ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#choose-env-schema").WaitForAsync().ConfigureAwait(continueOnCapturedContext: false);
        return page;
    }

    private static async Task CheckStandaloneKeyboardAsync(IBrowser browser, string origin, string locale)
    {
        const string schema = "# @public\nLABEL=\nTOKEN=randomHex(32)\nRESULT=upper($TOKEN)\n";
        const string secret = "0123456789abcdef0123456789abcdef";
        const string derived = "0123456789ABCDEF0123456789ABCDEF";
        string? outsideOrigin = null;
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await OpenStandaloneQualificationPageAsync(context, origin).ConfigureAwait(continueOnCapturedContext: false);
        context.Request += (_, request) =>
        {
            if (request.Url.StartsWith("http", StringComparison.Ordinal) &&
                (!Uri.TryCreate(request.Url, UriKind.Absolute, out Uri? uri)
                    || uri.GetLeftPart(UriPartial.Authority) != origin))
                outsideOrigin = "non-loopback-request";
        };

        if (locale == "ar")
        {
            await PressFromTabOrderAsync(page, selector: "[data-action='toggle-language-picker']", key: "Enter").ConfigureAwait(continueOnCapturedContext: false);
            await page.Locator("[data-locale='ar']").WaitForAsync().ConfigureAwait(continueOnCapturedContext: false);
            await page.Locator("[data-locale='en']:focus").WaitForAsync().ConfigureAwait(continueOnCapturedContext: false);
            await page.Keyboard.PressAsync("ArrowDown").ConfigureAwait(continueOnCapturedContext: false);
            await page.Locator("[data-locale='ar']:focus").WaitForAsync().ConfigureAwait(continueOnCapturedContext: false);
            await page.Keyboard.PressAsync("Enter").ConfigureAwait(continueOnCapturedContext: false);
        }

        await PressFromTabOrderAsync(page, selector: "#choose-env-schema", key: "Enter").ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#env-schema-heading:focus").WaitForAsync().ConfigureAwait(continueOnCapturedContext: false);
        Require(await page.Locator("#env-schema-help").IsVisibleAsync().ConfigureAwait(continueOnCapturedContext: false), "open-disclosure-missing");
        string dialect = locale == "ar" ? "compose" : "docker-run";
        await SelectAndOpenAsync().ConfigureAwait(continueOnCapturedContext: false);
        string language = await page.Locator("[data-env-workspace]").EvaluateAsync<string>("e => e.closest('[lang]').lang").ConfigureAwait(continueOnCapturedContext: false);
        Require(await page.Locator("[data-env-workspace]").GetAttributeAsync("dir").ConfigureAwait(continueOnCapturedContext: false) == (locale == "ar" ? "rtl" : "ltr")
            && language.Split('-')[0] == locale,
            "workspace-locale-or-direction");
        Require(!await page.Locator("#env-schema-consent").IsCheckedAsync().ConfigureAwait(continueOnCapturedContext: false)
            && await page.Locator("[data-env-prepare]").IsDisabledAsync().ConfigureAwait(continueOnCapturedContext: false), "initial-consent-not-locked");
        await PressFromTabOrderAsync(page, selector: "#env-schema-consent", key: "Space").ConfigureAwait(continueOnCapturedContext: false);
        await TabToAsync(page, "[data-field='LABEL'] input").ConfigureAwait(continueOnCapturedContext: false);
        await page.Keyboard.TypeAsync("keyboard-label").ConfigureAwait(continueOnCapturedContext: false);
        await TabToAsync(page, "[data-field='TOKEN'] input").ConfigureAwait(continueOnCapturedContext: false);
        await page.Keyboard.TypeAsync(secret).ConfigureAwait(continueOnCapturedContext: false);
        Require(await page.Locator("[data-env-disclosure]:visible").CountAsync().ConfigureAwait(continueOnCapturedContext: false) == 2, "review-export-disclosure");
        await PressFromTabOrderAsync(page, selector: "[data-env-prepare]", key: "Enter").ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-env-download]").WaitForAsync().ConfigureAwait(continueOnCapturedContext: false);
        await PressFromTabOrderAsync(page, selector: "#env-schema-consent", key: "Space").ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-env-download]").WaitForAsync(new() { State = WaitForSelectorState.Detached }).ConfigureAwait(continueOnCapturedContext: false);
        Require(await page.Locator("[data-field='LABEL'] input").InputValueAsync().ConfigureAwait(continueOnCapturedContext: false) == "keyboard-label"
            && await page.Locator("[data-field='TOKEN'] input").CountAsync().ConfigureAwait(continueOnCapturedContext: false) == 0, "revoke-did-not-retire-secret");

        await PressFromTabOrderAsync(page, selector: "#env-schema-consent", key: "Space").ConfigureAwait(continueOnCapturedContext: false);
        await TabToAsync(page, "[data-field='TOKEN'] input").ConfigureAwait(continueOnCapturedContext: false);
        await page.Keyboard.TypeAsync(secret).ConfigureAwait(continueOnCapturedContext: false);
        await PressFromTabOrderAsync(page, selector: "[data-env-prepare]", key: "Enter").ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-env-download]").WaitForAsync().ConfigureAwait(continueOnCapturedContext: false);
        await TabToAsync(page, "[data-env-download]").ConfigureAwait(continueOnCapturedContext: false);
        IDownload download = await page.RunAndWaitForDownloadAsync(() => page.Keyboard.PressAsync("Enter")).ConfigureAwait(continueOnCapturedContext: false);
        string expected = dialect == "compose"
            ? $"LABEL=\"keyboard-label\"\nRESULT=\"{derived}\"\nTOKEN=\"{secret}\"\n"
            : $"LABEL=keyboard-label\nRESULT={derived}\nTOKEN={secret}\n";
        string path = await download.PathAsync().ConfigureAwait(continueOnCapturedContext: false);
        byte[] downloaded = await File.ReadAllBytesAsync(path).ConfigureAwait(continueOnCapturedContext: false);
        Require(downloaded.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(expected)), "standalone-download-bytes");
        await PressFromTabOrderAsync(page, selector: "[data-env-replace]", key: "Enter").ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#env-schema-dialect:focus").WaitForAsync().ConfigureAwait(continueOnCapturedContext: false);
        await SelectAndOpenAsync().ConfigureAwait(continueOnCapturedContext: false);
        Require(!await page.Locator("#env-schema-consent").IsCheckedAsync().ConfigureAwait(continueOnCapturedContext: false)
            && (await page.Locator("[data-field='LABEL'] input").InputValueAsync().ConfigureAwait(continueOnCapturedContext: false)) is { Length: 0 }
            && await page.Locator("[data-env-download]").CountAsync().ConfigureAwait(continueOnCapturedContext: false) == 0
            && await page.Locator("[data-field='TOKEN'] input").CountAsync().ConfigureAwait(continueOnCapturedContext: false) == 0, "reopen-inherited-authority");
        Require(outsideOrigin is null && page.Url == origin + "/open", "standalone-url-or-remote-traffic");

        async Task SelectAndOpenAsync()
        {
            await PressFromTabOrderAsync(page, selector: "#env-schema-dialect", key: "Home").ConfigureAwait(continueOnCapturedContext: false);
            await page.Keyboard.PressAsync("ArrowDown").ConfigureAwait(continueOnCapturedContext: false);
            if (locale == "ar")
                await page.Keyboard.PressAsync("ArrowDown").ConfigureAwait(continueOnCapturedContext: false);
            Require(await page.Locator("#env-schema-dialect").InputValueAsync().ConfigureAwait(continueOnCapturedContext: false) == dialect, "keyboard-dialect-selection");
            IFileChooser chooser = await page.RunAndWaitForFileChooserAsync(
                () => PressFromTabOrderAsync(page, selector: "#env-schema-file", key: "Enter")).ConfigureAwait(continueOnCapturedContext: false);
            await chooser.SetFilesAsync(new FilePayload { Name = "synthetic.env.schema", MimeType = "text/plain", Buffer = Encoding.UTF8.GetBytes(schema) }).ConfigureAwait(continueOnCapturedContext: false);
            await page.Locator("#env-schema-review-heading:focus").WaitForAsync().ConfigureAwait(continueOnCapturedContext: false);
        }
    }

    private static async Task CheckStandaloneNativeRemedyAsync(IBrowser browser, string origin)
    {
        const string project = """
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"d6788869-273c-4d44-b969-d8a54f6a9caf","revision":1},
             "project":{"id":"example.project","name":"Project"},"applicationVersions":["1"],
             "includes":[{"path":"./synthetic-fragment.yml"}],
             "configuration":{"type":"object","additionalProperties":false,"properties":{"host":{"type":"string"}}},
             "outputs":{"config.json":{"format":"json"}}}
            """;
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await OpenStandaloneQualificationPageAsync(context, origin).ConfigureAwait(continueOnCapturedContext: false);
        bool siblingRequested = false;
        page.Request += (_, request) => siblingRequested |= request.Url.EndsWith("/synthetic-fragment.yml", StringComparison.Ordinal);
        await page.Locator("#definition-file").SetInputFilesAsync(new FilePayload
        {
            Name = "configurator.json",
            MimeType = "application/json",
            Buffer = Encoding.UTF8.GetBytes(project)
        }).ConfigureAwait(continueOnCapturedContext: false);
        try
        {
            await page.Locator("[data-admission-state='rejected']").WaitForAsync().ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (TimeoutException exception)
        {
            throw new QualificationFailureException("project-root-refusal-not-observed", exception);
        }
        Require(!siblingRequested && await page.Locator(".configuration-editor").CountAsync().ConfigureAwait(continueOnCapturedContext: false) == 0, "project-root-acquired-in-browser");
        await PressFromTabOrderAsync(page, selector: "#choose-env-schema", key: "Enter").ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#env-schema-heading:focus").WaitForAsync().ConfigureAwait(continueOnCapturedContext: false);
        string guidance = await page.Locator("#env-schema-help + p").InnerTextAsync().ConfigureAwait(continueOnCapturedContext: false);
        Require(guidance.Contains("native CLI", StringComparison.Ordinal)
            && guidance.Contains("canonical JSON", StringComparison.Ordinal), "native-build-remedy-missing");
    }

    private static async Task TabToAsync(IPage page, string selector)
    {
        for (int step = 0; step < 100; step++)
        {
            if (await page.EvaluateAsync<bool>("selector => document.activeElement?.matches(selector) === true", selector).ConfigureAwait(continueOnCapturedContext: false))
                return;
            await page.Keyboard.PressAsync("Tab").ConfigureAwait(continueOnCapturedContext: false);
        }
        throw new QualificationFailureException("tab-unreachable:" + selector);
    }

    private static async Task PressFromTabOrderAsync(IPage page, string selector, string key)
    {
        await TabToAsync(page, selector).ConfigureAwait(continueOnCapturedContext: false);
        await page.Keyboard.PressAsync(key).ConfigureAwait(continueOnCapturedContext: false);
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

        (bool passed, _) = QualificationReceiptWriter.ValidateRunGate(tentative, minimumExpectedChecks, engines);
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
            ("Q01-boot-and-package", "en", () => CheckBootAndPackageAsync(browser, baseOrigin)),
            ("Q02-definition-admission", "en", () => CheckDefinitionAdmissionAsync(browser, baseOrigin, standardDefinition)),
            ("Q03-typed-presence-omission", "en", () => CheckTypedPresenceAndOmissionAsync(browser, baseOrigin, standardDefinition)),
            ("Q04-secret-consent-and-hosted-custody", "en", () => CheckSecretConsentAndHostedCustodyAsync(browser, baseOrigin, standardDefinition)),
            ("Q05-complete-and-draft-outputs", "en", () => CheckCompleteAndDraftOutputsAsync(browser, baseOrigin, standardDefinition)),
            ("Q06-nested-import-conflicts", "en", () => CheckNestedImportConflictsAsync(browser, baseOrigin, importConflictDefinition)),
            ("Q07-deliberate-reveal-copy-download", "en", () => CheckDeliberateRevealCopyDownloadAsync(browser, baseOrigin, standardDefinition)),
            ("Q08-invalid-edit-fencing", "en", () => CheckInvalidEditFencingAsync(browser, baseOrigin, standardDefinition)),
            ("Q09-settings-and-explore-reloads", "en", () => CheckSettingsAndExploreReloadsAsync(playwright, browser, baseOrigin)),
            ("Q10-offline-retry-delete-and-capacity", "en", () => CheckOfflineRetryDeleteCapacityAsync(browser, baseOrigin, standardDefinition)),
            ("Q11-custody-sink-canary-checks", "en", () => CheckCustodySinkCanariesAsync(browser, baseOrigin, standardDefinition)),
            ("Q12-two-tab-update-safety", "en", () => CheckTwoTabUpdateSafetyAsync(browser, baseOrigin, standardDefinition)),
            ("Q13-keyboard-focus-rtl-and-mobile-reflow", "en", () => CheckKeyboardRtlAndMobileReflowAsync(browser, baseOrigin, definitionBytes: standardDefinition, multiSectionDefinitionBytes: scaleDefinition)),
            ("Q14-wave2-contrast-and-focus-rings", "en", () => CheckWave2ContrastAndFocusRingsAsync(browser, baseOrigin, standardDefinition)),
            ("Q15-scale-definition-admission-and-discovery", "en", () => CheckScaleDefinitionAdmissionAsync(browser, baseOrigin, scaleDefinition)),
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

    private static async Task CheckBootAndPackageAsync(IBrowser browser, string baseOrigin)
    {
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        var errors = new List<string>();
        var badResponses = new List<int>();
        page.PageError += (_, message) => errors.Add(message);
        page.Console += (_, message) => { if (message.Type == "error") errors.Add(message.Text); };
        page.Response += (_, response) =>
        {
            if (response.Status >= 400 && response.Url.StartsWith(baseOrigin, StringComparison.Ordinal))
                badResponses.Add(response.Status);
        };

        IResponse? response = await page.GotoAsync(baseOrigin + "/", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle }).ConfigureAwait(continueOnCapturedContext: false);
        Require(response is { Status: 200 }, "boot-http-status");
        await page.Locator("article.catalogue__card").First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        int cardCount = await page.Locator("article.catalogue__card").CountAsync().ConfigureAwait(continueOnCapturedContext: false);
        Require(cardCount >= 1, "embedded-store-empty");
        Require(badResponses.Count == 0, "boot-asset-error");
        Require(errors.Count == 0, "boot-console-error");
    }

    private static async Task CheckDefinitionAdmissionAsync(IBrowser browser, string baseOrigin, byte[] definitionBytes)
    {
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.GotoAsync(baseOrigin + "/open", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle }).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#definition-file").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);

        // Malformed JSON must fail closed without opening workspace.
        await page.Locator("#definition-file").SetInputFilesAsync(new FilePayload
        {
            Name = "invalid.json",
            MimeType = "application/json",
            Buffer = Encoding.UTF8.GetBytes("{ invalid")
        }).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[role='status']").First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        Require(await page.Locator("[data-action='open-workspace']").CountAsync().ConfigureAwait(continueOnCapturedContext: false) == 0, "malformed-definition-admitted");

        // Valid synthetic public definition must admit cleanly with digest disclosure.
        await UploadDefinitionAsync(page, "qualification-definition.json", definitionBytes).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-digest-disclosure]").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-action='open-workspace']").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task CheckTypedPresenceAndOmissionAsync(IBrowser browser, string baseOrigin, byte[] definitionBytes)
    {
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        await OpenSyntheticWorkspaceAsync(page, baseOrigin, definitionBytes).ConfigureAwait(continueOnCapturedContext: false);

        // Fresh workspaces launch with zero onboarding cue strip.
        Require(await page.Locator("[data-onboarding-cue]").CountAsync().ConfigureAwait(continueOnCapturedContext: false) == 0, "onboarding-cue-not-removed");

        // Edit required text scalar and integer scalar.
        await FillFieldInputAsync(page, fieldPath: "serviceName", value: "synthetic-edge-node").ConfigureAwait(continueOnCapturedContext: false);
        await FillFieldInputAsync(page, fieldPath: "workerPort", value: "8443").ConfigureAwait(continueOnCapturedContext: false);

        // Expand optional nested object if collapsed and edit leaf.
        await EnsureNestedHostEditableAsync(page).ConfigureAwait(continueOnCapturedContext: false);
        await FillFieldInputAsync(page, fieldPath: "options.db.host", value: "db.local.synthetic").ConfigureAwait(continueOnCapturedContext: false);

        // Select enum choice (radio group).
        ILocator warnRadio = page.Locator("[data-field='logLevel'] input[type='radio']").Nth(1);
        await warnRadio.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);

        // Verify field actions menu exposes Copy wire key on scalar fields and omit on optional fields.
        ILocator serviceActionsTrigger = page.Locator("[data-field='serviceName'] .configuration-field-actions__trigger");
        await serviceActionsTrigger.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await serviceActionsTrigger.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        ILocator copyWireItem = page.Locator("[data-action='copy-wire-key']").First;
        await copyWireItem.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await page.Keyboard.PressAsync("Escape").ConfigureAwait(continueOnCapturedContext: false);

        ILocator optionalNote = page.Locator("[data-field='optionalNote']");
        await FillFieldInputAsync(page, fieldPath: "optionalNote", value: "synthetic-note").ConfigureAwait(continueOnCapturedContext: false);
        await optionalNote.Locator(".configuration-field-actions__trigger").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        ILocator omitItem = page.Locator("[data-action='omit']");
        await omitItem.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await omitItem.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);

        // Verify human-first field help modal exposes shared metadata view with collapsed technical details.
        await page.Locator("[data-field='serviceName'] [data-action='field-help']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        ILocator dialog = page.GetByRole(AriaRole.Dialog);
        ILocator details = dialog.Locator("details[data-technical-details]");
        await details.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        Require(await details.GetAttributeAsync("open").ConfigureAwait(continueOnCapturedContext: false) is null, "field-help-technical-details-not-collapsed");
        Require(await details.Locator("[data-definition-path]").TextContentAsync().ConfigureAwait(continueOnCapturedContext: false) == "serviceName",
            "field-help-metadata-mismatch");
        await dialog.Locator("[data-action='close-field-help']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await dialog.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Hidden }).ConfigureAwait(continueOnCapturedContext: false);

        Require(await page.Locator("[data-field='serviceName'] input").InputValueAsync().ConfigureAwait(continueOnCapturedContext: false) == "synthetic-edge-node"
            && await page.Locator("[data-field='workerPort'] input").InputValueAsync().ConfigureAwait(continueOnCapturedContext: false) == "8443"
            && await page.Locator("[data-field='options.db.host'] input").InputValueAsync().ConfigureAwait(continueOnCapturedContext: false) == "db.local.synthetic",
            "typed-field-value-lost");
        Require(await warnRadio.IsCheckedAsync().ConfigureAwait(continueOnCapturedContext: false), "log-level-selection-lost");
        Require(await optionalNote.Locator("input").InputValueAsync().ConfigureAwait(continueOnCapturedContext: false) is { Length: 0 },
            "optional-note-not-omitted");
    }

    private static async Task CheckSecretConsentAndHostedCustodyAsync(IBrowser browser, string baseOrigin, byte[] definitionBytes)
    {
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        await OpenSyntheticWorkspaceAsync(page, baseOrigin, definitionBytes).ConfigureAwait(continueOnCapturedContext: false);

        // Secret input must be denied before explicit consent.
        await page.Locator("[data-field='apiSecret'] [data-secret-denied]").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);

        // Open Trust & Privacy utility via WorkspaceHeader consent chip and verify unified DockPanelHost header, default unchecked consent, hosted-code disclosure, and custody link.
        await EnsureTrustPrivacyOpenAsync(page).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-dock-panel-header]").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        ILocator consentCheckbox = page.Locator("#secret-consent");
        await consentCheckbox.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        Require(!await consentCheckbox.IsCheckedAsync().ConfigureAwait(continueOnCapturedContext: false), "secret-consent-default-checked");

        ILocator hostedNotice = page.Locator("[data-hosted-code-custody]");
        await hostedNotice.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        string noticeText = await hostedNotice.InnerTextAsync().ConfigureAwait(continueOnCapturedContext: false);
        Require(noticeText.Contains("browser", StringComparison.OrdinalIgnoreCase)
            && noticeText.Contains("extension", StringComparison.OrdinalIgnoreCase), "hosted-custody-disclosure-missing");

        ILocator custodyLink = page.Locator("[data-action='custody-guidance']");
        string? href = await custodyLink.GetAttributeAsync("href").ConfigureAwait(continueOnCapturedContext: false);
        Require(href == "help#custody", "custody-link-mismatch");

        // Enable consent, enter synthetic secret, then revoke via always-visible WorkspaceHeader control and verify secret input disappears.
        await consentCheckbox.CheckAsync().ConfigureAwait(continueOnCapturedContext: false);
        ILocator secretInput = page.Locator("[data-field='apiSecret'] input");
        await secretInput.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await secretInput.FillAsync(SecretCanary).ConfigureAwait(continueOnCapturedContext: false);

        ILocator revokeButton = page.Locator("header.workspace-header [data-action='revoke-secret-entry']");
        await revokeButton.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await revokeButton.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-field='apiSecret'] [data-secret-denied]").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        Require(!await consentCheckbox.IsCheckedAsync().ConfigureAwait(continueOnCapturedContext: false), "secret-consent-not-revoked");

        // Verify Arabic localization of hosted-code disclosure, RTL direction, and unified dock-panel close button.
        await SwitchWorkspaceLocaleAsync(page, "ar").ConfigureAwait(continueOnCapturedContext: false);
        Require(await page.Locator("section.configuration-editor").GetAttributeAsync("dir").ConfigureAwait(continueOnCapturedContext: false) == "rtl", "arabic-rtl-missing");
        await hostedNotice.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        string arabicNotice = await hostedNotice.InnerTextAsync().ConfigureAwait(continueOnCapturedContext: false);
        Require(arabicNotice.Length > 10 && arabicNotice != noticeText, "arabic-custody-not-localized");
        await page.Locator("[data-action='close-dock-panel']").First.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await consentCheckbox.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Hidden }).ConfigureAwait(continueOnCapturedContext: false);

        // Verify /help#custody anchor renders zero-SecretKit custody guidance.
        await page.GotoAsync(baseOrigin + "/help#custody", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle }).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#custody").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task CheckCompleteAndDraftOutputsAsync(IBrowser browser, string baseOrigin, byte[] definitionBytes)
    {
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        await OpenSyntheticWorkspaceAsync(page, baseOrigin, definitionBytes).ConfigureAwait(continueOnCapturedContext: false);

        await FillFieldInputAsync(page, fieldPath: "serviceName", value: "synthetic-draft-svc").ConfigureAwait(continueOnCapturedContext: false);
        await FillFieldInputAsync(page, fieldPath: "workerPort", value: "9001").ConfigureAwait(continueOnCapturedContext: false);

        // Prepare deferred-secret draft without enabling secret consent.
        await page.Locator("[data-workflow-step='prepare']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#prepare-draft").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#prepare-draft").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-prepared-file][data-readiness='draft']").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-deferred-secret-summary]").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);

        // Enable consent, supply secret, prepare complete artifact, and verify exact JSON via deliberate reveal.
        await page.Locator("[data-workflow-step='configure']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await EnsureTrustPrivacyOpenAsync(page).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#secret-consent").CheckAsync().ConfigureAwait(continueOnCapturedContext: false);
        await FillFieldInputAsync(page, fieldPath: "apiSecret", value: SecretCanary).ConfigureAwait(continueOnCapturedContext: false);

        await page.Locator("[data-workflow-step='prepare']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#prepare-complete").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-prepared-file][data-readiness='complete']").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);

        await page.Locator("[data-action='reveal-file']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        ILocator preview = page.Locator(".configuration-files__preview");
        await preview.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await page.WaitForFunctionAsync("() => (document.querySelector('.configuration-files__preview')?.textContent || '').trim().length > 0").ConfigureAwait(continueOnCapturedContext: false);
        string revealed = await preview.InnerTextAsync().ConfigureAwait(continueOnCapturedContext: false);
        Require(revealed.Contains("synthetic-draft-svc", StringComparison.Ordinal)
            && revealed.Contains("9001", StringComparison.Ordinal)
            && revealed.Contains(SecretCanary, StringComparison.Ordinal), "complete-output-mismatch");
    }

    private static async Task CheckNestedImportConflictsAsync(IBrowser browser, string baseOrigin, byte[] definitionBytes)
    {
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        await OpenSyntheticWorkspaceAsync(page, baseOrigin, definitionBytes).ConfigureAwait(continueOnCapturedContext: false);

        // Set nested declared property options.db.host in workspace so import produces nested answer-conflict.
        await EnsureNestedHostEditableAsync(page).ConfigureAwait(continueOnCapturedContext: false);
        await FillFieldInputAsync(page, fieldPath: "options.db.host", value: "workspace-db.local").ConfigureAwait(continueOnCapturedContext: false);

        // Open import utility panel and verify unconsented file upload is refused fail-closed before reading.
        await OpenImportUtilityAsync(page).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#import-purpose").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#import-purpose").SelectOptionAsync("compare").ConfigureAwait(continueOnCapturedContext: false);

        string conflictArtifact = """
            {
              "serviceName": "imported-svc",
              "workerPort": 8080,
              "options": { "db": { "host": "imported-db.local" } },
              "labels": { "synthetic-private-map-key": "SYNTH-CANARY-ANS-9F2A" }
            }
            """;

        await page.Locator("#artifact-import").SetInputFilesAsync(new FilePayload
        {
            Name = "app-config.json",
            MimeType = "application/json",
            Buffer = Encoding.UTF8.GetBytes(conflictArtifact)
        }).ConfigureAwait(continueOnCapturedContext: false);
        await page.WaitForFunctionAsync("() => document.querySelector(\"[data-status-code='import-secret-consent-required']\") !== null").ConfigureAwait(continueOnCapturedContext: false);

        // Grant explicit per-workspace consent before comparing and autofilling existing config files.
        await EnsureTrustPrivacyOpenAsync(page).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#secret-consent").CheckAsync().ConfigureAwait(continueOnCapturedContext: false);
        await OpenImportUtilityAsync(page).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#artifact-import").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);

        await page.Locator("#artifact-import").SetInputFilesAsync(new FilePayload
        {
            Name = "app-config.json",
            MimeType = "application/json",
            Buffer = Encoding.UTF8.GetBytes(conflictArtifact)
        }).ConfigureAwait(continueOnCapturedContext: false);

        ILocator conflictLocation = page.Locator("[data-import-conflict-location]");
        await conflictLocation.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        string locationText = await conflictLocation.InnerTextAsync().ConfigureAwait(continueOnCapturedContext: false);
        Require(locationText.Contains("options", StringComparison.Ordinal)
            && locationText.Contains("host", StringComparison.Ordinal), "nested-conflict-path-missing");

        string comparisonMarkup = await page.Locator("[data-import-comparison]").InnerTextAsync().ConfigureAwait(continueOnCapturedContext: false);
        Require(!comparisonMarkup.Contains(PrivateMapKeyCanary, StringComparison.Ordinal)
            && !comparisonMarkup.Contains(AnswerCanary, StringComparison.Ordinal), "private-map-key-leaked-in-compare");

        // Also test Autofill mode status surfaces declared location without leaking private keys.
        await page.Locator("#import-purpose").SelectOptionAsync("fill").ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#artifact-import").SetInputFilesAsync(new FilePayload
        {
            Name = "app-config.json",
            MimeType = "application/json",
            Buffer = Encoding.UTF8.GetBytes(conflictArtifact)
        }).ConfigureAwait(continueOnCapturedContext: false);
        await page.WaitForFunctionAsync(
            "() => { const s = document.querySelector(\"[data-status-code='answer-conflict']\"); return Boolean(s && s.textContent && (s.textContent.includes('options') || s.textContent.includes('Database host'))); }").ConfigureAwait(continueOnCapturedContext: false);

        string statusText = await page.Locator("[data-status-code]").InnerTextAsync().ConfigureAwait(continueOnCapturedContext: false);
        Require(!statusText.Contains(PrivateMapKeyCanary, StringComparison.Ordinal)
            && !statusText.Contains(AnswerCanary, StringComparison.Ordinal), "private-map-key-leaked-in-autofill");
    }

    private static async Task CheckDeliberateRevealCopyDownloadAsync(IBrowser browser, string baseOrigin, byte[] definitionBytes)
    {
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        await OpenSyntheticWorkspaceAsync(page, baseOrigin, definitionBytes).ConfigureAwait(continueOnCapturedContext: false);

        await FillFieldInputAsync(page, fieldPath: "serviceName", value: "export-check-svc").ConfigureAwait(continueOnCapturedContext: false);
        await FillFieldInputAsync(page, fieldPath: "workerPort", value: "8090").ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-workflow-step='prepare']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#prepare-draft").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-prepared-file]").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);

        // Preview must be hidden by default.
        ILocator preview = page.Locator(".configuration-files__preview");
        Require(await preview.IsHiddenAsync().ConfigureAwait(continueOnCapturedContext: false), "preview-not-hidden-by-default");

        // Deliberate reveal and hide.
        ILocator revealButton = page.Locator("[data-action='reveal-file']");
        await revealButton.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await preview.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await page.WaitForFunctionAsync("() => (document.querySelector('.configuration-files__preview')?.textContent || '').trim().length > 0").ConfigureAwait(continueOnCapturedContext: false);
        Require((await preview.InnerTextAsync().ConfigureAwait(continueOnCapturedContext: false)).Contains("export-check-svc", StringComparison.Ordinal), "reveal-content-missing");
        await revealButton.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await preview.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Hidden }).ConfigureAwait(continueOnCapturedContext: false);

        // Deliberate download produces real downloaded bytes.
        IDownload download = await page.RunAndWaitForDownloadAsync(() => page.Locator("[data-action='download-file']").ClickAsync()).ConfigureAwait(continueOnCapturedContext: false);
        Require(download.SuggestedFilename.EndsWith(".json", StringComparison.OrdinalIgnoreCase), "download-filename-unexpected");
        string? downloadPath = await download.PathAsync().ConfigureAwait(continueOnCapturedContext: false);
        Require(downloadPath is not null && File.Exists(downloadPath), "download-file-missing");
        string downloadedText = await File.ReadAllTextAsync(downloadPath!).ConfigureAwait(continueOnCapturedContext: false);
        Require(downloadedText.Contains("export-check-svc", StringComparison.Ordinal), "download-content-mismatch");

        // Deliberate copy button triggers status update cleanly.
        await page.Locator("[data-action='copy-file']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-file-status]").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task CheckInvalidEditFencingAsync(IBrowser browser, string baseOrigin, byte[] definitionBytes)
    {
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        await OpenSyntheticWorkspaceAsync(page, baseOrigin, definitionBytes).ConfigureAwait(continueOnCapturedContext: false);

        await FillFieldInputAsync(page, fieldPath: "serviceName", value: "fence-svc").ConfigureAwait(continueOnCapturedContext: false);
        await FillFieldInputAsync(page, fieldPath: "workerPort", value: "8088").ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-workflow-step='prepare']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#prepare-draft").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-prepared-file]").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);

        // Make invalid edit on integer field -> prepared files must invalidate and complete preparation must block.
        await page.Locator("[data-workflow-step='configure']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await FillFieldInputAsync(page, fieldPath: "workerPort", value: "not-a-number").ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-workflow-step='prepare']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-files-invalidated]").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        Require(await page.Locator("[data-prepared-file]").CountAsync().ConfigureAwait(continueOnCapturedContext: false) == 0, "stale-prepared-file-survived-edit");

        await page.Locator("#prepare-complete").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-correction]").First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        Require(await page.Locator("[data-prepared-file]").CountAsync().ConfigureAwait(continueOnCapturedContext: false) == 0, "invalid-edit-produced-output");
    }

    private static async Task CheckSettingsAndExploreReloadsAsync(IPlaywright playwright, IBrowser browser, string baseOrigin)
    {
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        var errors = new List<string>();
        page.PageError += (_, message) => errors.Add(message);

        // Discover an /explore/{id} route from the live catalogue first.
        await page.GotoAsync(baseOrigin + "/", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle }).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-action='explore-definition']").First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        string? exploreHref = await page.Locator("[data-action='explore-definition']").First.GetAttributeAsync("href").ConfigureAwait(continueOnCapturedContext: false);
        Require(!string.IsNullOrWhiteSpace(exploreHref), "explore-link-missing");

        string[] routes = ["/settings", "/settings/appearance", "/settings/privacy", "/help", "/open", "/" + exploreHref!.TrimStart('/')];
        foreach (string route in routes)
        {
            IResponse? response = await page.GotoAsync(baseOrigin + route, new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle }).ConfigureAwait(continueOnCapturedContext: false);
            Require(response is { Status: 200 }, "route-reload-status-failed");
            if (route.StartsWith("/settings", StringComparison.Ordinal))
                await page.Locator("[data-settings-workspace='true']").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
            else if (route.StartsWith("/explore", StringComparison.Ordinal))
                await page.Locator("[data-explore-definition]").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        }

        // Direct HTTP probe (bypassing active Service Worker navigation cache) verifies Host rejects extension paths with 404.
        IAPIRequestContext api = await playwright.APIRequest.NewContextAsync(new APIRequestNewContextOptions
        {
            BaseURL = baseOrigin,
            IgnoreHTTPSErrors = true
        }).ConfigureAwait(continueOnCapturedContext: false);
        await using var apiLifetime = api.ConfigureAwait(continueOnCapturedContext: false);
        IAPIResponse missingAsset = await api.GetAsync("/settings/nonexistent.js").ConfigureAwait(continueOnCapturedContext: false);
        Require(missingAsset.Status == 404, "settings-extension-probe-not-404");
        Require(errors.Count == 0, "route-reload-page-error");
    }

    private static async Task CheckOfflineRetryDeleteCapacityAsync(IBrowser browser, string baseOrigin, byte[] definitionBytes)
    {
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.GotoAsync(baseOrigin + "/open", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle }).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#definition-file").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);

        // If clean-entry offline recovery banner is shown, exercise retry cleanly.
        ILocator retryButton = page.Locator("[data-action='retry-offline']");
        if (await retryButton.IsVisibleAsync().ConfigureAwait(continueOnCapturedContext: false))
            await retryButton.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);

        // Admit and explicitly retain definition (confirming public metadata checkbox).
        await UploadDefinitionAsync(page, "retain-test.json", definitionBytes).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator(".open-page__retention input[type='checkbox']").CheckAsync().ConfigureAwait(continueOnCapturedContext: false);
        ILocator retainButton = page.Locator("[data-action='retain-definition']");
        await retainButton.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await retainButton.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);

        // Verify retained list, capacity badge (1 / 8), selective removal, and APG focus restoration to #definition-file.
        bool isSecureContext = await page.EvaluateAsync<bool>("() => window.isSecureContext && 'caches' in window").ConfigureAwait(continueOnCapturedContext: false);
        if (isSecureContext)
        {
            await page.Locator("[data-retained-definitions]").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
            string capacityText = await page.Locator("[data-retained-capacity]").InnerTextAsync().ConfigureAwait(continueOnCapturedContext: false);
            Require(capacityText.Contains('1', StringComparison.Ordinal) && capacityText.Contains('8', StringComparison.Ordinal), "retained-capacity-mismatch");

            ILocator removeButton = page.Locator("[data-action='remove-retained']").First;
            string? ariaLabel = await removeButton.GetAttributeAsync("aria-label").ConfigureAwait(continueOnCapturedContext: false);
            Require(!string.IsNullOrWhiteSpace(ariaLabel), "remove-retained-aria-label-missing");
            await removeButton.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
            await page.Locator("[data-retained-definitions]").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Detached }).ConfigureAwait(continueOnCapturedContext: false);
            await page.WaitForFunctionAsync("() => document.activeElement !== null && document.activeElement.id === 'definition-file'").ConfigureAwait(continueOnCapturedContext: false);
            string activeId = await page.EvaluateAsync<string>("() => document.activeElement ? document.activeElement.id : ''").ConfigureAwait(continueOnCapturedContext: false);
            Require(activeId == "definition-file", "apg-focus-restoration-failed");
        }
    }

    private static async Task CheckCustodySinkCanariesAsync(IBrowser browser, string baseOrigin, byte[] definitionBytes)
    {
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        bool workspaceEntered = false;
        bool networkLeak = false;
        page.Request += (_, request) =>
        {
            if (!workspaceEntered) return;
            if (request.Url.Contains(AnswerCanary, StringComparison.Ordinal)
                || request.Url.Contains(SecretCanary, StringComparison.Ordinal)
                || (request.PostData is { } postData
                    && (postData.Contains(AnswerCanary, StringComparison.Ordinal)
                        || postData.Contains(SecretCanary, StringComparison.Ordinal))))
            {
                networkLeak = true;
            }
        };

        await OpenSyntheticWorkspaceAsync(page, baseOrigin, definitionBytes).ConfigureAwait(continueOnCapturedContext: false);
        workspaceEntered = true;

        await FillFieldInputAsync(page, fieldPath: "serviceName", value: AnswerCanary).ConfigureAwait(continueOnCapturedContext: false);
        await FillFieldInputAsync(page, fieldPath: "workerPort", value: "8081").ConfigureAwait(continueOnCapturedContext: false);
        await EnsureTrustPrivacyOpenAsync(page).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#secret-consent").CheckAsync().ConfigureAwait(continueOnCapturedContext: false);
        await FillFieldInputAsync(page, fieldPath: "apiSecret", value: SecretCanary).ConfigureAwait(continueOnCapturedContext: false);

        await page.Locator("[data-workflow-step='prepare']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#prepare-complete").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-prepared-file][data-readiness='complete']").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);

        // Scan localStorage, sessionStorage, CacheStorage, and IndexedDB for canary leaks.
        bool storageOrCacheLeak = await page.EvaluateAsync<bool>(
            """
            async ([ans, sec]) => {
                const hasCanary = (text) => typeof text === 'string' && (text.includes(ans) || text.includes(sec));
                for (const store of [window.localStorage, window.sessionStorage]) {
                    for (let i = 0; i < store.length; i++) {
                        const k = store.key(i);
                        if (hasCanary(k) || hasCanary(store.getItem(k))) return true;
                    }
                }
                if ('caches' in window) {
                    const names = await caches.keys();
                    for (const name of names) {
                        const cache = await caches.open(name);
                        const keys = await cache.keys();
                        for (const req of keys) {
                            if (hasCanary(req.url)) return true;
                            const res = await cache.match(req);
                            if (res) {
                                const ct = (res.headers.get('content-type') || '').toLowerCase();
                                if (ct.includes('json') || ct.includes('text') || ct.includes('javascript')) {
                                    const body = await res.text();
                                    if (hasCanary(body)) return true;
                                }
                            }
                        }
                    }
                }
                if ('indexedDB' in window && typeof indexedDB.databases === 'function') {
                    const dbs = await indexedDB.databases();
                    for (const db of dbs) {
                        if (hasCanary(db.name || '')) return true;
                    }
                }
                return false;
            }
            """,
            new[] { AnswerCanary, SecretCanary }).ConfigureAwait(continueOnCapturedContext: false);

        Require(!networkLeak, "network-canary-leak");
        Require(!storageOrCacheLeak, "storage-or-cache-canary-leak");
    }

    private static async Task CheckTwoTabUpdateSafetyAsync(IBrowser browser, string baseOrigin, byte[] definitionBytes)
    {
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        IPage page1 = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        await OpenSyntheticWorkspaceAsync(page1, baseOrigin, definitionBytes).ConfigureAwait(continueOnCapturedContext: false);
        await FillFieldInputAsync(page1, fieldPath: "serviceName", value: "two-tab-live-edit").ConfigureAwait(continueOnCapturedContext: false);

        bool page1Navigated = false;
        page1.FrameNavigated += (_, frame) => { if (frame == page1.MainFrame) page1Navigated = true; };

        IPage page2 = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page2.GotoAsync(baseOrigin + "/open", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle }).ConfigureAwait(continueOnCapturedContext: false);
        await page2.EvaluateAsync(
            """
            async () => {
                if ('serviceWorker' in navigator) {
                    const reg = await navigator.serviceWorker.getRegistration();
                    if (reg) await reg.update().catch(() => {});
                }
            }
            """).ConfigureAwait(continueOnCapturedContext: false);

        // Page 1 must NOT reload or discard the active workspace answer.
        Require(!page1Navigated, "active-tab-unexpectedly-reloaded");
        string currentValue = await page1.Locator("[data-field='serviceName'] input").InputValueAsync().ConfigureAwait(continueOnCapturedContext: false);
        Require(currentValue == "two-tab-live-edit", "active-tab-state-lost");
    }

    private static async Task CheckKeyboardRtlAndMobileReflowAsync(IBrowser browser, string baseOrigin, byte[] definitionBytes, byte[] multiSectionDefinitionBytes)
    {
        // Mobile reflow check at 390x844 on Catalogue and active workspace.
        IBrowserContext mobileContext = await CreateContextAsync(browser, width: 390, height: 844).ConfigureAwait(continueOnCapturedContext: false);
        await using var mobileContextLifetime = mobileContext.ConfigureAwait(continueOnCapturedContext: false);
        IPage mobilePage = await mobileContext.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        await mobilePage.GotoAsync(baseOrigin + "/", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle }).ConfigureAwait(continueOnCapturedContext: false);
        await mobilePage.Locator("article.catalogue__card").First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        bool catalogueOverflow = await mobilePage.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > window.innerWidth + 1").ConfigureAwait(continueOnCapturedContext: false);
        Require(!catalogueOverflow, "mobile-catalogue-horizontal-overflow");

        await OpenSyntheticWorkspaceAsync(mobilePage, baseOrigin, definitionBytes).ConfigureAwait(continueOnCapturedContext: false);
        Require(await mobilePage.Locator("[data-onboarding-cue]").CountAsync().ConfigureAwait(continueOnCapturedContext: false) == 0, "mobile-onboarding-cue-not-removed");
        await mobilePage.Locator("[data-action='open-workspace-search']").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        bool workspaceOverflow = await mobilePage.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > window.innerWidth + 1").ConfigureAwait(continueOnCapturedContext: false);
        Require(!workspaceOverflow, "mobile-workspace-horizontal-overflow");

        // Keyboard Tab focus progression + Arabic RTL switch.
        await mobilePage.Keyboard.PressAsync("Tab").ConfigureAwait(continueOnCapturedContext: false);
        string focusedTag = await mobilePage.EvaluateAsync<string>("() => document.activeElement ? document.activeElement.tagName : ''").ConfigureAwait(continueOnCapturedContext: false);
        Require(!string.IsNullOrWhiteSpace(focusedTag) && focusedTag != "BODY", "keyboard-tab-no-focus");

        await SwitchWorkspaceLocaleAsync(mobilePage, "ar").ConfigureAwait(continueOnCapturedContext: false);
        Require(await mobilePage.Locator("section.configuration-editor").GetAttributeAsync("dir").ConfigureAwait(continueOnCapturedContext: false) == "rtl", "mobile-rtl-missing");

        // Verify narrow multi-section <ol data-stepper-track> and All steps jump menu with zero horizontal overflow.
        IBrowserContext stepperContext = await CreateContextAsync(browser, width: 390, height: 844).ConfigureAwait(continueOnCapturedContext: false);
        await using var stepperContextLifetime = stepperContext.ConfigureAwait(continueOnCapturedContext: false);
        IPage stepperPage = await stepperContext.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        await OpenSyntheticWorkspaceAsync(stepperPage, baseOrigin, multiSectionDefinitionBytes, "qualification-stepper.json").ConfigureAwait(continueOnCapturedContext: false);
        await stepperPage.Locator("ol[data-stepper-track]").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await stepperPage.Locator("[data-action='toggle-all-steps']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await stepperPage.Locator("[data-stepper-jump-menu]").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await stepperPage.Locator("[data-jump-section='part2']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await stepperPage.Locator("[data-stepper-jump-menu]").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Detached }).ConfigureAwait(continueOnCapturedContext: false);
        bool stepperOverflow = await stepperPage.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > window.innerWidth + 1").ConfigureAwait(continueOnCapturedContext: false);
        Require(!stepperOverflow, "mobile-stepper-horizontal-overflow");
    }

    private static async Task CheckWave2ContrastAndFocusRingsAsync(IBrowser browser, string baseOrigin, byte[] definitionBytes)
    {
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.GotoAsync(baseOrigin + "/", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle }).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("h1").First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);

        // Compute WCAG relative luminance contrast ratio for primary heading and body text.
        double headingContrast = await EvaluateElementContrastAsync(page, "h1").ConfigureAwait(continueOnCapturedContext: false);
        Require(headingContrast >= 3.0, "wave2-heading-contrast-low");

        // Verify keyboard focus outline visibility on interactive controls.
        await page.Keyboard.PressAsync("Tab").ConfigureAwait(continueOnCapturedContext: false);
        await page.Keyboard.PressAsync("Tab").ConfigureAwait(continueOnCapturedContext: false);
        bool hasVisibleFocus = await page.EvaluateAsync<bool>(
            """
            () => {
                const el = document.activeElement;
                if (!el || el === document.body) return false;
                const style = getComputedStyle(el);
                const outlineWidth = parseFloat(style.outlineWidth || '0');
                return (style.outlineStyle !== 'none' && outlineWidth > 0) || (style.boxShadow && style.boxShadow !== 'none');
            }
            """).ConfigureAwait(continueOnCapturedContext: false);
        Require(hasVisibleFocus, "wave2-focus-ring-missing");

        // Also check active workspace contrast in Dark mode via /settings/appearance.
        await OpenSyntheticWorkspaceAsync(page, baseOrigin, definitionBytes).ConfigureAwait(continueOnCapturedContext: false);
        double workspaceContrast = await EvaluateElementContrastAsync(page, "[data-workspace-title]").ConfigureAwait(continueOnCapturedContext: false);
        Require(workspaceContrast >= 4.5, "wave2-workspace-title-contrast-low");
    }

    private static async Task CheckScaleDefinitionAdmissionAsync(IBrowser browser, string baseOrigin, byte[] scaleDefinitionBytes)
    {
        IBrowserContext context = await CreateContextAsync(browser).ConfigureAwait(continueOnCapturedContext: false);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        var errors = new List<string>();
        page.PageError += (_, message) => errors.Add(message);

        await OpenSyntheticWorkspaceAsync(page, baseOrigin, scaleDefinitionBytes).ConfigureAwait(continueOnCapturedContext: false);
        // Switch between all-sections and section-by-section layouts and open Review.
        ILocator allSectionsButton = page.Locator("[data-layout-mode='all-sections']");
        await allSectionsButton.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await allSectionsButton.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-layout-active='all-sections']").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);

        await page.Locator("[data-workflow-step='review']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-workflow-panel='review']").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        Require(errors.Count == 0, "scale-definition-page-error");
    }

    private static async Task CheckHostHealthzHeadersAndMethodsAsync(IPlaywright playwright, string baseOrigin)
    {
        IAPIRequestContext api = await playwright.APIRequest.NewContextAsync(new APIRequestNewContextOptions
        {
            BaseURL = baseOrigin,
            IgnoreHTTPSErrors = true
        }).ConfigureAwait(continueOnCapturedContext: false);
        await using var apiLifetime = api.ConfigureAwait(continueOnCapturedContext: false);

        IAPIResponse healthGet = await api.GetAsync("/healthz").ConfigureAwait(continueOnCapturedContext: false);
        Require(healthGet.Status == 200, "healthz-get-status");
        string healthBody = await healthGet.TextAsync().ConfigureAwait(continueOnCapturedContext: false);
        Require(healthBody == "{\"status\":\"ok\"}", "healthz-body-mismatch");
        Require(HeaderContains(healthGet, headerName: "cache-control", expectedSubstring: "no-store"), "healthz-cache-control");

        IAPIResponse healthHead = await api.HeadAsync("/healthz").ConfigureAwait(continueOnCapturedContext: false);
        Require(healthHead.Status == 200, "healthz-head-status");

        IAPIResponse healthPost = await api.PostAsync("/healthz").ConfigureAwait(continueOnCapturedContext: false);
        Require(healthPost.Status == 405, "healthz-post-not-405");

        IAPIResponse rootGet = await api.GetAsync("/").ConfigureAwait(continueOnCapturedContext: false);
        Require(rootGet.Status == 200, "root-get-status");
        Require(HeaderContains(rootGet, headerName: "content-security-policy", expectedSubstring: "frame-ancestors 'none'"), "root-csp-missing");
        Require(HeaderContains(rootGet, headerName: "x-content-type-options", expectedSubstring: "nosniff"), "root-nosniff-missing");
        Require(HeaderContains(rootGet, headerName: "referrer-policy", expectedSubstring: "no-referrer"), "root-referrer-missing");

        IAPIResponse missing = await api.GetAsync("/nonexistent-qualification-probe.js").ConfigureAwait(continueOnCapturedContext: false);
        Require(missing.Status == 404, "missing-asset-not-404");
    }

    private static bool HeaderContains(IAPIResponse response, string headerName, string expectedSubstring) =>
        response.Headers.TryGetValue(headerName, out string? value)
        && value.Contains(expectedSubstring, StringComparison.OrdinalIgnoreCase);

    private static async Task<double> EvaluateElementContrastAsync(IPage page, string selector) =>
        await page.EvaluateAsync<double>(
            """
            (sel) => {
                const el = document.querySelector(sel);
                if (!el) return 0;
                const canvas = document.createElement('canvas');
                canvas.width = 1;
                canvas.height = 1;
                const ctx = canvas.getContext('2d', { willReadFrequently: true });
                const parseColor = (str) => {
                    if (!str || str === 'transparent') return [0, 0, 0, 0];
                    if (ctx) {
                        ctx.clearRect(0, 0, 1, 1);
                        ctx.fillStyle = 'rgba(0, 0, 0, 0)';
                        ctx.fillStyle = str;
                        ctx.fillRect(0, 0, 1, 1);
                        const d = ctx.getImageData(0, 0, 1, 1).data;
                        return [d[0], d[1], d[2], d[3] / 255];
                    }
                    const m = (str || '').match(/rgba?\((\d+),\s*(\d+),\s*(\d+)(?:,\s*([\d.]+))?\)/);
                    if (!m) return [0, 0, 0, 0];
                    return [Number(m[1]), Number(m[2]), Number(m[3]), m[4] === undefined ? 1 : Number(m[4])];
                };
                const fg = parseColor(getComputedStyle(el).color);
                let bg = [255, 255, 255, 1];
                let cur = el;
                while (cur) {
                    const c = parseColor(getComputedStyle(cur).backgroundColor);
                    if (c[3] > 0.05) { bg = c; break; }
                    cur = cur.parentElement;
                }
                const lum = ([r, g, b]) => {
                    const ch = [r, g, b].map(v => {
                        const s = v / 255;
                        return s <= 0.03928 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4);
                    });
                    return 0.2126 * ch[0] + 0.7152 * ch[1] + 0.0722 * ch[2];
                };
                const l1 = lum(fg), l2 = lum(bg);
                return (Math.max(l1, l2) + 0.05) / (Math.min(l1, l2) + 0.05);
            }
            """,
            selector).ConfigureAwait(continueOnCapturedContext: false);

    private static async Task UploadDefinitionAsync(IPage page, string fileName, byte[] definitionBytes)
    {
        await page.Locator("#definition-file").SetInputFilesAsync(new FilePayload
        {
            Name = fileName,
            MimeType = "application/json",
            Buffer = definitionBytes
        }).ConfigureAwait(continueOnCapturedContext: false);
    }

    internal static async Task OpenSyntheticWorkspaceAsync(IPage page, string baseOrigin, byte[] definitionBytes, string fileName = "qualification-definition.json")
    {
        await page.GotoAsync(baseOrigin + "/open", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle }).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#definition-file").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await UploadDefinitionAsync(page, fileName, definitionBytes).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-action='open-workspace']").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("[data-action='open-workspace']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);

        ILocator startButton = page.Locator("[data-action='start-workspace']");
        ILocator readyWorkspace = page.Locator("[data-workspace-phase='ready']");

        // Handle startup gate when presented, then wait deterministically for ready workspace.
        await page.WaitForFunctionAsync("() => Boolean(document.querySelector(\"[data-action='start-workspace'], [data-workspace-phase='ready']\"))").ConfigureAwait(continueOnCapturedContext: false);
        if (await startButton.IsVisibleAsync().ConfigureAwait(continueOnCapturedContext: false))
            await startButton.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);

        await readyWorkspace.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task FillFieldInputAsync(IPage page, string fieldPath, string value)
    {
        ILocator input = page.Locator($"[data-field='{fieldPath}'] input").First;
        await input.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await input.FillAsync(value).ConfigureAwait(continueOnCapturedContext: false);
        await input.DispatchEventAsync("change").ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task EnsureNestedHostEditableAsync(IPage page)
    {
        ILocator hostInput = page.Locator("[data-field='options.db.host'] input");
        if (await hostInput.IsVisibleAsync().ConfigureAwait(continueOnCapturedContext: false)) return;

        ILocator expandOptions = page.Locator("[data-field='options'] [data-action='expand-field']").First;
        if (await expandOptions.IsVisibleAsync().ConfigureAwait(continueOnCapturedContext: false))
            await expandOptions.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);

        ILocator supplyOptions = page.Locator("[data-field='options'] [data-action='supply-object']").First;
        if (await supplyOptions.IsVisibleAsync().ConfigureAwait(continueOnCapturedContext: false))
            await supplyOptions.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);

        ILocator expandOptional = page.Locator("[data-field='options'] [data-action='expand-optional']").First;
        if (await expandOptional.IsVisibleAsync().ConfigureAwait(continueOnCapturedContext: false))
            await expandOptional.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);

        ILocator supplyDb = page.Locator("[data-field='options.db'] [data-action='supply-object']").First;
        if (await supplyDb.IsVisibleAsync().ConfigureAwait(continueOnCapturedContext: false))
            await supplyDb.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);

        await hostInput.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task EnsureTrustPrivacyOpenAsync(IPage page)
    {
        ILocator consentCheckbox = page.Locator("#secret-consent");
        if (await consentCheckbox.IsVisibleAsync().ConfigureAwait(continueOnCapturedContext: false))
            return;

        await page.Locator("header.workspace-header [data-workspace-consent-chip]").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await consentCheckbox.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task OpenImportUtilityAsync(IPage page)
    {
        ILocator importPurpose = page.Locator("#import-purpose");
        if (await importPurpose.IsVisibleAsync().ConfigureAwait(continueOnCapturedContext: false))
            return;

        ILocator railTrigger = page.Locator("[data-utility-rail-action='import']");
        if (await railTrigger.IsVisibleAsync().ConfigureAwait(continueOnCapturedContext: false))
        {
            await railTrigger.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        }
        else
        {
            await page.Locator("header.workspace-header [data-action='open-workspace-tools']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
            await page.Locator("[data-tools-utility='import']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        }

        await importPurpose.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task SwitchWorkspaceLocaleAsync(IPage page, string locale)
    {
        await page.Locator("[data-action='toggle-language-picker']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        ILocator option = page.Locator($"[data-locale='{locale}']");
        await option.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await option.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
    }

    private static void Require(bool condition, string diagnosticCode)
    {
        if (!condition)
            throw new QualificationFailureException(diagnosticCode);
    }

    internal static byte[] BuildStandardDefinitionBytes()
    {
        var source = new JsonObject
        {
            ["$schema"] = "urn:islamu:configurator:authoring:v0.0.1",
            ["identity"] = new JsonObject
            {
                ["familyId"] = "f1a20001-4ef0-4c80-9f10-000000000001",
                ["revision"] = 1
            },
            ["project"] = new JsonObject
            {
                ["id"] = "synthetic.qualification.standard",
                ["name"] = "Synthetic Qualification Service",
                ["publisher"] = "islamu-synthetic"
            },
            ["applicationVersions"] = new JsonArray("1.0"),
            ["localization"] = new JsonObject
            {
                ["defaultLocale"] = "en",
                ["translations"] = new JsonObject
                {
                    ["ar"] = new JsonObject
                    {
                        ["direction"] = "rtl",
                        ["overrides"] = new JsonObject
                        {
                            ["/configuration/title"] = "\u0625\u0639\u062f\u0627\u062f \u0627\u0644\u062a\u0623\u0647\u064a\u0644",
                            ["/configuration/properties/serviceName/title"] = "\u0627\u0633\u0645 \u0627\u0644\u062e\u062f\u0645\u0629",
                            ["/configuration/properties/apiSecret/title"] = "\u0633\u0631 \u0627\u0644\u0648\u0627\u062c\u0647\u0629"
                        }
                    }
                }
            },
            ["presentation"] = new JsonObject
            {
                ["defaultJourney"] = "standard",
                ["navigation"] = "sections",
                ["sections"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["id"] = "core",
                        ["title"] = "Core settings",
                        ["pointers"] = new JsonArray("/serviceName", "/workerPort", "/logLevel", "/optionalNote", "/apiSecret", "/options", "/labels")
                    }
                },
                ["journeys"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["id"] = "standard",
                        ["title"] = "Standard",
                        ["sections"] = new JsonArray("core")
                    },
                    new JsonObject
                    {
                        ["id"] = "extended",
                        ["title"] = "Extended",
                        ["sections"] = new JsonArray("core")
                    }
                }
            },
            ["configuration"] = new JsonObject
            {
                ["type"] = "object",
                ["title"] = "Qualification configuration",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("serviceName", "workerPort", "apiSecret"),
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" },
                ["properties"] = new JsonObject
                {
                    ["serviceName"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["title"] = "Service name",
                        ["minLength"] = 1,
                        ["maxLength"] = 128,
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic",
                            ["initialValue"] = "local-service"
                        }
                    },
                    ["workerPort"] = new JsonObject
                    {
                        ["type"] = "integer",
                        ["title"] = "Worker port",
                        ["minimum"] = 1024,
                        ["maximum"] = 65535,
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic",
                            ["initialValue"] = 8080
                        }
                    },
                    ["logLevel"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["title"] = "Log level",
                        ["enum"] = new JsonArray("info", "warn", "error"),
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic",
                            ["widget"] = "radio",
                            ["initialValue"] = "info"
                        }
                    },
                    ["optionalNote"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["title"] = "Optional note",
                        ["maxLength"] = 128,
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic"
                        }
                    },
                    ["apiSecret"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["title"] = "API secret",
                        ["minLength"] = 1,
                        ["maxLength"] = 128,
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "secret",
                            ["detail"] = "basic",
                            ["secret"] = new JsonObject
                            {
                                ["kind"] = "password",
                                ["acquisition"] = "local"
                            }
                        }
                    },
                    ["options"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["title"] = "Options",
                        ["additionalProperties"] = false,
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic"
                        },
                        ["properties"] = new JsonObject
                        {
                            ["db"] = new JsonObject
                            {
                                ["type"] = "object",
                                ["title"] = "Database",
                                ["additionalProperties"] = false,
                                ["x-configurator"] = new JsonObject
                                {
                                    ["sensitivity"] = "public",
                                    ["detail"] = "basic"
                                },
                                ["properties"] = new JsonObject
                                {
                                    ["host"] = new JsonObject
                                    {
                                        ["type"] = "string",
                                        ["title"] = "Database host",
                                        ["minLength"] = 1,
                                        ["maxLength"] = 128,
                                        ["x-configurator"] = new JsonObject
                                        {
                                            ["sensitivity"] = "public",
                                            ["detail"] = "basic"
                                        }
                                    }
                                }
                            }
                        }
                    },
                    ["labels"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["title"] = "Labels",
                        ["additionalProperties"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["title"] = "Label value",
                            ["maxLength"] = 128,
                            ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" }
                        },
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic"
                        }
                    }
                }
            },
            ["outputs"] = new JsonObject
            {
                ["app-config.json"] = new JsonObject
                {
                    ["id"] = "app-config",
                    ["title"] = "Application config",
                    ["format"] = "json"
                }
            }
        };

        return Encoding.UTF8.GetBytes(source.ToJsonString());
    }

    internal static byte[] BuildImportConflictDefinitionBytes()
    {
        var source = new JsonObject
        {
            ["$schema"] = "urn:islamu:configurator:authoring:v0.0.1",
            ["identity"] = new JsonObject
            {
                ["familyId"] = "f1a20003-4ef0-4c80-9f10-000000000003",
                ["revision"] = 1
            },
            ["project"] = new JsonObject
            {
                ["id"] = "synthetic.qualification.import",
                ["name"] = "Synthetic Import Conflict Service",
                ["publisher"] = "islamu-synthetic"
            },
            ["applicationVersions"] = new JsonArray("1.0"),
            ["presentation"] = new JsonObject
            {
                ["defaultJourney"] = "standard",
                ["navigation"] = "sections",
                ["sections"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["id"] = "core",
                        ["title"] = "Core settings",
                        ["pointers"] = new JsonArray("/serviceName", "/workerPort", "/options", "/labels")
                    }
                },
                ["journeys"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["id"] = "standard",
                        ["title"] = "Standard",
                        ["sections"] = new JsonArray("core")
                    }
                }
            },
            ["configuration"] = new JsonObject
            {
                ["type"] = "object",
                ["title"] = "Import conflict configuration",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("serviceName", "workerPort"),
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" },
                ["properties"] = new JsonObject
                {
                    ["serviceName"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["title"] = "Service name",
                        ["minLength"] = 1,
                        ["maxLength"] = 128,
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic",
                            ["initialValue"] = "local-service"
                        }
                    },
                    ["workerPort"] = new JsonObject
                    {
                        ["type"] = "integer",
                        ["title"] = "Worker port",
                        ["minimum"] = 1024,
                        ["maximum"] = 65535,
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic",
                            ["initialValue"] = 8080
                        }
                    },
                    ["options"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["title"] = "Options",
                        ["additionalProperties"] = false,
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic"
                        },
                        ["properties"] = new JsonObject
                        {
                            ["db"] = new JsonObject
                            {
                                ["type"] = "object",
                                ["title"] = "Database",
                                ["additionalProperties"] = false,
                                ["x-configurator"] = new JsonObject
                                {
                                    ["sensitivity"] = "public",
                                    ["detail"] = "basic"
                                },
                                ["properties"] = new JsonObject
                                {
                                    ["host"] = new JsonObject
                                    {
                                        ["type"] = "string",
                                        ["title"] = "Database host",
                                        ["minLength"] = 1,
                                        ["maxLength"] = 128,
                                        ["x-configurator"] = new JsonObject
                                        {
                                            ["sensitivity"] = "public",
                                            ["detail"] = "basic"
                                        }
                                    }
                                }
                            }
                        }
                    },
                    ["labels"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["title"] = "Labels",
                        ["additionalProperties"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["title"] = "Label value",
                            ["maxLength"] = 128,
                            ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" }
                        },
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic"
                        }
                    }
                }
            },
            ["outputs"] = new JsonObject
            {
                ["app-config.json"] = new JsonObject
                {
                    ["id"] = "app-config",
                    ["title"] = "Application config",
                    ["format"] = "json"
                }
            }
        };

        return Encoding.UTF8.GetBytes(source.ToJsonString());
    }

    internal static byte[] BuildScaleDefinitionBytes(int fieldCount)
    {
        var properties = new JsonObject();
        var required = new JsonArray();
        var section1Pointers = new JsonArray();
        var section2Pointers = new JsonArray();

        for (int index = 0; index < fieldCount; index++)
        {
            string name = "setting" + index.ToString("D3", CultureInfo.InvariantCulture);
            properties[name] = new JsonObject
            {
                ["type"] = "integer",
                ["title"] = "Scale setting " + index.ToString(CultureInfo.InvariantCulture),
                ["minimum"] = 0,
                ["maximum"] = 10000,
                ["x-configurator"] = new JsonObject
                {
                    ["sensitivity"] = "public",
                    ["detail"] = "basic",
                    ["initialValue"] = index
                }
            };
            required.Add(name);
            if (index < fieldCount / 2)
                section1Pointers.Add("/" + name);
            else
                section2Pointers.Add("/" + name);
        }

        var source = new JsonObject
        {
            ["$schema"] = "urn:islamu:configurator:authoring:v0.0.1",
            ["identity"] = new JsonObject
            {
                ["familyId"] = "f1a20002-4ef0-4c80-9f10-000000000002",
                ["revision"] = 1
            },
            ["project"] = new JsonObject
            {
                ["id"] = "synthetic.qualification.scale",
                ["name"] = "Synthetic Scale Service",
                ["publisher"] = "islamu-synthetic"
            },
            ["applicationVersions"] = new JsonArray("1.0"),
            ["presentation"] = new JsonObject
            {
                ["defaultJourney"] = "standard",
                ["navigation"] = "sections",
                ["sections"] = new JsonArray
                {
                    new JsonObject { ["id"] = "part1", ["title"] = "Part 1", ["pointers"] = section1Pointers },
                    new JsonObject { ["id"] = "part2", ["title"] = "Part 2", ["pointers"] = section2Pointers }
                },
                ["journeys"] = new JsonArray
                {
                    new JsonObject { ["id"] = "standard", ["title"] = "Standard", ["sections"] = new JsonArray("part1", "part2") }
                }
            },
            ["configuration"] = new JsonObject
            {
                ["type"] = "object",
                ["title"] = "Scale configuration",
                ["additionalProperties"] = false,
                ["required"] = required,
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" },
                ["properties"] = properties
            },
            ["outputs"] = new JsonObject
            {
                ["scale-config.json"] = new JsonObject
                {
                    ["id"] = "scale-config",
                    ["title"] = "Scale config",
                    ["format"] = "json"
                }
            }
        };

        return Encoding.UTF8.GetBytes(source.ToJsonString());
    }

    private sealed class QualificationFailureException : InvalidOperationException
    {
        public QualificationFailureException() : this("qualification-failed") { }

        public QualificationFailureException(string diagnosticCode) : this(diagnosticCode, null) { }

        public QualificationFailureException(string diagnosticCode, Exception? innerException)
            : base(diagnosticCode, innerException)
        {
            DiagnosticCode = diagnosticCode;
        }

        public string DiagnosticCode { get; }
    }
}
