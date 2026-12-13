namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.JSInterop;

internal sealed partial class BrowserWorkspaceLifecycleTests
{
    private static bool OnlyCurrentCopies(List<string> copies, int expected) =>
        copies.Count == expected && copies.All(copy =>
            copy.Contains("synthetic-current-credential", StringComparison.Ordinal) &&
            !copy.Contains("synthetic-retired-credential", StringComparison.Ordinal));

    [Test]
    public async Task StaleDeliveryIsRejectedEvenWhenTheCurrentCopyAlsoSucceeds()
    {
        List<string> deliveries = ["synthetic-current-credential", "synthetic-retired-credential"];
        await Assert.That(OnlyCurrentCopies(deliveries, 2)).IsFalse();
    }

    [Test]
    [Arguments(true, false, false)]
    [Arguments(true, true, false)]
    [Arguments(true, false, true)]
    [Arguments(false, false, false)]
    [Arguments(false, true, true)]
    public async Task ReconsentCannotResumeAHeldCopyOrEraseTheCurrentOutput(bool replace, bool fault, bool retiredFirst)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var policy = new LifecycleModule();
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var sink = new LifecycleModule { GateNextOpen = true };
        await using var sinkLifetime = sink.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<IJSRuntime>(new LifecycleJavascript(policy: policy, export: sink));
        Definition original = BrowserFixture.Definition;
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, original));
        await EnterPublicAnswersAsync().ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await PrepareSecretAsync("synthetic-retired-credential").ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task copying = CopyAsync();
        Task revoking = Task.CompletedTask;
        var revoked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        form.InputChanged += ObserveRevocation;
        try
        {
            await sink.OpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
            revoking = actions.Start(async () =>
                await BrowserFixture.SetSecretConsentAsync(component, enabled: false).ConfigureAwait(continueOnCapturedContext: true));
            await revoked.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(form.Snapshot().Values.ContainsKey("credential")).IsFalse();
            if (replace)
            {
                Definition replacement = BrowserFixture.Definition;
                await Assert.That(replacement.Digest).IsEqualTo(original.Digest);
                component.Render(parameters => parameters.Add(item => item.Definition, replacement));
                await EnterPublicAnswersAsync().ConfigureAwait(continueOnCapturedContext: true);
            }
            var current = component.FindComponents<ConfigurationField>()[0].Instance.Form;
            await Assert.That(ReferenceEquals(objA: form, objB: current)).IsEqualTo(!replace);
            await Assert.That(current.SessionPrivacy).IsEqualTo(DefinitionSessionPrivacy.BrowserNoSecrets);
            await PrepareSecretAsync("synthetic-current-credential").ConfigureAwait(continueOnCapturedContext: true);
            if (replace) await Assert.That(current.InputRevision).IsEqualTo(revision);
            if (!retiredFirst) await CopyAsync().ConfigureAwait(continueOnCapturedContext: true);
            if (fault) sink.OpenRelease.TrySetException(new JSException("synthetic-retired-fault"));
            else sink.OpenRelease.TrySetResult();
            await Task.WhenAll(copying, revoking).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(OnlyCurrentCopies(sink.Exposures, retiredFirst ? 0 : 1)).IsTrue();
            await Assert.That(current.Snapshot().Values["credential"].GetString() == "synthetic-current-credential").IsTrue();
            await Assert.That(component.Markup.Contains("synthetic-retired-", StringComparison.Ordinal)).IsFalse();
            await CopyAsync().ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(OnlyCurrentCopies(sink.Exposures, retiredFirst ? 1 : 2)).IsTrue();
        }
        finally
        {
            form.InputChanged -= ObserveRevocation;
            sink.OpenRelease.TrySetResult();
            await Task.WhenAll(copying, revoking).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        }

        void ObserveRevocation(object? sender, EventArgs args)
        {
            if (form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets) revoked.TrySetResult();
        }

        Task CopyAsync() => component.Find(".configuration-editor__artifact button").ClickAsync(new MouseEventArgs());

        async Task EnterPublicAnswersAsync()
        {
            await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
            await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "shared.test" }).ConfigureAwait(continueOnCapturedContext: true);
        }

        async Task PrepareSecretAsync(string credential)
        {
            await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
            await component.Find("[data-field='credential'] input").InputAsync(new() { Value = credential }).ConfigureAwait(continueOnCapturedContext: true);
            await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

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
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(javascript);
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
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(javascript);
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
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<IJSRuntime>(javascript);
        context.Services.AddSingleton(policy);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await Assert.That(component.Find("[data-startup-state]").GetAttribute("data-startup-state")).IsEqualTo("failed");
        await Assert.That(component.FindAll("input, select, textarea, .configuration-editor__controls, [data-workflow-step='prepare'], #prepare-draft")).IsEmpty();
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
    }
}
