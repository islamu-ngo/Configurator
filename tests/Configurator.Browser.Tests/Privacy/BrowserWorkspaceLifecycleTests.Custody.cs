namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Browser.Services;
using Configurator.Core.Definitions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.JSInterop;

internal sealed partial class BrowserWorkspaceLifecycleTests
{
    [Test]
    public async Task MissingCustodyPolicyCannotCreateAnAnswerWorkspace()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.RemoveAll<BrowserOfflinePolicy>();
        await Assert.That(() => context.Render<ConfigurationEditor>(
            parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition)))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task PendingPublicPreparationCannotReadAnswerImports()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var policyModule = new LifecycleModule { GateNextInitialize = true };
        await using var policyModuleLifetime = policyModule.ConfigureAwait(continueOnCapturedContext: true);
        var exportModule = new LifecycleModule();
        await using var exportModuleLifetime = exportModule.ConfigureAwait(continueOnCapturedContext: true);
        var javascript = new LifecycleJavascript(policy: policyModule, export: exportModule);
        var policy = new BrowserOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<IJSRuntime>(javascript);
        context.Services.AddSingleton(policy);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        try
        {
            await policyModule.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(component.Find("[data-startup-state]").GetAttribute("data-startup-state")).IsEqualTo("preparing");
            await Assert.That(component.FindAll("input, select, textarea, .configuration-editor__controls, [data-workflow-step='prepare'], #prepare-draft")).IsEmpty();
            using var input = new MemoryStream("""{"mode":"single","hostname":"pending-custody.test"}"""u8.ToArray());
            await component.InvokeAsync(() => component.Instance.LoadAsync(input)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(input.Position).IsEqualTo(0);
            await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
        }
        finally { policyModule.Release.TrySetResult(); }
    }

    [Test]
    [Arguments(false, true)]
    [Arguments(true, false)]
    public async Task RejectedPreparationOrCustodyCannotReadAnswerImports(bool appPrepared, bool accepted)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var policyModule = new LifecycleModule { AppPrepared = appPrepared, AcceptWorkspace = accepted };
        await using var policyModuleLifetime = policyModule.ConfigureAwait(continueOnCapturedContext: true);
        var exportModule = new LifecycleModule();
        await using var exportModuleLifetime = exportModule.ConfigureAwait(continueOnCapturedContext: true);
        var javascript = new LifecycleJavascript(policy: policyModule, export: exportModule);
        var policy = new BrowserOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<IJSRuntime>(javascript);
        context.Services.AddSingleton(policy);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await Assert.That(component.Find("[data-startup-state]").GetAttribute("data-startup-state")).IsEqualTo("failed");
        await Assert.That(component.FindAll("input, select, textarea, .configuration-editor__controls, [data-workflow-step='prepare'], #prepare-draft")).IsEmpty();
        using var input = new MemoryStream("""{"mode":"single","hostname":"rejected-custody.test"}"""u8.ToArray());
        await component.InvokeAsync(() => component.Instance.LoadAsync(input)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(input.Position).IsEqualTo(0);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
    }

    [Test]
    [Arguments(false, true)]
    [Arguments(true, false)]
    public async Task QueuedPreparationCannotBypassRejectedCustody(bool appPrepared, bool accepted)
    {
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        source["configuration"]!["properties"]!["mode"]!["x-configurator"]!["initialValue"] = "single";
        source["configuration"]!["properties"]!["hostname"]!["x-configurator"]!["initialValue"] = "blocked-preparation.test";
        source["requiredCapabilities"]!.AsArray().Add("values.initial");
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var policyModule = new LifecycleModule { AppPrepared = appPrepared, AcceptWorkspace = accepted };
        await using var policyModuleLifetime = policyModule.ConfigureAwait(continueOnCapturedContext: true);
        var exportModule = new LifecycleModule();
        await using var exportModuleLifetime = exportModule.ConfigureAwait(continueOnCapturedContext: true);
        var javascript = new LifecycleJavascript(policy: policyModule, export: exportModule);
        var policy = new BrowserOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<IJSRuntime>(javascript);
        context.Services.AddSingleton(policy);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await Assert.That(component.Find("[data-startup-state]").GetAttribute("data-startup-state")).IsEqualTo("failed");
        await Assert.That(component.FindAll("input, select, textarea, .configuration-editor__controls, [data-workflow-step='prepare'], #prepare-draft")).IsEmpty();
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
    }
}
