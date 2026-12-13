namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed class BrowserDefinitionSourceTests
{
    internal const string AuthoringJson = """
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"f93a6b9f-c210-47a9-b90b-434954040282","revision":1},
         "project":{"id":"local.service","name":"Local Service"},"applicationVersions":["1.0"],
         "configuration":{"type":"object","additionalProperties":false,"required":["HOST"],
           "x-configurator":{"sensitivity":"public"},"properties":{
             "HOST":{"type":"string","x-configurator":{"sensitivity":"public"}},
             "settings":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
               "properties":{"secret":{"type":"string","x-configurator":{"sensitivity":"secret"}}}}}},
         "outputs":{"settings.json":{"format":"json"}}}
        """;
    internal const string AuthoringYaml = """
        # synthetic-local-comment-not-retained
        $schema: urn:islamu:configurator:authoring:v0.0.1
        identity:
          familyId: f93a6b9f-c210-47a9-b90b-434954040282
          revision: 1
        project:
          id: local.service
          name: Local Service
        applicationVersions: ["1.0"]
        configuration:
          type: object
          additionalProperties: false
          required: [HOST]
          x-configurator: {sensitivity: public}
          properties:
            HOST:
              type: string
              x-configurator: {sensitivity: public}
            settings:
              type: object
              additionalProperties: false
              x-configurator: {sensitivity: public}
              properties:
                secret:
                  type: string
                  x-configurator: {sensitivity: secret}
        outputs:
          settings.json:
            format: json
        """;

    [Test]
    public async Task DisposalDuringModuleImportReleasesLateHandleWithoutFetching()
    {
        var javascript = new DelayedSourceModule();
        await using var javascriptLifetime = javascript.ConfigureAwait(continueOnCapturedContext: true);
        var registry = new BrowserDefinitionRegistry([]);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var source = new BrowserDefinitionSource(registry, javascript, policy);
        await using var sourceLifetime = source.ConfigureAwait(continueOnCapturedContext: true);
        var request = BrowserDefinitionPointer.Parse("#src=https%3A%2F%2Fpublisher.example%2Fdefinition.json");
        Task<BrowserLaunchSelection> pending = source.FetchAsync(request);
        await javascript.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await source.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
        javascript.Release.SetResult();
        await Assert.That(async () => await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).Throws<BrowserLaunchException>();
        await Assert.That(javascript.Disposed).IsTrue();
        await Assert.That(javascript.Fetched).IsFalse();
        await Assert.That(registry.Current.Definitions).IsEmpty();
    }

    [Test]
    public async Task LocalAuthoringAdmissionIsPreAnswerAndNeverInvokesNetworkOrStorage()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var registry = new BrowserDefinitionRegistry([]);
        var javascript = context.Services.GetRequiredService<IJSRuntime>();
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var source = new BrowserDefinitionSource(registry, javascript, policy);
        await using var sourceLifetime = source.ConfigureAwait(continueOnCapturedContext: true);
        using var mixed = new MemoryStream(Encoding.UTF8.GetBytes(AuthoringYaml + "\nschemaVersion: \"0.0.1\"\n"));
        await Assert.That(async () => { await source.ReadLocalAsync(mixed, yaml: true).ConfigureAwait(continueOnCapturedContext: true); })
            .Throws<BrowserLaunchException>();
        await Assert.That(registry.Current.Definitions).IsEmpty();
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(AuthoringJson));
        Definition definition = await source.ReadLocalAsync(input).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(definition.FamilyId).IsEqualTo(Guid.Parse("f93a6b9f-c210-47a9-b90b-434954040282"));
        await Assert.That(definition.Revision).IsEqualTo(1);
        await Assert.That(definition.ApplicationVersions).IsEquivalentTo(["1.0"]);
        await Assert.That(definition.EntryPoints[0]).IsEqualTo("setup");
        await Assert.That(definition.Preparation.Locales[0]).IsEqualTo("en");
        using var yaml = new MemoryStream(Encoding.UTF8.GetBytes(AuthoringYaml));
        Definition paired = await source.ReadLocalAsync(yaml, yaml: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(paired.Digest).IsEqualTo(definition.Digest);
        await Assert.That(paired.CanonicalBytes.Span.SequenceEqual(definition.CanonicalBytes.Span)).IsTrue();
        await Assert.That(context.JSInterop.Invocations).IsEmpty();
    }

    [Test]
    public async Task RemoteAuthoringRejectsBeforeAdmissionAndClearsSourceBytes()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var registry = new BrowserDefinitionRegistry([]);
        var javascript = context.Services.GetRequiredService<IJSRuntime>();
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var source = new BrowserDefinitionSource(registry, javascript, policy);
        await using var sourceLifetime = source.ConfigureAwait(continueOnCapturedContext: true);
        byte[] bytes = Encoding.UTF8.GetBytes(AuthoringJson);
        var module = context.JSInterop.SetupModule("./js/browser-definition-source.js");
        module.Setup<byte[]>("fetchDefinition", _ => true).SetResult(bytes);
        var request = BrowserDefinitionPointer.Parse("#src=https%3A%2F%2Fpublisher.example%2Fdefinition.json");
        await Assert.That(async () => { await source.FetchAsync(request).ConfigureAwait(continueOnCapturedContext: true); }).Throws<BrowserLaunchException>();
        await Assert.That(registry.Current.Definitions).IsEmpty();
        await Assert.That(bytes.All(value => value == 0)).IsTrue();
    }

    [Test]
    public async Task PublicSourceAndSelectorsAreDecodedWithoutAnswerTransfer()
    {
        BrowserDefinitionPointer request = BrowserDefinitionPointer.Parse(
            "#src=https%3A%2F%2Fpublisher.example%2Fdefinition.json&entry=setup&locale=en&appVersion=1.0");
        await Assert.That(request.Source.AbsoluteUri).IsEqualTo("https://publisher.example/definition.json");
        await Assert.That(request.Entry).IsEqualTo("setup");
        await Assert.That(request.AppVersion).IsEqualTo("1.0");
    }

    [Test]
    public async Task UnsafeSourcesAndAmbiguousMetadataRejectWithoutEcho()
    {
        string[] fragments =
        [
            "#src=http%3A%2F%2Fpublisher.example%2Fdefinition.json",
            "#src=https%3A%2F%2Fsecret%40publisher.example%2Fa.json",
            "#src=https%3A%2F%2Flocalhost%2Fa.json",
            "#src=https%3A%2F%2F127.0.0.1%2Fa.json",
            "#src=https%3A%2F%2F10.0.0.1%2Fa.json",
            "#src=https%3A%2F%2F169.254.169.254%2Fa.json",
            "#src=https%3A%2F%2F%5B%3A%3A1%5D%2Fa.json",
            "#src=https%3A%2F%2Fpublisher.local%2Fa.json",
            "#src=https%3A%2F%2Fpublisher.example%2Fa.json%3Ftoken%3Dprivate-canary",
            "#src=https%3A%2F%2Fpublisher.example%2Fa.json%23private-canary",
            "#src=https%3A%2F%2Fpublisher.example%2Fa.json&%73rc=https%3A%2F%2Fother.example%2Fa.json",
            "#src=https%3A%2F%2Fpublisher.example%2Fa.json&answer=private-canary",
            "#src=%xy", "#src=", "#digest=" + new string('a', 64),
            "#src=https%3A%2F%2Fpublisher.example%2Fa.json&digest=bad",
            "#src=" + new string('a', 4096)
        ];
        foreach (string fragment in fragments)
        {
            BrowserLaunchException? failure = null;
            try { _ = BrowserDefinitionPointer.Parse(fragment); }
            catch (BrowserLaunchException exception) { failure = exception; }
            await Assert.That(failure).IsNotNull();
            await Assert.That(failure!.Message).DoesNotContain("private-canary");
            await Assert.That(failure.Message).DoesNotContain("publisher");
        }
        await Assert.That(() => BrowserDefinitionPointer.Parse(
            fragment: "#src=https%3A%2F%2Fpublisher.example%2Fa.json", query: "?answer=private-canary"))
            .Throws<BrowserLaunchException>();
    }

    [Test]
    public async Task LocalAdmissionKeepsCanonicalIdentityAndRejectsRevisionConflicts()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var registry = new BrowserDefinitionRegistry([BrowserFixture.Definition]);
        var javascript = context.Services.GetRequiredService<IJSRuntime>();
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var source = new BrowserDefinitionSource(registry, javascript, policy);
        await using var sourceLifetime = source.ConfigureAwait(continueOnCapturedContext: true);
        using var input = new MemoryStream(BrowserFixture.Definition.CanonicalBytes.ToArray());
        Definition admitted = await source.ReadLocalAsync(input).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(admitted.Digest).IsEqualTo(BrowserFixture.Definition.Digest);
        JsonNode conflict = JsonNode.Parse(admitted.CanonicalBytes.Span)!;
        conflict["project"]!["name"] = "Different content at the same revision";
        using var invalid = new MemoryStream(Encoding.UTF8.GetBytes(conflict.ToJsonString()));
        await Assert.That(async () => { await source.ReadLocalAsync(invalid).ConfigureAwait(continueOnCapturedContext: true); }).Throws<BrowserLaunchException>();
        await Assert.That(registry.Current.Resolve(admitted.FamilyId).Digest).IsEqualTo(admitted.Digest);
    }

    [Test]
    public async Task LocalReadRejectsOverflowAndHostileBytesWithoutPublication()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var registry = new BrowserDefinitionRegistry([BrowserFixture.Definition]);
        var javascript = context.Services.GetRequiredService<IJSRuntime>();
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var source = new BrowserDefinitionSource(registry, javascript, policy);
        await using var sourceLifetime = source.ConfigureAwait(continueOnCapturedContext: true);
        using var oversized = new MemoryStream(new byte[4 * 1024 * 1024 + 1]);
        await Assert.That(async () => { await source.ReadLocalAsync(oversized).ConfigureAwait(continueOnCapturedContext: true); }).Throws<BrowserLaunchException>();
        using var hostile = new MemoryStream(Encoding.UTF8.GetBytes("{\"answer\":\"private-canary\"}"));
        await Assert.That(async () => { await source.ReadLocalAsync(hostile).ConfigureAwait(continueOnCapturedContext: true); }).Throws<BrowserLaunchException>();
        await Assert.That(registry.Current.Definitions).Count().IsEqualTo(1);
    }

    [Test]
    public async Task RemoteSelectionPinsCanonicalDigestAndClearsTransportBytes()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var registry = new BrowserDefinitionRegistry([]);
        var javascript = context.Services.GetRequiredService<IJSRuntime>();
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var source = new BrowserDefinitionSource(registry, javascript, policy);
        await using var sourceLifetime = source.ConfigureAwait(continueOnCapturedContext: true);
        byte[] bytes = BrowserFixture.Definition.CanonicalBytes.ToArray();
        var module = context.JSInterop.SetupModule("./js/browser-definition-source.js");
        module.Setup<byte[]>("fetchDefinition", "https://publisher.example/definition.json", BrowserDefinitionSource.MaximumDocumentBytes).SetResult(bytes);
        var request = BrowserDefinitionPointer.Parse("#src=https%3A%2F%2Fpublisher.example%2Fdefinition.json&digest=" + BrowserFixture.Definition.Digest.Value);
        BrowserLaunchSelection selected = await source.FetchAsync(request).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(selected.Definition.Digest).IsEqualTo(BrowserFixture.Definition.Digest);
        await Assert.That(bytes.All(item => item == 0)).IsTrue();
        await Assert.That(registry.Current.Definitions).Count().IsEqualTo(1);
    }

    [Test]
    public async Task DigestAndSelectorsRejectBeforeRegistryPublication()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var registry = new BrowserDefinitionRegistry([]);
        var javascript = context.Services.GetRequiredService<IJSRuntime>();
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var source = new BrowserDefinitionSource(registry, javascript, policy);
        await using var sourceLifetime = source.ConfigureAwait(continueOnCapturedContext: true);
        var module = context.JSInterop.SetupModule("./js/browser-definition-source.js");
        foreach (string selector in new[] { "digest=" + new string('f', 64), "appVersion=unknown", "entry=unknown", "locale=unknown" })
        {
            module.Setup<byte[]>("fetchDefinition", "https://publisher.example/definition.json", BrowserDefinitionSource.MaximumDocumentBytes)
                .SetResult(BrowserFixture.Definition.CanonicalBytes.ToArray());
            var request = BrowserDefinitionPointer.Parse("#src=https%3A%2F%2Fpublisher.example%2Fdefinition.json&" + selector);
            await Assert.That(async () => { await source.FetchAsync(request).ConfigureAwait(continueOnCapturedContext: true); }).Throws<BrowserLaunchException>();
            await Assert.That(registry.Current.Definitions).IsEmpty();
        }
    }

    [Test]
    public async Task LocalReadIgnoringCancellationCannotAdmitAfterInvalidation()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var registry = new BrowserDefinitionRegistry([]);
        var javascript = context.Services.GetRequiredService<IJSRuntime>();
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var source = new BrowserDefinitionSource(registry, javascript, policy);
        await using var sourceLifetime = source.ConfigureAwait(continueOnCapturedContext: true);
        using var input = new GatedDefinitionStream(Encoding.UTF8.GetBytes(AuthoringJson));
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task<Definition> read = actions.Start(async () =>
            await source.ReadLocalAsync(input).ConfigureAwait(continueOnCapturedContext: true));
        await input.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        source.Invalidate();
        input.Release.SetResult();
        await Assert.That(async () => { await read.ConfigureAwait(continueOnCapturedContext: true); }).Throws<BrowserLaunchException>();
        await Assert.That(registry.Current.Definitions).IsEmpty();
        await Assert.That(input.Buffer!.All(item => item == 0)).IsTrue();
    }

    [Test]
    public async Task WorkspaceStartingDuringLocalReadRejectsLateDefinitionAdmission()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var registry = new BrowserDefinitionRegistry([]);
        var javascript = context.Services.GetRequiredService<IJSRuntime>();
        var lifecycle = context.JSInterop.SetupModule("./pwa-lifecycle.js");
        lifecycle.Setup<BrowserOfflineState>("initialize").SetResult(new() { AppPrepared = true, OfflineReady = true, Online = true });
        lifecycle.Setup<bool>("beginWorkspace", _ => true).SetResult(result: true);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var source = new BrowserDefinitionSource(registry, javascript, policy);
        await using var sourceLifetime = source.ConfigureAwait(continueOnCapturedContext: true);
        using var input = new GatedDefinitionStream(BrowserFixture.Definition.CanonicalBytes.ToArray());
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task<Definition> pending = actions.Start(async () =>
            await source.ReadLocalAsync(input).ConfigureAwait(continueOnCapturedContext: true));
        await input.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        try { await Assert.That(await policy.BeginWorkspaceAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue(); }
        finally { input.Release.TrySetResult(); }
        await Assert.That(async () => { await pending.ConfigureAwait(continueOnCapturedContext: true); }).Throws<BrowserLaunchException>();
        await Assert.That(registry.Current.Definitions).IsEmpty();
        await Assert.That(input.Buffer!.All(value => value == 0)).IsTrue();
    }

    [Test]
    public async Task CleanRouteInvalidatesLateFetchAndRestoresLocalDefinitionPicker()
    {
        var context = BrowserFixture.Context(new BrowserDefinitionRegistry([]));
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var lifecycle = context.JSInterop.SetupModule("./pwa-lifecycle.js");
        lifecycle.Setup<BrowserOfflineState>("initialize").SetResult(new() { AppPrepared = true, OfflineReady = true, Online = true });
        lifecycle.Setup<string[]>("retainedDigests").SetResult([]);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton(policy);
        var transport = context.JSInterop.SetupModule("./js/browser-definition-source.js");
        var pending = transport.Setup<byte[]>("fetchDefinition", "https://publisher.example/definition.json", BrowserDefinitionSource.MaximumDocumentBytes);
        NavigationManager navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/open#src=https%3A%2F%2Fpublisher.example%2Fdefinition.json");
        var component = context.Render<App>();
        await Assert.That(component.Find("#definition-file").HasAttribute("disabled")).IsTrue();
        await component.InvokeAsync(() => navigation.NavigateTo("/open")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("#definition-file").HasAttribute("disabled")).IsFalse();
        pending.SetResult(BrowserFixture.Definition.CanonicalBytes.ToArray());
        await component.InvokeAsync(() => { }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor")).IsEmpty();
        await Assert.That(component.FindAll("[data-code=source-admitted]")).IsEmpty();
    }

    [Test]
    public async Task LateWorkspaceDiscardCannotEraseNewSourceSelection()
    {
        var context = BrowserFixture.Context(new BrowserDefinitionRegistry([]));
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var lifecycle = context.JSInterop.SetupModule("./pwa-lifecycle.js");
        lifecycle.Setup<BrowserOfflineState>("initialize").SetResult(new() { AppPrepared = true, OfflineReady = true, Online = true });
        lifecycle.Setup<string[]>("retainedDigests").SetResult([]);
        lifecycle.Setup<bool>("beginWorkspace", _ => true).SetResult(result: true);
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(context.JSInterop.JSRuntime);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton(policy);
        var transport = context.JSInterop.SetupModule("./js/browser-definition-source.js");
        transport.Setup<byte[]>("fetchDefinition", "https://publisher.example/definition.json", BrowserDefinitionSource.MaximumDocumentBytes)
            .SetResult(BrowserFixture.Definition.CanonicalBytes.ToArray());
        var exports = context.JSInterop.SetupModule("./js/browser-artifacts.js");
        exports.SetupVoid("open", _ => true).SetVoidResult();
        exports.Setup<bool>("copy", _ => true).SetResult(result: true);
        var cleanup = exports.SetupVoid("invalidate", _ => true);
        NavigationManager navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/open#src=https%3A%2F%2Fpublisher.example%2Fdefinition.json");
        var component = context.Render<App>();
        await component.FindAll("button").Single(button => button.TextContent == "Open configuration workspace").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find(".configuration-editor__artifact button").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        Task? discard = null;
        try
        {
            discard = component.Find("[data-action='discard-workspace']")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            await component.InvokeAsync(() => { }).ConfigureAwait(continueOnCapturedContext: true);
            Task decision = component.Find("[data-action='confirm-discard']")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            await decision.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(cleanup.Invocations.Count).IsEqualTo(1);
            transport.Setup<byte[]>("fetchDefinition", "https://other.example/definition.json", BrowserDefinitionSource.MaximumDocumentBytes)
                .SetResult(BrowserFixture.Definition.CanonicalBytes.ToArray());
            await component.InvokeAsync(() => navigation.NavigateTo("/open#src=https%3A%2F%2Fother.example%2Fdefinition.json")).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(component.Find("[data-code=source-admitted]").TextContent).Contains("admitted");
        }
        finally
        {
            cleanup.SetVoidResult();
            if (discard is not null) await discard.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        }
        await Assert.That(component.Find("[data-code=source-admitted]").TextContent).Contains("admitted");
        await Assert.That(component.FindAll("button").Any(button => button.TextContent == "Open configuration workspace")).IsTrue();
    }

    private sealed class DelayedSourceModule : IJSRuntime, IJSObjectReference
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Disposed { get; private set; }
        internal bool Fetched { get; private set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "import")
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
                return (TValue)(object)this;
            }
            if (identifier == "fetchDefinition") Fetched = true;
            return default!;
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class GatedDefinitionStream(byte[] bytes) : MemoryStream(bytes)
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public byte[]? Buffer { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (System.Runtime.InteropServices.MemoryMarshal.TryGetArray((ReadOnlyMemory<byte>)buffer, out var segment)) Buffer = segment.Array;
            Entered.TrySetResult();
            await Release.Task.ConfigureAwait(continueOnCapturedContext: true);
            return await base.ReadAsync(buffer, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        }
    }
}
