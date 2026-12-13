namespace Configurator.Browser.Tests;

using System.Text;
using Bunit;
using Configurator.Browser.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

internal sealed class EnvSchemaWorstBreakTests
{
    private const string Source = """
        # @public
        LABEL=
        TOKEN=randomHex(32)
        RESULT=upper($TOKEN)
        """;
    private const string Canary = "0123456789abcdef0123456789abcdef";

    [Test]
    public async Task ReopeningWithADifferentDialectDiscardsConsentAndAnswers()
    {
        var context = BrowserFixture.Context(new BrowserDefinitionRegistry([]));
        await using var lifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("open");
        var page = context.Render<Open>();
        await page.Find("#choose-env-schema").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await EnvSchemaWorkspaceTests.SelectAsync(page, dialect: "docker-run", contents: Source).ConfigureAwait(continueOnCapturedContext: true);
        await EnterAnswersAsync(page).ConfigureAwait(continueOnCapturedContext: true);
        await page.Find("[data-env-replace]").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await EnvSchemaWorkspaceTests.SelectAsync(page, dialect: "compose", contents: Source).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(page.Find("[data-env-dialect]").TextContent.Trim()).IsEqualTo("compose");
        await Assert.That(page.Find("#env-schema-consent").HasAttribute("checked")).IsFalse();
        await Assert.That(page.Find("[data-env-prepare]").HasAttribute("disabled")).IsTrue();
        await Assert.That(page.Markup).DoesNotContain(Canary);
        await Assert.That(page.Markup).DoesNotContain("synthetic-label");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task HeldPreparationCannotPublishAfterRevocationOrSameContentReopen(bool replace)
    {
        var context = BrowserFixture.Context(new BrowserDefinitionRegistry([]));
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var rendering = context.JSInterop.SetupModule("./js/configuration-rendering.js");
        var yield = rendering.SetupVoid("nextTask", _ => true).SetVoidResult();
        var bridge = context.JSInterop.SetupModule("./js/browser-artifacts.js");
        string? output = null;
        var opened = bridge.SetupVoid("open", call =>
        {
            output = Encoding.UTF8.GetString((byte[])call.Arguments[2]!);
            return true;
        }).SetVoidResult();
        var download = bridge.Setup<bool>("download", _ => true).SetResult(result: true);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("open");
        var page = context.Render<Open>();
        await page.Find("#choose-env-schema").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);

        await EnvSchemaWorkspaceTests.SelectAsync(page, dialect: "docker-run", contents: Source).ConfigureAwait(continueOnCapturedContext: true);
        await EnterAnswersAsync(page).ConfigureAwait(continueOnCapturedContext: true);
        int beforePreparation = yield.Invocations.Count;
        await page.Find("[data-env-prepare]").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        int yieldsInPreparation = yield.Invocations.Count - beforePreparation;
        await Assert.That(yieldsInPreparation).IsGreaterThan(0);
        await page.Find("[data-env-download]").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        var bytes = (byte[])opened.Invocations.Single().Arguments[2]!;
        await Assert.That(output).Contains("RESULT=0123456789ABCDEF0123456789ABCDEF\n");
        await Assert.That(download.Invocations).Count().IsEqualTo(1);
        await Assert.That(bytes.All(value => value == 0)).IsTrue();

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int observed = 0;
        var pending = rendering.SetupVoid("nextTask", _ =>
        {
            if (++observed != yieldsInPreparation) return false;
            started.TrySetResult();
            return true;
        });
        Task preparing = page.Find("[data-env-prepare]").ClickAsync(new());
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            if (replace)
            {
                await page.Find("[data-env-replace]").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
                await EnvSchemaWorkspaceTests.SelectAsync(page, dialect: "docker-run", contents: Source).ConfigureAwait(continueOnCapturedContext: true);
            }
            else
            {
                await page.Find("#env-schema-consent").ChangeAsync(new ChangeEventArgs { Value = false }).ConfigureAwait(continueOnCapturedContext: true);
            }
        }
        finally
        {
            pending.SetVoidResult();
            await preparing.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        }

        await Assert.That(page.FindAll("[data-env-download]")).IsEmpty();
        await Assert.That(page.Find("#env-schema-consent").HasAttribute("checked")).IsFalse();
        await Assert.That(page.Markup).DoesNotContain(Canary);
        await Assert.That(page.Markup).DoesNotContain("0123456789ABCDEF0123456789ABCDEF");
        if (replace)
            await Assert.That(page.Find("[data-field='LABEL'] input").GetAttribute("value")).IsNotEqualTo("synthetic-label");
        else
            await Assert.That(page.Find("[data-field='LABEL'] input").GetAttribute("value")).IsEqualTo("synthetic-label");
        await Assert.That(download.Invocations).Count().IsEqualTo(1);
        await Assert.That(opened.Invocations).Count().IsEqualTo(1);
    }

    private static async Task EnterAnswersAsync(IRenderedComponent<Open> page)
    {
        await page.Find("#env-schema-consent").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
        await page.Find("[data-field='LABEL'] input").InputAsync(new ChangeEventArgs { Value = "synthetic-label" }).ConfigureAwait(continueOnCapturedContext: true);
        await page.Find("[data-field='TOKEN'] input").InputAsync(new ChangeEventArgs { Value = Canary }).ConfigureAwait(continueOnCapturedContext: true);
    }
}
