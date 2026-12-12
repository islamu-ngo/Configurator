namespace Configurator.Browser.Tests;

using System.Text;
using Bunit;
using Configurator.Browser.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

internal sealed class EnvSchemaWorkspaceTests
{
    [Test]
    [Arguments("en", "ltr", "docker-run")]
    [Arguments("ar", "rtl", "compose")]
    public async Task SelectedSchemaOpensWithoutPackedAuthority(string locale, string direction, string dialect)
    {
        var registry = new BrowserDefinitionRegistry([BrowserFixture.Definition]);
        var before = registry.Current;
        var context = BrowserFixture.Context(registry);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var page = context.Render<Open>(parameters => parameters
            .AddCascadingValue((locale, direction)));
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        await page.InvokeAsync(() => navigation.NavigateTo("open")).ConfigureAwait(continueOnCapturedContext: true);
        string uri = navigation.Uri;
        await page.Find("#choose-env-schema").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await SelectAsync(page, dialect: dialect, contents: "# synthetic-source-comment\n# @public\nLABEL=\n").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(page.Find("[data-env-workspace]").GetAttribute("dir")).IsEqualTo(direction);
        await Assert.That(page.Find("[data-env-dialect]").TextContent.Trim()).IsEqualTo(dialect);
        await Assert.That(page.FindAll("[data-env-disclosure]").Count).IsEqualTo(2);
        await Assert.That(page.FindAll("#load-public-source, [data-action='retain-definition'], [data-task-card='profile'], [data-digest-disclosure], #definition-share-link, [data-artifact-copy], [data-artifact-reveal]")).IsEmpty();
        await Assert.That(page.Markup).DoesNotContain("synthetic-source-comment");
        await Assert.That(navigation.Uri).IsEqualTo(uri);
        await Assert.That(ReferenceEquals(objA: before, objB: registry.Current)).IsTrue();
        await Assert.That(context.JSInterop.Invocations.Any(call => call.Identifier is
            "fetchDefinition" or "retainDefinition" or "copyDefinitionLink" or "set"
            || call.Arguments.Any(arg => arg is string path &&
                (path.Contains("profile-worker", StringComparison.Ordinal) || path.Contains("synthetic-source-comment", StringComparison.Ordinal))))).IsFalse();
    }

    [Test]
    public async Task WrongFormatAndPackedPickerDoNotOpenAsStandalone()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("open");
        var page = context.Render<Open>();
        await page.Find("#choose-env-schema").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await SelectAsync(page, dialect: "docker-run", contents: "# synthetic-refusal-comment\nLABEL=\n", name: "wrong.json").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(page.Find("[data-env-open-status]").GetAttribute("data-code")).IsEqualTo("env-file-format");
        await Assert.That(page.FindAll("[data-env-workspace]")).IsEmpty();
        await Assert.That(page.Markup).DoesNotContain("synthetic-refusal-comment");

        await page.Find("[data-env-back]").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        var packed = page.FindComponents<InputFile>().Single(item => Equals(objA: item.Instance.AdditionalAttributes?["id"], objB: "definition-file"));
        await page.InvokeAsync(() => packed.UploadFiles(InputFileContent.CreateFromText(fileContent: "LABEL=", fileName: "selected.env.schema"))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(page.FindAll("[data-env-workspace]")).IsEmpty();
        await Assert.That(page.FindAll("[data-code='source-format-invalid']").Count).IsEqualTo(1);
    }

    [Test]
    public async Task CheckingASecretDeferredDraftKeepsPublicAnswersEditableWithoutDownload()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("open");
        var page = context.Render<Open>();
        await page.Find("#choose-env-schema").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await SelectAsync(page, dialect: "docker-run", contents: "# @public\nLABEL=\nTOKEN=randomHex(32)\n").ConfigureAwait(continueOnCapturedContext: true);
        await page.Find("[data-field='LABEL'] input").InputAsync(new ChangeEventArgs { Value = "draft-before" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(page.Find("[data-env-prepare]").HasAttribute("disabled")).IsTrue();
        await page.Find("[data-env-draft]").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(page.FindAll("[data-env-download]")).IsEmpty();
        await page.Find("[data-field='LABEL'] input").InputAsync(new ChangeEventArgs { Value = "draft-after" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(page.Find("[data-field='LABEL'] input").GetAttribute("value")).IsEqualTo("draft-after");
    }

    internal static async Task SelectAsync(IRenderedComponent<Open> page, string dialect, string contents, string name = "selected.env.schema")
    {
        await page.Find("#env-schema-dialect").ChangeAsync(new ChangeEventArgs { Value = dialect }).ConfigureAwait(continueOnCapturedContext: true);
        var picker = page.FindComponents<InputFile>().Single(item => Equals(objA: item.Instance.AdditionalAttributes?["id"], objB: "env-schema-file"));
        await page.InvokeAsync(() => picker.UploadFiles(InputFileContent.CreateFromBinary(Encoding.UTF8.GetBytes(contents), name))).ConfigureAwait(continueOnCapturedContext: true);
    }
}
