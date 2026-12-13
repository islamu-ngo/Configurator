using Microsoft.Playwright;
using static Configurator.BrowserQualification.WorkspaceActions;

namespace Configurator.BrowserQualification;

internal static class HostingChecks
{
    internal static async Task CheckBootAndPackageAsync(IBrowserContext context, string baseOrigin)
    {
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

    internal static async Task CheckSettingsAndExploreReloadsAsync(IPlaywright playwright, IBrowserContext context, string baseOrigin)
    {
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

    internal static async Task CheckOfflineRetryDeleteCapacityAsync(IBrowserContext context, string baseOrigin, byte[] definitionBytes)
    {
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

    internal static async Task CheckTwoTabUpdateSafetyAsync(IBrowserContext context, string baseOrigin, byte[] definitionBytes)
    {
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

    internal static async Task CheckHostHealthzHeadersAndMethodsAsync(IPlaywright playwright, string baseOrigin)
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
}
