namespace Configurator.Browser.Tests;

using System.Text;
using Bunit;
using Configurator.Browser.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

public sealed class EnvSchemaWorkspaceTests
{
    [Test]
    [Arguments("en", "ltr", "docker-run")]
    [Arguments("ar", "rtl", "compose")]
    public async Task SelectedSchemaOpensWithoutPackedAuthority(string locale, string direction, string dialect)
    {
        var registry = new BrowserDefinitionRegistry([BrowserFixture.Definition]);
        var before = registry.Current;
        await using var context = BrowserFixture.Context(registry);
        var page = context.Render<Open>(parameters => parameters
            .AddCascadingValue((locale, direction)));
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        await page.InvokeAsync(() => navigation.NavigateTo("open"));
        string uri = navigation.Uri;
        await page.Find("#choose-env-schema").ClickAsync(new());
        await SelectAsync(page, dialect, "# synthetic-source-comment\n# @public\nLABEL=\n");

        await Assert.That(page.Find("[data-env-workspace]").GetAttribute("dir")).IsEqualTo(direction);
        await Assert.That(page.Find("[data-env-dialect]").TextContent.Trim()).IsEqualTo(dialect);
        await Assert.That(page.FindAll("[data-env-disclosure]").Count).IsEqualTo(2);
        await Assert.That(page.FindAll("#load-public-source, [data-action='retain-definition'], [data-task-card='profile'], [data-digest-disclosure], #definition-share-link, [data-artifact-copy], [data-artifact-reveal]")).IsEmpty();
        await Assert.That(page.Markup).DoesNotContain("synthetic-source-comment");
        await Assert.That(navigation.Uri).IsEqualTo(uri);
        await Assert.That(ReferenceEquals(before, registry.Current)).IsTrue();
        await Assert.That(context.JSInterop.Invocations.Any(call => call.Identifier is
            "fetchDefinition" or "retainDefinition" or "copyDefinitionLink" or "set"
            || call.Arguments.Any(arg => arg is string path &&
                (path.Contains("profile-worker", StringComparison.Ordinal) || path.Contains("synthetic-source-comment", StringComparison.Ordinal))))).IsFalse();
    }

    [Test]
    public async Task WrongFormatAndPackedPickerDoNotOpenAsStandalone()
    {
        await using var context = BrowserFixture.Context();
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("open");
        var page = context.Render<Open>();
        await page.Find("#choose-env-schema").ClickAsync(new());
        await SelectAsync(page, "docker-run", "# synthetic-refusal-comment\nLABEL=\n", "wrong.json");
        await Assert.That(page.Find("[data-env-open-status]").GetAttribute("data-code")).IsEqualTo("env-file-format");
        await Assert.That(page.FindAll("[data-env-workspace]")).IsEmpty();
        await Assert.That(page.Markup).DoesNotContain("synthetic-refusal-comment");

        await page.Find("[data-env-back]").ClickAsync(new());
        var packed = page.FindComponents<InputFile>().Single(item => Equals(item.Instance.AdditionalAttributes?["id"], "definition-file"));
        await page.InvokeAsync(() => packed.UploadFiles(InputFileContent.CreateFromText("LABEL=", "selected.env.schema")));
        await Assert.That(page.FindAll("[data-env-workspace]")).IsEmpty();
        await Assert.That(page.FindAll("[data-code='source-format-invalid']").Count).IsEqualTo(1);
    }

    [Test]
    public async Task CheckingASecretDeferredDraftKeepsPublicAnswersEditableWithoutDownload()
    {
        await using var context = BrowserFixture.Context();
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("open");
        var page = context.Render<Open>();
        await page.Find("#choose-env-schema").ClickAsync(new());
        await SelectAsync(page, "docker-run", "# @public\nLABEL=\nTOKEN=randomHex(32)\n");
        await page.Find("[data-field='LABEL'] input").InputAsync(new ChangeEventArgs { Value = "draft-before" });
        await Assert.That(page.Find("[data-env-prepare]").HasAttribute("disabled")).IsTrue();
        await page.Find("[data-env-draft]").ClickAsync(new());
        await Assert.That(page.FindAll("[data-env-download]")).IsEmpty();
        await page.Find("[data-field='LABEL'] input").InputAsync(new ChangeEventArgs { Value = "draft-after" });
        await Assert.That(page.Find("[data-field='LABEL'] input").GetAttribute("value")).IsEqualTo("draft-after");
    }

    internal static async Task SelectAsync(IRenderedComponent<Open> page, string dialect, string contents, string name = "selected.env.schema")
    {
        await page.Find("#env-schema-dialect").ChangeAsync(new ChangeEventArgs { Value = dialect });
        var picker = page.FindComponents<InputFile>().Single(item => Equals(item.Instance.AdditionalAttributes?["id"], "env-schema-file"));
        await page.InvokeAsync(() => picker.UploadFiles(InputFileContent.CreateFromBinary(Encoding.UTF8.GetBytes(contents), name)));
    }
}
