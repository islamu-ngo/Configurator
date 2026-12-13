namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Browser.Layout;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed partial class BrowserWorkspaceLifecycleTests
{
    [Test]
    public async Task WarmedDiscoveryAndReviewCannotRestoreRevokedOutputOrHeldImport()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        Definition definition = BrowserFixture.Definition;
        var layout = context.Render<MainLayout>(parameters => parameters.Add(item => item.Body, builder =>
        {
            builder.OpenComponent<ConfigurationEditor>(0);
            builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), definition);
            builder.CloseComponent();
        }));
        var component = layout.FindComponent<ConfigurationEditor>();
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "retained.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='credential'] input").InputAsync(new ChangeEventArgs { Value = "synthetic-warmed-secret" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await layout.Find("#configuration-search").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-workflow-step='review']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-review-path]").Count).IsGreaterThan(0);
        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact").Count).IsEqualTo(1);
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        using var stream = new HeldReadStream("{\"mode\":\"single\",\"hostname\":\"retained.test\",\"credential\":\"synthetic-held-secret\"}"u8.ToArray());
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task reading = actions.Start(async () =>
            await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true));
        await stream.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            await BrowserFixture.SetSecretConsentAsync(component, enabled: false).ConfigureAwait(continueOnCapturedContext: true);
            await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
            await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
            await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
            await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "current.test" }).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { stream.Release.TrySetResult(); }
        await reading.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values.ContainsKey("credential")).IsFalse();
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("current.test");
        await Assert.That(component.Markup).DoesNotContain("synthetic-held-secret");
        await Assert.That(component.Markup).DoesNotContain("synthetic-warmed-secret");
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
    }

    [Test]
    public async Task RepeatedEmptyEnumSelectionFencesHeldSecretImport()
    {
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        source["configuration"]!["properties"]!["mode"]!["enum"]!.AsArray().Insert(0, JsonValue.Create(""));
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "retained.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        using var stream = new HeldReadStream("{\"mode\":\"\",\"hostname\":\"retained.test\",\"credential\":\"repeated-selection-canary\"}"u8.ToArray());
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task reading = actions.Start(async () =>
            await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true));
        await stream.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        try { await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "").ConfigureAwait(continueOnCapturedContext: true); }
        finally { stream.Release.TrySetResult(); }
        await reading.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='credential'] input").GetAttribute("value")).IsEqualTo("");
        await Assert.That(component.Markup).DoesNotContain("repeated-selection-canary");
    }

    [Test]
    [Arguments("invalid", false)]
    [Arguments("same-value", false)]
    [Arguments("denial", false)]
    [Arguments("denial", true)]
    public async Task EditOrDenialFencesSecretBearingReadCompletion(string transition, bool hasInFlightPrefix)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "retained.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        byte[] input = """{"mode":"single","hostname":"retained.test","credential":"late-import-canary"}"""u8.ToArray();
        using var stream = new HeldReadStream(input, hasInFlightPrefix ? input.Length - 2 : 0);
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task reading = actions.Start(async () =>
            await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true));
        try
        {
            await stream.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            if (hasInFlightPrefix)
                await Assert.That(stream.Captured.Span.IndexOf("late-import-canary"u8)).IsGreaterThanOrEqualTo(0);
            if (transition == "denial") await BrowserFixture.SetSecretConsentAsync(component, enabled: false).ConfigureAwait(continueOnCapturedContext: true);
            else await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = transition == "invalid" ? "invalid host" : "retained.test" }).ConfigureAwait(continueOnCapturedContext: true);
            if (hasInFlightPrefix)
            {
                // The held read has not reached its final cleanup.
                await Assert.That(stream.Captured.Span.IndexOfAnyExcept((byte)0)).IsEqualTo(-1);
            }
        }
        finally { stream.Release.TrySetResult(); }
        await reading.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        if (transition == "denial") await Assert.That(component.FindAll("[data-field='credential'] input")).IsEmpty();
        else await Assert.That(component.Find("[data-field='credential'] input").GetAttribute("value")).IsEqualTo("");
        await Assert.That(component.Find("[data-field='hostname'] input").GetAttribute("value")).IsEqualTo(transition == "invalid" ? "invalid host" : "retained.test");
        await Assert.That(component.Markup).DoesNotContain("late-import-canary");
        await Assert.That(stream.Captured.Span.IndexOfAnyExcept((byte)0)).IsEqualTo(-1);
    }

    [Test]
    public async Task DenialRetiresSecondPendingExportBeforeFirstCleanupCompletes()
    {
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        JsonNode second = source["artifacts"]![0]!.DeepClone();
        second["id"] = "second";
        second["fileName"] = "second.json";
        source["artifacts"]!.AsArray().Add(second);
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var policyModule = new LifecycleModule();
        await using var policyModuleLifetime = policyModule.ConfigureAwait(continueOnCapturedContext: true);
        var exportModule = new LifecycleModule();
        await using var exportModuleLifetime = exportModule.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<IJSRuntime>(new LifecycleJavascript(policy: policyModule, export: exportModule));
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "old.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='credential'] input").InputAsync(new() { Value = "second-artifact-canary" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await component.FindAll(".configuration-editor__artifact")[0].QuerySelector("button")!.ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        Task opening = Task.CompletedTask;
        Task denied = Task.CompletedTask;
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            exportModule.GateNextOpen = true;
            opening = actions.Start(async () =>
                await component.InvokeAsync(() => component.FindAll(".configuration-editor__artifact")[1].QuerySelector("button")!.ClickAsync(new MouseEventArgs())).ConfigureAwait(continueOnCapturedContext: true));
            await exportModule.OpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            exportModule.GateNextInvalidate = true;
            // Files exit starts cleanup; revocation must retire the bundle before that cleanup settles.
            await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
            denied = actions.Start(async () =>
                await component.InvokeAsync(() => BrowserFixture.SetSecretConsentAsync(component, enabled: false)).ConfigureAwait(continueOnCapturedContext: true));
            await exportModule.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            exportModule.OpenRelease.TrySetResult();
            await opening.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(exportModule.Exposures.Count).IsEqualTo(1);
            await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
        }
        finally
        {
            exportModule.OpenRelease.TrySetResult();
            exportModule.Release.TrySetResult();
            await Task.WhenAll(opening, denied).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    [Test]
    public async Task DenialClearsSecretsBeforeHeldCleanupAndPreservesCompetingPublicEdit()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var policyModule = new LifecycleModule();
        await using var policyModuleLifetime = policyModule.ConfigureAwait(continueOnCapturedContext: true);
        var exportModule = new LifecycleModule();
        await using var exportModuleLifetime = exportModule.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<IJSRuntime>(new LifecycleJavascript(policy: policyModule, export: exportModule));
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "old.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='credential'] input").InputAsync(new() { Value = "revoked-lifecycle-canary" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find(".configuration-editor__artifact button").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(exportModule.Exposures.Single()).Contains("revoked-lifecycle-canary");
        exportModule.GateNextInvalidate = true;
        // Keep the required Files-exit cleanup held while Configure revokes consent and accepts an edit.
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task denied = actions.Start(async () =>
            await component.InvokeAsync(() => BrowserFixture.SetSecretConsentAsync(component, enabled: false)).ConfigureAwait(continueOnCapturedContext: true));
        await exportModule.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "current.test" }).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(component.FindAll("[data-field='credential'] input")).IsEmpty();
            var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
            await Assert.That(form.Snapshot().Values.ContainsKey("credential")).IsFalse();
            await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
            await Assert.That(exportModule.HasOpenOutput).IsFalse();
        }
        finally
        {
            exportModule.Release.TrySetResult();
            await denied.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        }
        await BrowserFixture.PrepareAsync(component, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find(".configuration-editor__artifact button").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(exportModule.Exposures.Last()).Contains("current.test");
        await Assert.That(exportModule.Exposures.Last()).DoesNotContain("revoked-lifecycle-canary");
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("#secret-consent").HasAttribute("checked")).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OlderWorkspaceStartCannotUnlockOrDisableCurrentWorkspace(bool replaceDefinition)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var policyModule = new LifecycleModule();
        await using var policyModuleLifetime = policyModule.ConfigureAwait(continueOnCapturedContext: true);
        var exportModule = new LifecycleModule();
        await using var exportModuleLifetime = exportModule.ConfigureAwait(continueOnCapturedContext: true);
        var javascript = new LifecycleJavascript(policy: policyModule, export: exportModule);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<IJSRuntime>(javascript);
        context.Services.AddSingleton(policy);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        policyModule.GateNextBegin = true;
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task older = actions.Start(async () =>
            await component.InvokeAsync(component.Instance.BeginAsync).ConfigureAwait(continueOnCapturedContext: true));
        await policyModule.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        if (replaceDefinition) component.Render(parameters => parameters.Add(item => item.Definition, BrowserFixture.Revision(2)));
        else await component.InvokeAsync(component.Instance.BeginAsync).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(policy.IsWorkspaceActive).IsTrue();
        policyModule.Release.TrySetResult();
        await older.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(policy.IsWorkspaceActive).IsTrue();
        await Assert.That(policy.CanFetchDefinition).IsFalse();
        await Assert.That(component.Find(".configuration-editor__controls").HasAttribute("disabled")).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DelayedOldExportCleanupCannotEraseNewOutputOrResumeStalePreparation(bool failCleanup)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var policyModule = new LifecycleModule();
        await using var policyModuleLifetime = policyModule.ConfigureAwait(continueOnCapturedContext: true);
        var exportModule = new LifecycleModule();
        await using var exportModuleLifetime = exportModule.ConfigureAwait(continueOnCapturedContext: true);
        var javascript = new LifecycleJavascript(policy: policyModule, export: exportModule);
        context.Services.AddSingleton<IJSRuntime>(javascript);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "old.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find(".configuration-editor__artifact button").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        exportModule.GateNextInvalidate = true;
        exportModule.FailNextInvalidate = failCleanup;
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task older = actions.Start(async () =>
            await component.InvokeAsync(() => component.Find("#prepare-draft").ClickAsync(new MouseEventArgs())).ConfigureAwait(continueOnCapturedContext: true));
        await exportModule.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "current.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).Count().IsEqualTo(1);
        exportModule.Release.TrySetResult();
        await older.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).Count().IsEqualTo(1);
        await Assert.That(component.Find("[role=status]").GetAttribute("data-code")).IsEqualTo("preparation-ready");
        await component.Find(".configuration-editor__artifact button").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(exportModule.Exposures.Last()).Contains("current.test");
        await Assert.That(exportModule.Exposures.Last()).DoesNotContain("old.test");
        if (failCleanup)
        {
            await BrowserFixture.SelectPanelAsync(component, "review").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(component.Markup).Contains("output-cleanup-failed");
        }
        await Assert.That(component.Markup).DoesNotContain("cleanup-fault-canary");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OlderNavigationCleanupCannotReleaseSameEditorReplacement(bool replaceDefinition)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var policyModule = new LifecycleModule();
        await using var policyModuleLifetime = policyModule.ConfigureAwait(continueOnCapturedContext: true);
        var exportModule = new LifecycleModule();
        await using var exportModuleLifetime = exportModule.ConfigureAwait(continueOnCapturedContext: true);
        var javascript = new LifecycleJavascript(policy: policyModule, export: exportModule);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var navigation = new BrowserNavigationState();
        context.Services.AddSingleton<IJSRuntime>(javascript);
        context.Services.AddSingleton(policy);
        context.Services.AddSingleton(navigation);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "older-navigation.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find(".configuration-editor__artifact button").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        exportModule.GateNextInvalidate = true;
        bool? left = null;
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task leaving = actions.Start(async () =>
            await component.InvokeAsync(async () =>
            {
                left = await navigation.TryLeaveAsync(() => Task.FromResult(result: true)).ConfigureAwait(continueOnCapturedContext: true);
            }).ConfigureAwait(continueOnCapturedContext: true));
        try
        {
            await exportModule.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            if (replaceDefinition)
                component.Render(parameters => parameters.Add(item => item.Definition, BrowserFixture.Revision(2)));
            else
                await component.InvokeAsync(component.Instance.BeginAsync).ConfigureAwait(continueOnCapturedContext: true);
            await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
            await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
            await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "current-navigation.test" }).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(navigation.IsActive).IsTrue();
            await Assert.That(policy.IsWorkspaceActive).IsTrue();
        }
        finally
        {
            exportModule.Release.TrySetResult();
            await leaving.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        }
        await Assert.That(left).IsFalse();
        await Assert.That(navigation.IsActive).IsTrue();
        await Assert.That(policy.IsWorkspaceActive).IsTrue();
        await Assert.That(policy.CanFetchDefinition).IsFalse();
        await Assert.That(component.Find(".configuration-editor__controls").HasAttribute("disabled")).IsFalse();
        await Assert.That(component.Find("[data-field='hostname'] input").GetAttribute("value")).IsEqualTo("current-navigation.test");
        await Assert.That(component.Markup).DoesNotContain("older-navigation.test");
    }

    private sealed class HeldReadStream(byte[] bytes, int firstReadLength = 0) : MemoryStream(bytes)
    {
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Memory<byte> Captured { get; private set; }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Captured.IsEmpty)
            {
                Captured = buffer;
                if (firstReadLength > 0) return await base.ReadAsync(buffer[..firstReadLength], CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            }
            Started.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            return await base.ReadAsync(buffer, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    private sealed class LifecycleJavascript(LifecycleModule policy, LifecycleModule export) : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            object? result = identifier == "import" ? args![0]?.ToString() == "./pwa-lifecycle.js" ? policy : export : null;
            return ValueTask.FromResult(result is null ? default! : (TValue)result);
        }
    }

    private sealed class LifecycleModule : IJSObjectReference
    {
        internal bool AppPrepared { get; init; } = true;
        internal bool AcceptWorkspace { get; init; } = true;
        internal bool GateNextInitialize { get; set; }
        internal bool GateNextBegin { get; set; }
        internal bool GateNextInvalidate { get; set; }
        internal bool GateNextOpen { get; set; }
        internal bool FailNextInvalidate { get; set; }
        internal TaskCompletionSource OpenStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource OpenRelease { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Dictionary<string, (long Generation, byte[]? Bytes)> _sessions = new(StringComparer.Ordinal);
        internal List<string> Exposures { get; } = [];
        internal bool HasOpenOutput => _sessions.Values.Any(session => session.Bytes is not null);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);
        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "open" && GateNextOpen)
            {
                GateNextOpen = false;
                args = args!.ToArray();
                args[2] = ((byte[])args[2]!).ToArray();
                OpenStarted.TrySetResult();
                await OpenRelease.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            }
            if (identifier is "open" or "invalidate")
            {
                string id = (string)args![0]!;
                long generation = (long)args[1]!;
                _sessions.TryGetValue(id, out var previous);
                if (generation >= previous.Generation &&
                    !(identifier == "open" && generation == previous.Generation && previous.Bytes is not null))
                {
                    previous.Bytes?.AsSpan().Clear();
                    _sessions[id] = (generation, identifier == "open" ? ((byte[])args[2]!).ToArray() : null);
                }
            }
            if (identifier == "initialize" && GateNextInitialize ||
                identifier == "beginWorkspace" && GateNextBegin || identifier == "invalidate" && GateNextInvalidate)
            {
                GateNextInitialize = false;
                GateNextBegin = false;
                GateNextInvalidate = false;
                Started.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
                if (identifier == "invalidate" && FailNextInvalidate)
                {
                    FailNextInvalidate = false;
                    throw new InvalidOperationException("cleanup-fault-canary");
                }
            }
            bool exposed = false;
            if (identifier is "copy" or "download" or "reveal")
            {
                if (_sessions.TryGetValue((string)args![0]!, out var session)
                    && session.Generation == (long)args[1]! && session.Bytes is not null)
                {
                    Exposures.Add(Encoding.UTF8.GetString(session.Bytes));
                    exposed = true;
                }
            }
            object? result = identifier == "initialize" ? new BrowserOfflineState { AppPrepared = AppPrepared, OfflineReady = AppPrepared, Online = true }
                : identifier == "beginWorkspace" ? AcceptWorkspace
                : identifier is "copy" or "download" or "reveal" ? exposed : null;
            return result is null ? default! : (TValue)result;
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
