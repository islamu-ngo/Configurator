namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Browser.Layout;
using Configurator.Browser.Services;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.JSInterop;

public sealed class BrowserWorkspaceLifecycleTests
{
    [Test]
    public async Task MissingCustodyPolicyCannotCreateAnAnswerWorkspace()
    {
        await using var context = BrowserFixture.Context();
        context.Services.RemoveAll<BrowserOfflinePolicy>();
        await Assert.That(() => context.Render<ConfigurationEditor>(
            parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition)))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task PendingPublicPreparationCannotReadAnswerImports()
    {
        await using var context = BrowserFixture.Context();
        await using var policyModule = new LifecycleModule { GateNextInitialize = true };
        await using var exportModule = new LifecycleModule();
        var javascript = new LifecycleJavascript(policyModule, exportModule);
        await using var policy = new BrowserOfflinePolicy(javascript);
        context.Services.AddSingleton<IJSRuntime>(javascript);
        context.Services.AddSingleton(policy);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        try
        {
            await policyModule.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            await Assert.That(component.Find("[data-startup-state]").GetAttribute("data-startup-state")).IsEqualTo("preparing");
            await Assert.That(component.FindAll("input, select, textarea, .configuration-editor__controls, [data-workflow-step='prepare'], #prepare-draft")).IsEmpty();
            using var input = new MemoryStream("""{"mode":"single","hostname":"pending-custody.test"}"""u8.ToArray());
            await component.InvokeAsync(() => component.Instance.LoadAsync(input));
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
        await using var context = BrowserFixture.Context();
        await using var policyModule = new LifecycleModule { AppPrepared = appPrepared, AcceptWorkspace = accepted };
        await using var exportModule = new LifecycleModule();
        var javascript = new LifecycleJavascript(policyModule, exportModule);
        await using var policy = new BrowserOfflinePolicy(javascript);
        context.Services.AddSingleton<IJSRuntime>(javascript);
        context.Services.AddSingleton(policy);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await Assert.That(component.Find("[data-startup-state]").GetAttribute("data-startup-state")).IsEqualTo("failed");
        await Assert.That(component.FindAll("input, select, textarea, .configuration-editor__controls, [data-workflow-step='prepare'], #prepare-draft")).IsEmpty();
        using var input = new MemoryStream("""{"mode":"single","hostname":"rejected-custody.test"}"""u8.ToArray());
        await component.InvokeAsync(() => component.Instance.LoadAsync(input));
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
        await using var context = BrowserFixture.Context();
        await using var policyModule = new LifecycleModule { AppPrepared = appPrepared, AcceptWorkspace = accepted };
        await using var exportModule = new LifecycleModule();
        var javascript = new LifecycleJavascript(policyModule, exportModule);
        await using var policy = new BrowserOfflinePolicy(javascript);
        context.Services.AddSingleton<IJSRuntime>(javascript);
        context.Services.AddSingleton(policy);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await Assert.That(component.Find("[data-startup-state]").GetAttribute("data-startup-state")).IsEqualTo("failed");
        await Assert.That(component.FindAll("input, select, textarea, .configuration-editor__controls, [data-workflow-step='prepare'], #prepare-draft")).IsEmpty();
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
    }

    [Test]
    public async Task WarmedDiscoveryAndReviewCannotRestoreRevokedOutputOrHeldImport()
    {
        await using var context = BrowserFixture.Context();
        Definition definition = BrowserFixture.Definition;
        var layout = context.Render<MainLayout>(parameters => parameters.Add(item => item.Body, builder =>
        {
            builder.OpenComponent<ConfigurationEditor>(0);
            builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), definition);
            builder.CloseComponent();
        }));
        var component = layout.FindComponent<ConfigurationEditor>();
        await BrowserFixture.NotifyChoiceAsync(component, "mode", "single");
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "retained.test" });
        await BrowserFixture.SetSecretConsentAsync(component, true);
        await component.Find("[data-field='credential'] input").InputAsync(new ChangeEventArgs { Value = "synthetic-warmed-secret" });
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await layout.Find("#configuration-search").ClickAsync(new MouseEventArgs());
        await component.Find("[data-workflow-step='review']").ClickAsync(new MouseEventArgs());
        await Assert.That(component.FindAll("[data-review-path]").Count).IsGreaterThan(0);
        await BrowserFixture.PrepareAsync(component, draft: false);
        await Assert.That(component.FindAll(".configuration-editor__artifact").Count).IsEqualTo(1);
        await BrowserFixture.SelectPanelAsync(component, "configure");
        using var stream = new HeldReadStream("{\"mode\":\"single\",\"hostname\":\"retained.test\",\"credential\":\"synthetic-held-secret\"}"u8.ToArray());
        Task reading = component.InvokeAsync(() => component.Instance.LoadAsync(stream));
        await stream.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            await BrowserFixture.SetSecretConsentAsync(component, false);
            await BrowserFixture.SelectPanelAsync(component, "prepare");
            await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
            await BrowserFixture.SelectPanelAsync(component, "configure");
            await BrowserFixture.SetSecretConsentAsync(component, true);
            await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "current.test" });
        }
        finally { stream.Release.TrySetResult(); }
        await reading.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(form.Snapshot().Values.ContainsKey("credential")).IsFalse();
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("current.test");
        await Assert.That(component.Markup).DoesNotContain("synthetic-held-secret");
        await Assert.That(component.Markup).DoesNotContain("synthetic-warmed-secret");
        await BrowserFixture.SelectPanelAsync(component, "prepare");
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
    }

    [Test]
    public async Task RepeatedEmptyEnumSelectionFencesHeldSecretImport()
    {
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        source["configuration"]!["properties"]!["mode"]!["enum"]!.AsArray().Insert(0, JsonValue.Create(""));
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        await using var context = BrowserFixture.Context();
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await BrowserFixture.NotifyChoiceAsync(component, "mode", "");
        component.Find("[data-field='hostname'] input").Input("retained.test");
        await BrowserFixture.SetSecretConsentAsync(component, true);
        using var stream = new HeldReadStream("{\"mode\":\"\",\"hostname\":\"retained.test\",\"credential\":\"repeated-selection-canary\"}"u8.ToArray());
        Task reading = component.InvokeAsync(() => component.Instance.LoadAsync(stream));
        await stream.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try { await BrowserFixture.NotifyChoiceAsync(component, "mode", ""); }
        finally { stream.Release.TrySetResult(); }
        await reading.WaitAsync(TimeSpan.FromSeconds(5));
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
        await using var context = BrowserFixture.Context();
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        component.Find("[data-field='hostname'] input").Input("retained.test");
        await BrowserFixture.SetSecretConsentAsync(component, true);
        byte[] input = """{"mode":"single","hostname":"retained.test","credential":"late-import-canary"}"""u8.ToArray();
        using var stream = new HeldReadStream(input, firstReadLength: hasInFlightPrefix ? input.Length - 2 : 0);
        Task reading = component.InvokeAsync(() => component.Instance.LoadAsync(stream));
        try
        {
            await stream.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (hasInFlightPrefix)
                await Assert.That(stream.Captured.Span.IndexOf("late-import-canary"u8)).IsGreaterThanOrEqualTo(0);
            if (transition == "denial") await BrowserFixture.SetSecretConsentAsync(component, false);
            else component.Find("[data-field='hostname'] input").Input(transition == "invalid" ? "invalid host" : "retained.test");
            if (hasInFlightPrefix)
            {
                // The held read has not reached its final cleanup.
                await Assert.That(stream.Captured.Span.IndexOfAnyExcept((byte)0)).IsEqualTo(-1);
            }
        }
        finally { stream.Release.TrySetResult(); }
        await reading.WaitAsync(TimeSpan.FromSeconds(5));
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
        await using var context = BrowserFixture.Context();
        await using var policyModule = new LifecycleModule();
        await using var exportModule = new LifecycleModule();
        context.Services.AddSingleton<IJSRuntime>(new LifecycleJavascript(policyModule, exportModule));
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await BrowserFixture.NotifyChoiceAsync(component, "mode", "single");
        component.Find("[data-field='hostname'] input").Input("old.test");
        await BrowserFixture.SetSecretConsentAsync(component, true);
        component.Find("[data-field='credential'] input").Input("second-artifact-canary");
        await BrowserFixture.PrepareAsync(component, draft: false);
        await component.FindAll(".configuration-editor__artifact")[0].QuerySelector("button")!.ClickAsync(new MouseEventArgs());
        Task opening = Task.CompletedTask;
        Task denied = Task.CompletedTask;
        try
        {
            exportModule.GateNextOpen = true;
            opening = component.InvokeAsync(() => component.FindAll(".configuration-editor__artifact")[1].QuerySelector("button")!.ClickAsync(new MouseEventArgs()));
            await exportModule.OpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            exportModule.GateNextInvalidate = true;
            // Files exit starts cleanup; revocation must retire the bundle before that cleanup settles.
            await BrowserFixture.SelectPanelAsync(component, "configure");
            denied = component.InvokeAsync(() => BrowserFixture.SetSecretConsentAsync(component, false));
            await exportModule.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            exportModule.OpenRelease.TrySetResult();
            await opening.WaitAsync(TimeSpan.FromSeconds(5));
            await Assert.That(exportModule.Exposures.Count).IsEqualTo(1);
            await BrowserFixture.SelectPanelAsync(component, "prepare");
            await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
        }
        finally
        {
            exportModule.OpenRelease.TrySetResult();
            exportModule.Release.TrySetResult();
            await Task.WhenAll(opening, denied).WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Test]
    public async Task DenialClearsSecretsBeforeHeldCleanupAndPreservesCompetingPublicEdit()
    {
        await using var context = BrowserFixture.Context();
        await using var policyModule = new LifecycleModule();
        await using var exportModule = new LifecycleModule();
        context.Services.AddSingleton<IJSRuntime>(new LifecycleJavascript(policyModule, exportModule));
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.NotifyChoiceAsync(component, "mode", "single");
        component.Find("[data-field='hostname'] input").Input("old.test");
        await BrowserFixture.SetSecretConsentAsync(component, true);
        component.Find("[data-field='credential'] input").Input("revoked-lifecycle-canary");
        await BrowserFixture.PrepareAsync(component, draft: false);
        component.Find(".configuration-editor__artifact button").Click();
        await Assert.That(exportModule.Exposures.Single()).Contains("revoked-lifecycle-canary");
        exportModule.GateNextInvalidate = true;
        // Keep the required Files-exit cleanup held while Configure revokes consent and accepts an edit.
        await BrowserFixture.SelectPanelAsync(component, "configure");
        Task denied = component.InvokeAsync(() => BrowserFixture.SetSecretConsentAsync(component, false));
        await exportModule.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            component.Find("[data-field='hostname'] input").Input("current.test");
            await Assert.That(component.FindAll("[data-field='credential'] input")).IsEmpty();
            var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
            await Assert.That(form.Snapshot().Values.ContainsKey("credential")).IsFalse();
            await BrowserFixture.SelectPanelAsync(component, "prepare");
            await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
            await Assert.That(exportModule.HasOpenOutput).IsFalse();
        }
        finally
        {
            exportModule.Release.TrySetResult();
            await denied.WaitAsync(TimeSpan.FromSeconds(5));
        }
        await BrowserFixture.PrepareAsync(component, draft: true);
        component.Find(".configuration-editor__artifact button").Click();
        await Assert.That(exportModule.Exposures.Last()).Contains("current.test");
        await Assert.That(exportModule.Exposures.Last()).DoesNotContain("revoked-lifecycle-canary");
        await BrowserFixture.SelectPanelAsync(component, "configure");
        await Assert.That(component.Find("#secret-consent").HasAttribute("checked")).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OlderWorkspaceStartCannotUnlockOrDisableCurrentWorkspace(bool replaceDefinition)
    {
        await using var context = BrowserFixture.Context();
        await using var policyModule = new LifecycleModule();
        await using var exportModule = new LifecycleModule();
        var javascript = new LifecycleJavascript(policyModule, exportModule);
        await using var policy = new BrowserOfflinePolicy(javascript);
        context.Services.AddSingleton<IJSRuntime>(javascript);
        context.Services.AddSingleton(policy);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        policyModule.GateNextBegin = true;
        Task older = component.InvokeAsync(component.Instance.BeginAsync);
        await policyModule.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (replaceDefinition) component.Render(parameters => parameters.Add(item => item.Definition, BrowserFixture.Revision(2)));
        else await component.InvokeAsync(component.Instance.BeginAsync);
        await Assert.That(policy.IsWorkspaceActive).IsTrue();
        policyModule.Release.TrySetResult();
        await older.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(policy.IsWorkspaceActive).IsTrue();
        await Assert.That(policy.CanFetchDefinition).IsFalse();
        await Assert.That(component.Find(".configuration-editor__controls").HasAttribute("disabled")).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DelayedOldExportCleanupCannotEraseNewOutputOrResumeStalePreparation(bool failCleanup)
    {
        await using var context = BrowserFixture.Context();
        await using var policyModule = new LifecycleModule();
        await using var exportModule = new LifecycleModule();
        var javascript = new LifecycleJavascript(policyModule, exportModule);
        context.Services.AddSingleton<IJSRuntime>(javascript);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.NotifyChoiceAsync(component, "mode", "single");
        component.Find("[data-field='hostname'] input").Input("old.test");
        await BrowserFixture.PrepareAsync(component, draft: true);
        component.Find(".configuration-editor__artifact button").Click();
        exportModule.GateNextInvalidate = true;
        exportModule.FailNextInvalidate = failCleanup;
        Task older = component.InvokeAsync(() => component.Find("#prepare-draft").ClickAsync(new MouseEventArgs()));
        await exportModule.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await BrowserFixture.SelectPanelAsync(component, "configure");
        component.Find("[data-field='hostname'] input").Input("current.test");
        await BrowserFixture.PrepareAsync(component, draft: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).Count().IsEqualTo(1);
        exportModule.Release.TrySetResult();
        await older.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(component.FindAll(".configuration-editor__artifact")).Count().IsEqualTo(1);
        await Assert.That(component.Find("[role=status]").GetAttribute("data-code")).IsEqualTo("preparation-ready");
        component.Find(".configuration-editor__artifact button").Click();
        await Assert.That(exportModule.Exposures.Last()).Contains("current.test");
        await Assert.That(exportModule.Exposures.Last()).DoesNotContain("old.test");
        if (failCleanup)
        {
            await BrowserFixture.SelectPanelAsync(component, "review");
            await Assert.That(component.Markup).Contains("output-cleanup-failed");
        }
        await Assert.That(component.Markup).DoesNotContain("cleanup-fault-canary");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OlderNavigationCleanupCannotReleaseSameEditorReplacement(bool replaceDefinition)
    {
        await using var context = BrowserFixture.Context();
        await using var policyModule = new LifecycleModule();
        await using var exportModule = new LifecycleModule();
        var javascript = new LifecycleJavascript(policyModule, exportModule);
        await using var policy = new BrowserOfflinePolicy(javascript);
        var navigation = new BrowserNavigationState();
        context.Services.AddSingleton<IJSRuntime>(javascript);
        context.Services.AddSingleton(policy);
        context.Services.AddSingleton(navigation);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.NotifyChoiceAsync(component, "mode", "single");
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "older-navigation.test" });
        await BrowserFixture.PrepareAsync(component, draft: true);
        await component.Find(".configuration-editor__artifact button").ClickAsync(new MouseEventArgs());
        exportModule.GateNextInvalidate = true;
        bool? left = null;
        Task leaving = component.InvokeAsync(async () =>
        {
            left = await navigation.TryLeaveAsync(() => Task.FromResult(true));
        });
        try
        {
            await exportModule.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            if (replaceDefinition)
                component.Render(parameters => parameters.Add(item => item.Definition, BrowserFixture.Revision(2)));
            else
                await component.InvokeAsync(component.Instance.BeginAsync);
            await BrowserFixture.SelectPanelAsync(component, "configure");
            await BrowserFixture.NotifyChoiceAsync(component, "mode", "single");
            await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "current-navigation.test" });
            await Assert.That(navigation.IsActive).IsTrue();
            await Assert.That(policy.IsWorkspaceActive).IsTrue();
        }
        finally
        {
            exportModule.Release.TrySetResult();
            await leaving.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        }
        await Assert.That(left).IsFalse();
        await Assert.That(navigation.IsActive).IsTrue();
        await Assert.That(policy.IsWorkspaceActive).IsTrue();
        await Assert.That(policy.CanFetchDefinition).IsFalse();
        await Assert.That(component.Find(".configuration-editor__controls").HasAttribute("disabled")).IsFalse();
        await Assert.That(component.Find("[data-field='hostname'] input").GetAttribute("value")).IsEqualTo("current-navigation.test");
        await Assert.That(component.Markup).DoesNotContain("older-navigation.test");
    }

    [Test]
    public async Task ComparisonWithoutAnswersKeepsCustodyUntilConfirmedNavigation()
    {
        await using var context = BrowserFixture.Context();
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.SetSecretConsentAsync(component, true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        using var input = new MemoryStream("""{"mode":"single","hostname":"compared.test","credential":"synthetic-navigation-secret"}"""u8.ToArray());
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import");
        await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "compare" });
        await component.InvokeAsync(() => component.Instance.LoadAsync(input));
        var comparison = form.ImportComparison;
        var navigation = context.Services.GetRequiredService<BrowserNavigationState>();
        await Assert.That(comparison).IsNotNull();
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
        await Assert.That(navigation.IsActive).IsTrue();

        bool left = true;
        await component.InvokeAsync(async () => left = await navigation.TryLeaveAsync(() => Task.FromResult(false)));
        await Assert.That(left).IsFalse();
        await Assert.That(ReferenceEquals(form.ImportComparison, comparison)).IsTrue();
        await component.InvokeAsync(async () => left = await navigation.TryLeaveAsync(() => Task.FromResult(true)));

        await Assert.That(left).IsTrue();
        await Assert.That(form.ImportComparison).IsNull();
        await Assert.That(navigation.IsActive).IsFalse();
        await Assert.That(context.Services.GetRequiredService<BrowserOfflinePolicy>().IsWorkspaceActive).IsFalse();
        await Assert.That(component.Markup).DoesNotContain("synthetic-navigation-secret");
    }

    [Test]
    [Arguments("purpose")]
    [Arguments("artifact")]
    [Arguments("cancel")]
    [Arguments("clear")]
    [Arguments("replace")]
    [Arguments("navigate")]
    [Arguments("dispose")]
    public async Task WorkspaceTransitionsRetireHeldComparisonBeforeLateRead(string transition)
    {
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        JsonNode second = source["artifacts"]![0]!.DeepClone();
        second["id"] = "second";
        second["fileName"] = "second.json";
        source["artifacts"]!.AsArray().Add(second);
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        await using var context = BrowserFixture.Context();
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await BrowserFixture.SetSecretConsentAsync(component, true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        using var stream = new HeldReadStream("""{"mode":"single","hostname":"late.test","credential":"synthetic-retired-comparison"}"""u8.ToArray());
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import");
        await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "compare" });
        await component.Find("#import-artifact").ChangeAsync(new ChangeEventArgs { Value = definition.Preparation.Artifacts[0].Id });
        Task reading = component.InvokeAsync(() => component.Instance.LoadAsync(stream));
        await stream.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            switch (transition)
            {
                case "purpose":
                    await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "fill" });
                    break;
                case "artifact":
                    await component.Find("#import-artifact").ChangeAsync(new ChangeEventArgs { Value = "second" });
                    break;
                case "cancel":
                    await component.Find("[data-action='cancel-import-comparison']").ClickAsync(new MouseEventArgs());
                    break;
                case "clear":
                    await BrowserFixture.SelectPanelAsync(component, "prepare");
                    await component.Find("#clear-workspace").ClickAsync(new MouseEventArgs());
                    break;
                case "replace":
                    component.Render(parameters => parameters.Add(item => item.Definition, BrowserFixture.Revision(2)));
                    break;
                case "navigate":
                    await component.InvokeAsync(() => context.Services.GetRequiredService<BrowserNavigationState>()
                        .TryLeaveAsync(() => Task.FromResult(true)));
                    break;
                case "dispose":
                    await component.InvokeAsync(() => component.Instance.DisposeAsync().AsTask());
                    break;
            }
            await Assert.That(form.ImportComparison).IsNull();
        }
        finally { stream.Release.TrySetResult(); }
        await reading.WaitAsync(TimeSpan.FromSeconds(5));

        await Assert.That(form.ImportComparison).IsNull();
        await Assert.That(stream.Captured.ToArray().All(value => value == 0)).IsTrue();
        if (transition != "dispose")
        {
            await Assert.That(component.FindAll("[data-import-comparison]")).IsEmpty();
            await Assert.That(component.Markup).DoesNotContain("synthetic-retired-comparison");
        }
    }

    [Test]
    public async Task ReplacedReadAndOldReportCallbacksCannotChangeTheNewestComparison()
    {
        await using var context = BrowserFixture.Context();
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.SetSecretConsentAsync(component, true);
        using var first = new MemoryStream("""{"mode":"single","hostname":"first.test","credential":"synthetic-first-secret"}"""u8.ToArray());
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import");
        await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "compare" });
        await component.InvokeAsync(() => component.Instance.LoadAsync(first));
        var review = component.FindComponent<ConfigurationImportReview>().Instance;
        var form = review.Form;
        var oldReport = form.ImportComparison!;
        var staleAdoption = review.FillFields;
        var staleClear = review.Clear;
        using var older = new HeldReadStream("""{"mode":"single","hostname":"older.test","credential":"synthetic-older-secret"}"""u8.ToArray());
        Task reading = component.InvokeAsync(() => component.Instance.LoadAsync(older));
        await older.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        DefinitionImportFacts? newest = null;
        try
        {
            using var current = new MemoryStream("""{"mode":"single","hostname":"newest.test","credential":"synthetic-newest-secret"}"""u8.ToArray());
            await component.InvokeAsync(() => component.Instance.LoadAsync(current));
            newest = form.ImportComparison;
            await Assert.That(newest).IsNotNull();
            await component.InvokeAsync(() => staleAdoption.InvokeAsync(oldReport));
            await component.InvokeAsync(() => staleClear.InvokeAsync(oldReport));
            await Assert.That(ReferenceEquals(form.ImportComparison, newest)).IsTrue();
            await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
        }
        finally { older.Release.TrySetResult(); }
        await reading.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(ReferenceEquals(form.ImportComparison, newest)).IsTrue();
        await Assert.That(older.Captured.ToArray().All(value => value == 0)).IsTrue();
        await component.Find("[data-action='adopt-import-comparison']").ClickAsync(new MouseEventArgs());
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("newest.test");
        await Assert.That(component.Markup).DoesNotContain("synthetic-older-secret");
        await Assert.That(component.Markup).DoesNotContain("synthetic-first-secret");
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
                if (firstReadLength > 0) return await base.ReadAsync(buffer[..firstReadLength], CancellationToken.None);
            }
            Started.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            return await base.ReadAsync(buffer, CancellationToken.None);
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
                await OpenRelease.Task.WaitAsync(TimeSpan.FromSeconds(5));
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
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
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
            object? result = identifier == "initialize" ? new BrowserOfflineState(AppPrepared, AppPrepared, true)
                : identifier == "beginWorkspace" ? AcceptWorkspace
                : identifier is "copy" or "download" or "reveal" ? exposed : null;
            return result is null ? default! : (TValue)result;
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
