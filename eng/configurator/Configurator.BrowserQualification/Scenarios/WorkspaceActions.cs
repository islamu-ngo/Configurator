using Microsoft.Playwright;

namespace Configurator.BrowserQualification;

internal static class WorkspaceActions
{
    internal static async Task UploadDefinitionAsync(IPage page, string fileName, byte[] definitionBytes)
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

    internal static async Task FillFieldInputAsync(IPage page, string fieldPath, string value)
    {
        ILocator input = page.Locator($"[data-field='{fieldPath}'] input").First;
        await input.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await input.FillAsync(value).ConfigureAwait(continueOnCapturedContext: false);
        await input.DispatchEventAsync("change").ConfigureAwait(continueOnCapturedContext: false);
    }

    internal static async Task EnsureNestedHostEditableAsync(IPage page)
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

    internal static async Task EnsureTrustPrivacyOpenAsync(IPage page)
    {
        ILocator consentCheckbox = page.Locator("#secret-consent");
        if (await consentCheckbox.IsVisibleAsync().ConfigureAwait(continueOnCapturedContext: false))
            return;

        await page.Locator("header.workspace-header [data-workspace-consent-chip]").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        await consentCheckbox.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
    }

    internal static async Task OpenImportUtilityAsync(IPage page)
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

    internal static async Task SwitchWorkspaceLocaleAsync(IPage page, string locale)
    {
        await page.Locator("[data-action='toggle-language-picker']").ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
        ILocator option = page.Locator($"[data-locale='{locale}']");
        await option.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(continueOnCapturedContext: false);
        await option.ClickAsync().ConfigureAwait(continueOnCapturedContext: false);
    }

    internal static void Require(bool condition, string diagnosticCode)
    {
        if (!condition)
            throw new QualificationFailureException(diagnosticCode);
    }

    internal sealed class QualificationFailureException : InvalidOperationException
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
