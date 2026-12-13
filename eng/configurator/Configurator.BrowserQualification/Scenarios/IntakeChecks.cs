using System.Text;
using Microsoft.Playwright;
using static Configurator.BrowserQualification.KeyboardChecks;
using static Configurator.BrowserQualification.WorkspaceActions;

namespace Configurator.BrowserQualification;

internal static class IntakeChecks
{
    internal static async Task<IPage> OpenStandaloneQualificationPageAsync(IBrowserContext context, string origin)
    {
        await context.RouteAsync("**/*", route => Uri.TryCreate(route.Request.Url, UriKind.Absolute, out Uri? uri)
            && uri.GetLeftPart(UriPartial.Authority) == origin ? route.ContinueAsync() : route.AbortAsync()).ConfigureAwait(continueOnCapturedContext: false);
        IPage page = await context.NewPageAsync().ConfigureAwait(continueOnCapturedContext: false);
        await page.GotoAsync(origin + "/open").ConfigureAwait(continueOnCapturedContext: false);
        await page.Locator("#choose-env-schema").WaitForAsync().ConfigureAwait(continueOnCapturedContext: false);
        return page;
    }

    internal static async Task CheckStandaloneNativeRemedyAsync(IBrowserContext context, string origin)
    {
        const string project = """
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"d6788869-273c-4d44-b969-d8a54f6a9caf","revision":1},
             "project":{"id":"example.project","name":"Project"},"applicationVersions":["1"],
             "includes":[{"path":"./synthetic-fragment.yml"}],
             "configuration":{"type":"object","additionalProperties":false,"properties":{"host":{"type":"string"}}},
             "outputs":{"config.json":{"format":"json"}}}
            """;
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

    internal static async Task CheckDefinitionAdmissionAsync(IBrowserContext context, string baseOrigin, byte[] definitionBytes)
    {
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

    internal static async Task CheckScaleDefinitionAdmissionAsync(IBrowserContext context, string baseOrigin, byte[] scaleDefinitionBytes)
    {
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
}
