namespace Configurator.Browser.Tests;

using Bunit;
using Configurator.Browser.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

internal sealed class BrowserSourceEntryTests
{
    [Test]
    public async Task LocalSelectionSurvivesDelayedPublicLinkAndAnnouncesOnce()
    {
        var registry = new BrowserDefinitionRegistry([]);
        var context = BrowserFixture.Context(registry);
        await using var lifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var pwa = context.JSInterop.SetupModule("./pwa-lifecycle.js");
        pwa.Setup<BrowserOfflineState>("initialize").SetResult(new() { AppPrepared = true, OfflineReady = true, Online = true });
        pwa.Setup<string[]>("retainedDigests").SetResult([]);
        var source = context.JSInterop.SetupModule("./js/browser-definition-source.js");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = source.Setup<byte[]>("fetchDefinition", _ => entered.TrySetResult());
        var page = context.Render<Open>();
        await page.Find("#source-url").InputAsync(new() { Value = "https://publisher.example/definition.json" }).ConfigureAwait(continueOnCapturedContext: true);
        Task loading = page.Find("#load-public-source").ClickAsync(new MouseEventArgs());
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await page.Find("[data-action='cancel-source-load']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(BrowserDefinitionSourceTests.AuthoringJson);
        await page.InvokeAsync(() => page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(bytes, "local.json")))
            .ConfigureAwait(continueOnCapturedContext: true);
        var local = registry.Current.Definitions.Single();
        await page.InvokeAsync(() => pending.SetResult(BrowserFixture.Definition.CanonicalBytes.ToArray())).ConfigureAwait(continueOnCapturedContext: true);
        await loading.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(registry.Current.Definitions.Single().Digest).IsEqualTo(local.Digest);
        await Assert.That(page.Find("[data-digest-disclosure] code").TextContent).IsEqualTo(local.Digest.Value);
        await Assert.That(page.FindAll("[role=status]").Single().GetAttribute("data-code")).IsEqualTo("source-admitted");
        await Assert.That(page.FindAll("#definition-share-link, .configuration-editor")).IsEmpty();
        await Assert.That(pending.Invocations.Single().Arguments[0]).IsEqualTo("https://publisher.example/definition.json");
    }

    [Test]
    public async Task ExplicitOutputLinkOpensOnlyAfterPublicDefinitionAdmission()
    {
        var context = BrowserFixture.Context(new BrowserDefinitionRegistry([]));
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var pwa = context.JSInterop.SetupModule("./pwa-lifecycle.js");
        pwa.Setup<BrowserOfflineState>("initialize").SetResult(new() { AppPrepared = true, OfflineReady = true, Online = true });
        pwa.Setup<string[]>("retainedDigests").SetResult([]);
        var source = context.JSInterop.SetupModule("./js/browser-definition-source.js");
        var pending = source.Setup<byte[]>("fetchDefinition", _ => true);
        string entry = BrowserFixture.Definition.EntryPoints[0];
        context.Services.GetRequiredService<NavigationManager>().NavigateTo(
            "open#src=https%3A%2F%2Fpublisher.example%2Fdefinition.json&entry=" + Uri.EscapeDataString(entry));
        var page = context.Render<Open>();
        await Assert.That(pending.Invocations).Count().IsEqualTo(1);
        await Assert.That(page.FindAll(".configuration-editor")).IsEmpty();
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.OnMarkupUpdated += (_, _) =>
        {
            if (page.FindAll(".configuration-editor").Count == 1) opened.TrySetResult();
        };
        await page.InvokeAsync(() => pending.SetResult(BrowserFixture.Definition.CanonicalBytes.ToArray())).ConfigureAwait(continueOnCapturedContext: true);
        await opened.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task SourceInputsHaveConnectedLabelsAndFormatHelp()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton(policy);
        var page = context.Render<Open>();
        foreach (string id in new[] { "definition-file", "source-url" })
        {
            var input = page.Find("#" + id);
            await Assert.That(page.Find($"label[for='{id}']").TextContent.Length > 0).IsTrue();
            string description = input.GetAttribute("aria-describedby")!;
            await Assert.That(page.Find("#" + description).TextContent.Length > 0).IsTrue();
        }
        await Assert.That(page.Find("#definition-file").GetAttribute("accept")).IsEqualTo(".json,.yaml,.yml,application/json,application/yaml,text/yaml");
        await Assert.That(page.Find("#source-url").GetAttribute("type")).IsEqualTo("url");
        await Assert.That(page.FindAll("h1")).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments("source.json", false)]
    [Arguments("source.yaml", true)]
    [Arguments("source.yml", true)]
    public async Task LocalSourcePickerAdmitsBeforeWorkspaceAndRestoresFocus(string name, bool yaml)
    {
        var registry = new BrowserDefinitionRegistry([]);
        var context = BrowserFixture.Context(registry);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton(policy);
        var page = context.Render<Open>();
        var input = page.FindComponent<InputFile>();
        InputFile original = input.Instance;
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(yaml ? BrowserDefinitionSourceTests.AuthoringYaml : BrowserDefinitionSourceTests.AuthoringJson);
        await page.InvokeAsync(() => input.UploadFiles(InputFileContent.CreateFromBinary(bytes, name))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(page.Find("[role=status]").GetAttribute("data-code")).IsEqualTo("source-admitted");
        await Assert.That(page.FindAll(".configuration-editor")).IsEmpty();
        await Assert.That(System.Text.Encoding.UTF8.GetString(registry.Current.Definitions.Single().CanonicalBytes.Span))
            .DoesNotContain("synthetic-local-comment-not-retained");
        await Assert.That(ReferenceEquals(objA: original, objB: page.FindComponent<InputFile>().Instance)).IsFalse();
        await Assert.That(context.JSInterop.Invocations.Any(call => call.Identifier == "Blazor._internal.domWrapper.focus")).IsTrue();
        await Assert.That(context.JSInterop.Invocations.Any(call => call.Identifier is "fetchDefinition" or "retainDefinition")).IsFalse();
    }

    [Test]
    [Arguments("invalid.yaml")]
    [Arguments("invalid.txt")]
    public async Task InvalidLocalSourceLeavesPickerAvailableWithValueFreeStatus(string name)
    {
        var context = BrowserFixture.Context(new BrowserDefinitionRegistry([]));
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton(policy);
        var page = context.Render<Open>();
        var input = page.FindComponent<InputFile>();
        await page.InvokeAsync(() => input.UploadFiles(InputFileContent.CreateFromBinary("synthetic-private-invalid-source"u8.ToArray(), name))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(page.FindAll(".configuration-editor")).IsEmpty();
        await Assert.That(page.FindAll("[data-code=source-admitted]")).IsEmpty();
        await Assert.That(page.Find("[role=status]").TextContent).DoesNotContain("synthetic-private");
        await Assert.That(page.Find("#definition-file").HasAttribute("disabled")).IsFalse();
    }

    [Test]
    public async Task PublicUrlEntryAdmitsDefinitionAndSharesOnlyPinnedMetadata()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var pwa = context.JSInterop.SetupModule("./pwa-lifecycle.js");
        pwa.Setup<BrowserOfflineState>("initialize").SetResult(new() { AppPrepared = true, OfflineReady = true, Online = true });
        pwa.Setup<string[]>("retainedDigests").SetResult([]);
        var source = context.JSInterop.SetupModule("./js/browser-definition-source.js");
        source.Setup<byte[]>("fetchDefinition", _ => true).SetResult(BrowserFixture.Definition.CanonicalBytes.ToArray());
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton(policy);
        var page = context.Render<Open>();
        await page.Find("#source-url").InputAsync(new() { Value = "https://publisher.example/definition.json" }).ConfigureAwait(continueOnCapturedContext: true);
        await page.Find("#load-public-source").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        string link = page.Find("#definition-share-link").GetAttribute("value")!;
        var uri = new Uri(link);
        BrowserDefinitionPointer pointer = BrowserDefinitionPointer.Parse(fragment: uri.Fragment, query: uri.Query);
        await Assert.That(pointer.Digest).IsEqualTo(BrowserFixture.Definition.Digest.Value);
        await Assert.That(pointer.Source.AbsoluteUri).IsEqualTo("https://publisher.example/definition.json");
        await Assert.That(page.FindAll("[data-field='hostname'] input")).IsEmpty();
        await Assert.That(uri.Query).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task PrivateUrlCanaryRejectsWithoutEchoAndKeepsLocalUploadAvailable()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton(policy);
        var page = context.Render<Open>();
        await page.Find("#source-url").InputAsync(new() { Value = "https://publisher.example/definition.json?token=synthetic-private-canary" }).ConfigureAwait(continueOnCapturedContext: true);
        await page.Find("#load-public-source").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(page.Find("[role=status]").TextContent).DoesNotContain("synthetic-private-canary");
        await Assert.That(page.Find("[role=status]").GetAttribute("data-code")).IsEqualTo("source-invalid");
        await Assert.That(page.FindAll("#definition-file")).Count().IsEqualTo(1);
        await Assert.That(page.FindAll("#definition-share-link")).IsEmpty();
        await Assert.That(context.JSInterop.Invocations.Any(call => call.Identifier == "Blazor._internal.domWrapper.focus")).IsTrue();
    }
}
