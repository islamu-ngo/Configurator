using System.Text;
using Microsoft.Playwright;
using static Configurator.BrowserQualification.WorkspaceActions;

namespace Configurator.BrowserQualification;

internal static class WorkspaceChecks
{
    private const string AnswerCanary = "SYNTH-CANARY-ANS-9F2A";
    private const string SecretCanary = "SYNTH-CANARY-SEC-7C4E";
    private const string PrivateMapKeyCanary = "synthetic-private-map-key";

    internal static async Task CheckTypedPresenceAndOmissionAsync(IBrowserContext context, string baseOrigin, byte[] definitionBytes)
    {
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

    internal static async Task CheckSecretConsentAndHostedCustodyAsync(IBrowserContext context, string baseOrigin, byte[] definitionBytes)
    {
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

    internal static async Task CheckCompleteAndDraftOutputsAsync(IBrowserContext context, string baseOrigin, byte[] definitionBytes)
    {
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

    internal static async Task CheckNestedImportConflictsAsync(IBrowserContext context, string baseOrigin, byte[] definitionBytes)
    {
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

    internal static async Task CheckDeliberateRevealCopyDownloadAsync(IBrowserContext context, string baseOrigin, byte[] definitionBytes)
    {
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

    internal static async Task CheckInvalidEditFencingAsync(IBrowserContext context, string baseOrigin, byte[] definitionBytes)
    {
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

    internal static async Task CheckCustodySinkCanariesAsync(IBrowserContext context, string baseOrigin, byte[] definitionBytes)
    {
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
}
