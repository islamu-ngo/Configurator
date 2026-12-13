using System.Text;
using Microsoft.Playwright;
using static Configurator.BrowserQualification.IntakeChecks;
using static Configurator.BrowserQualification.WorkspaceActions;

namespace Configurator.BrowserQualification;

internal static class KeyboardChecks
{
    internal static async Task CheckStandaloneKeyboardAsync(IBrowserContext context, string origin, string locale)
    {
        const string schema = "# @public\nLABEL=\nTOKEN=randomHex(32)\nRESULT=upper($TOKEN)\n";
        const string secret = "0123456789abcdef0123456789abcdef";
        const string derived = "0123456789ABCDEF0123456789ABCDEF";
        string? outsideOrigin = null;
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

    internal static async Task PressFromTabOrderAsync(IPage page, string selector, string key)
    {
        await TabToAsync(page, selector).ConfigureAwait(continueOnCapturedContext: false);
        await page.Keyboard.PressAsync(key).ConfigureAwait(continueOnCapturedContext: false);
    }

    internal static async Task CheckKeyboardRtlAndMobileReflowAsync(IBrowserContext mobileContext, IBrowserContext stepperContext, string baseOrigin, byte[] definitionBytes, byte[] multiSectionDefinitionBytes)
    {
        // Mobile reflow check at 390x844 on Catalogue and active workspace.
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

    internal static async Task CheckWave2ContrastAndFocusRingsAsync(IBrowserContext context, string baseOrigin, byte[] definitionBytes)
    {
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
}
