namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed class BrowserExportLifecycleTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RetirementCannotReplayOrClaimAnAlreadyDispatchedCopy(bool fault)
    {
        var javascript = new GatedJavascript();
        var module = new RecordingModule { HoldDispatchedCopy = true };
        await using var moduleLifetime = module.ConfigureAwait(continueOnCapturedContext: true);
        javascript.Release.SetResult(module);
        var export = new BrowserArtifactExport(javascript);
        await using var exportLifetime = export.ConfigureAwait(continueOnCapturedContext: true);
        export.SetOutput("synthetic-dispatched"u8.ToArray());
        Task<bool> copying = export.CopyAsync();
        await module.Dispatched.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        Task retirement = export.DisposeAsync().AsTask();
        try
        {
            await Assert.That(module.Deliveries.SequenceEqual(["synthetic-dispatched"])).IsTrue();
            await Assert.That(module.OpeningBytes!.All(value => value == 0)).IsTrue();
            await Assert.That(export.HasOutput).IsFalse();
            await Assert.That(retirement.IsCompleted).IsFalse();
            if (fault) module.CopyRelease.TrySetException(new JSException("synthetic-dispatch-fault"));
        }
        finally { module.CopyRelease.TrySetResult(); }
        await Assert.That(await copying.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await retirement.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await export.CopyAsync().ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(module.Deliveries.SequenceEqual(["synthetic-dispatched"])).IsTrue();
        await Assert.That(module.Disposed).IsTrue();
    }

    [Test]
    public async Task GuidedPanelExitThenRevokeFencesHeldExport()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var javascript = new GatedJavascript(context.JSInterop.JSRuntime);
        var module = new RecordingModule { HoldOpening = true };
        await using var moduleLifetime = module.ConfigureAwait(continueOnCapturedContext: true);
        javascript.Release.TrySetResult(module);
        context.Services.AddSingleton<IJSRuntime>(javascript);
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "retained.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='credential'] input").InputAsync(new() { Value = "synthetic-panel-secret" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;
        await component.Find("[data-workflow-step='prepare']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#prepare-complete").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        Task copying = component.Find(".configuration-editor__artifact button").ClickAsync(new MouseEventArgs());
        await module.OpeningStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        Task revoking = Task.CompletedTask;
        var revoked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void ObserveRevocation(object? sender, EventArgs args)
        {
            if (form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets) revoked.TrySetResult();
        }
        form.InputChanged += ObserveRevocation;
        DefinitionFormModel? replacement = null;
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            await component.Find("[data-workflow-step='configure']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(module.OpeningBytes!.All(value => value == 0)).IsTrue();
            await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
            await Assert.That(form.InputRevision).IsEqualTo(revision);
            await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("retained.test");
            await component.Find("[data-workflow-step='prepare']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(component.FindAll(".configuration-editor__artifact").Count).IsEqualTo(1);
            await component.Find("[data-workflow-step='configure']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
            revoking = actions.Start(async () =>
                await BrowserFixture.SetSecretConsentAsync(component, enabled: false).ConfigureAwait(continueOnCapturedContext: true));
            await revoked.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(form.Snapshot().Values.ContainsKey("credential")).IsFalse();
            await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("retained.test");
            JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
            source["revision"] = 2;
            Definition newer = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
            component.Render(parameters => parameters.Add(item => item.Definition, newer));
            await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
            await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "replacement.test" }).ConfigureAwait(continueOnCapturedContext: true);
            replacement = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        }
        finally
        {
            form.InputChanged -= ObserveRevocation;
            module.OpeningRelease.TrySetResult();
            await Task.WhenAll(copying, revoking).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        }
        await Assert.That(module.ExposureCount).IsEqualTo(0);
        await Assert.That(module.ReleaseCount).IsEqualTo(1);
        await Assert.That(replacement!.Snapshot().Values.ContainsKey("credential")).IsFalse();
        await Assert.That(replacement.Snapshot().Values["hostname"].GetString()).IsEqualTo("replacement.test");
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
        await Assert.That(component.Markup).DoesNotContain("synthetic-panel-secret");
        await Assert.That(component.Find("[role=status]").GetAttribute("data-code")).IsNotEqualTo("copied");
    }

    [Test]
    public async Task RemountRevocationAndReplacementFenceHeldExportAndRenderedSecretInput()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.ComponentFactories.Add<ConfigurationField, BrowserCredentialEntryTests.EmittedInputField>();
        var javascript = new GatedJavascript(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(javascript);
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        source["presentation"] = JsonNode.Parse("""
            {
              "defaultJourney": "sections",
              "navigation": "sections",
              "sections": [
                {"id":"general","title":"General","pointers":["/mode","/replicas","/hostname"]},
                {"id":"private","title":"Private access","pointers":["/credential"]}
              ],
              "journeys": [
                {"id":"sections","title":"Sections","sections":["general","private"]}
              ]
            }
            """);
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, definition));
        await component.Find("#configuration-detail").ChangeAsync(new ChangeEventArgs { Value = "advanced" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "retained.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SectionNavigation(context, component).Find("[data-section='private']").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='credential'] input").InputAsync(new() { Value = "synthetic-remount-secret" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        var captured = component.FindComponents<BrowserCredentialEntryTests.EmittedInputField>()
            .Single(item => item.Instance.Path.SequenceEqual(["credential"]));
        ConfigurationField retired = captured.Instance;
        object callback = captured.Instance.CaptureInput();
        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact").Count).IsEqualTo(1);
        Task copying = component.Find(".configuration-editor__artifact button").ClickAsync(new MouseEventArgs());
        await javascript.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        var module = new RecordingModule();
        await using var moduleLifetime = module.ConfigureAwait(continueOnCapturedContext: true);
        DefinitionFormModel? replacement = null;
        try
        {
            await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
            await BrowserFixture.SectionNavigation(context, component).Find("[data-section='general']").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(component.FindAll("[data-field='credential'] input")).IsEmpty();
            await BrowserFixture.SectionNavigation(context, component).Find("[data-section='private']").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
            var remounted = component.FindComponents<BrowserCredentialEntryTests.EmittedInputField>()
                .Single(item => item.Instance.Path.SequenceEqual(["credential"]));
            await Assert.That(ReferenceEquals(objA: retired, objB: remounted.Instance)).IsFalse();
            await Assert.That(component.Find("[data-field='credential'] input").GetAttribute("value"))
                .IsEqualTo("synthetic-remount-secret");
            await BrowserFixture.SetSecretConsentAsync(component, enabled: false).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(form.Snapshot().Values.ContainsKey("credential")).IsFalse();
            await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
            source["revision"] = 2;
            Definition newer = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
            component.Render(parameters => parameters.Add(item => item.Definition, newer));
            await component.Find("#configuration-detail").ChangeAsync(new ChangeEventArgs { Value = "advanced" }).ConfigureAwait(continueOnCapturedContext: true);
            replacement = component.FindComponents<ConfigurationField>()[0].Instance.Form;
            await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "replacement.test" }).ConfigureAwait(continueOnCapturedContext: true);
            await component.InvokeAsync(() => callback switch
            {
                EventCallback<ChangeEventArgs> typed => typed.InvokeAsync(new ChangeEventArgs { Value = "synthetic-stale-remount-input" }),
                EventCallback untyped => untyped.InvokeAsync(new ChangeEventArgs { Value = "synthetic-stale-remount-input" }),
                MulticastDelegate handler => new EventCallbackWorkItem(handler).InvokeAsync(new ChangeEventArgs { Value = "synthetic-stale-remount-input" }),
                _ => throw new InvalidOperationException("input-handler-missing")
            }).ConfigureAwait(continueOnCapturedContext: true);
            await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
            await BrowserFixture.SectionNavigation(context, component).Find("[data-section='private']").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { javascript.Release.TrySetResult(module); }
        await copying.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(module.PrivateOpeningCount).IsEqualTo(0);
        await Assert.That(replacement!.Snapshot().Values.ContainsKey("credential")).IsFalse();
        await Assert.That(replacement.Snapshot().Values["hostname"].GetString()).IsEqualTo("replacement.test");
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='credential'] input").GetAttribute("value")).IsEqualTo("");
        await Assert.That(component.Markup).DoesNotContain("synthetic-remount-secret");
        await Assert.That(component.Markup).DoesNotContain("synthetic-stale-remount-input");
    }

    [Test]
    public async Task RetiredOpenedSessionIsReleasedExactlyOnce()
    {
        var javascript = new GatedJavascript();
        var module = new RecordingModule();
        await using var moduleLifetime = module.ConfigureAwait(continueOnCapturedContext: true);
        javascript.Release.TrySetResult(module);
        var export = new BrowserArtifactExport(javascript);
        await using var exportLifetime = export.ConfigureAwait(continueOnCapturedContext: true);
        export.SetOutput("synthetic-retired-export"u8.ToArray());
        _ = await export.CopyAsync().ConfigureAwait(continueOnCapturedContext: true);
        await export.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
        await export.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(module.RegistrationCount).IsEqualTo(1);
        await Assert.That(module.ReleaseCount).IsEqualTo(1);
        await Assert.That(module.Disposed).IsTrue();
    }

    [Test]
    public async Task DisposalRevokesBytesBeforeHeldOpeningSettlesAndThenReleasesSession()
    {
        var javascript = new GatedJavascript();
        var module = new RecordingModule { HoldOpening = true };
        await using var moduleLifetime = module.ConfigureAwait(continueOnCapturedContext: true);
        javascript.Release.TrySetResult(module);
        var export = new BrowserArtifactExport(javascript);
        await using var exportLifetime = export.ConfigureAwait(continueOnCapturedContext: true);
        export.SetOutput("synthetic-held-opening"u8.ToArray());
        Task<bool> exposure = export.CopyAsync();
        await module.OpeningStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        Task retirement = export.DisposeAsync().AsTask();
        try
        {
            await Assert.That(export.HasOutput).IsFalse();
            await Assert.That(module.OpeningBytes!.All(value => value == 0)).IsTrue();
            await Assert.That(retirement.IsCompleted).IsFalse();
            await Assert.That(module.ReleaseCount).IsEqualTo(0);
        }
        finally { module.OpeningRelease.TrySetResult(); }
        await Assert.That(await exposure.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await retirement.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(module.ReleaseCount).IsEqualTo(1);
        await Assert.That(module.Disposed).IsTrue();
    }

    [Test]
    public async Task CleanupFaultStillDisposesModuleAndCannotExposeRetiredBytes()
    {
        var javascript = new GatedJavascript();
        var module = new RecordingModule();
        await using var moduleLifetime = module.ConfigureAwait(continueOnCapturedContext: true);
        javascript.Release.TrySetResult(module);
        var export = new BrowserArtifactExport(javascript);
        await using var exportLifetime = export.ConfigureAwait(continueOnCapturedContext: true);
        export.SetOutput("cleanup-export-canary"u8.ToArray());
        _ = await export.CopyAsync().ConfigureAwait(continueOnCapturedContext: true);
        module.FailInvalidation = true;
        await Assert.That(() => export.DisposeAsync().AsTask()).Throws<InvalidOperationException>();
        await Assert.That(module.Disposed).IsTrue();
        await Assert.That(export.HasOutput).IsFalse();
        await Assert.That(await export.CopyAsync().ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(module.PrivateOpeningCount).IsEqualTo(1);
    }

    [Test]
    public async Task PreparingNeverInvokesBrowserAndInvalidationRemovesPrivateBytes()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var export = new BrowserArtifactExport(context.JSInterop.JSRuntime);
        await using var exportLifetime = export.ConfigureAwait(continueOnCapturedContext: true);
        byte[] source = Encoding.UTF8.GetBytes("synthetic-secret-canary");
        export.SetOutput(source);
        source.AsSpan().Clear();
        await Assert.That(export.HasOutput).IsTrue();
        await Assert.That(context.JSInterop.Invocations.Count).IsEqualTo(0);
        await export.InvalidateAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(export.HasOutput).IsFalse();
        await Assert.That(context.JSInterop.Invocations.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task InvalidationOrDisposalFencesLateJavascriptImportBeforePrivateExposure(bool dispose)
    {
        var javascript = new GatedJavascript();
        var export = new BrowserArtifactExport(javascript);
        await using var exportLifetime = export.ConfigureAwait(continueOnCapturedContext: true);
        export.SetOutput(Encoding.UTF8.GetBytes("synthetic-late-export-canary"));
        Task<bool> pending = export.CopyAsync();
        await javascript.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        if (dispose) await export.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
        else await export.InvalidateAsync().ConfigureAwait(continueOnCapturedContext: true);
        var module = new RecordingModule();
        await using var moduleLifetime = module.ConfigureAwait(continueOnCapturedContext: true);
        javascript.Release.TrySetResult(module);
        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(module.PrivateOpeningCount).IsEqualTo(0);
        await Assert.That(export.HasOutput).IsFalse();
        if (dispose) await Assert.That(module.Disposed).IsTrue();
    }

    internal sealed class GatedJavascript(IJSRuntime? fallback = null) : IJSRuntime
    {
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<IJSObjectReference> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);
        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (fallback is not null && (identifier != "import" || args?.FirstOrDefault()?.ToString() != "./js/browser-artifacts.js"))
                return await fallback.InvokeAsync<TValue>(identifier, cancellationToken, args).ConfigureAwait(continueOnCapturedContext: true);
            Started.TrySetResult();
            return (TValue)(object)await Release.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
        }
    }
    internal sealed class RecordingModule : IJSObjectReference
    {
        internal int PrivateOpeningCount { get; private set; }
        internal int RegistrationCount { get; private set; }
        internal int ReleaseCount { get; private set; }
        internal int ExposureCount { get; private set; }
        internal bool HoldOpening { get; init; }
        internal bool HoldDispatchedCopy { get; init; }
        internal List<string> Deliveries { get; } = [];
        internal TaskCompletionSource Dispatched { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource CopyRelease { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal byte[]? OpeningBytes { get; private set; }
        internal TaskCompletionSource OpeningStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource OpeningRelease { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Disposed { get; private set; }
        internal bool FailInvalidation { get; set; }
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);
        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "invalidate" && FailInvalidation) throw new InvalidOperationException("synthetic-cleanup-fault");
            if (identifier == "register") RegistrationCount++;
            if (identifier == "release") ReleaseCount++;
            if (identifier is "copy" or "download" or "reveal") ExposureCount++;
            if (identifier == "copy" && HoldDispatchedCopy)
            {
                Deliveries.Add(Encoding.UTF8.GetString(OpeningBytes!));
                Dispatched.TrySetResult();
                await CopyRelease.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            }
            if (identifier == "open")
            {
                PrivateOpeningCount++;
                OpeningBytes = (byte[])args![2]!;
                OpeningStarted.TrySetResult();
                if (HoldOpening) await OpeningRelease.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            }
            if (identifier is "copy" or "download" or "reveal") return (TValue)(object)true;
            return default!;
        }
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }
}
