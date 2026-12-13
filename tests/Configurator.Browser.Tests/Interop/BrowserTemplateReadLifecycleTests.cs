namespace Configurator.Browser.Tests;

using System.Text;
using Bunit;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed class BrowserTemplateReadLifecycleTests
{
    private static readonly byte[] OrdinaryArtifact = Encoding.UTF8.GetBytes("""{"mode":"single","hostname":"example.test"}""");

    [Test]
    public async Task RejectedUploadReleasesSelectedFileControl()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        var input = component.FindComponents<InputFile>().Single(file => file.Instance.AdditionalAttributes?["id"] as string == "artifact-import");
        InputFile selected = input.Instance;
        await component.InvokeAsync(() => input.UploadFiles(InputFileContent.CreateFromBinary("invalid"u8.ToArray(), "invalid.json", contentType: "application/json"))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(ReferenceEquals(objA: selected, objB: component.FindComponents<InputFile>().Single(file => file.Instance.AdditionalAttributes?["id"] as string == "artifact-import").Instance)).IsFalse();
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
    }

    [Test]
    public async Task RevocationFencesPendingImportIntoLocallyCompiledDefinition()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var javascript = context.Services.GetRequiredService<IJSRuntime>();
        var policy = BrowserWorkspaceServices.CreateOfflinePolicy(javascript);
        await using var policyLifetime = policy.ConfigureAwait(continueOnCapturedContext: true);
        var source = new BrowserDefinitionSource(new BrowserDefinitionRegistry([]), javascript, policy);
        await using var sourceLifetime = source.ConfigureAwait(continueOnCapturedContext: true);
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(BrowserDefinitionSourceTests.AuthoringJson));
        Definition definition = await source.ReadLocalAsync(input).ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        using var older = new GatedReadStream("""{"HOST":"example.test","settings":{"secret":"synthetic-local-import-secret"}}"""u8.ToArray());
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task pending = actions.Start(async () =>
            await component.InvokeAsync(() => component.Instance.LoadAsync(older)).ConfigureAwait(continueOnCapturedContext: true));
        await older.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        try { await BrowserFixture.SetSecretConsentAsync(component, enabled: false).ConfigureAwait(continueOnCapturedContext: true); }
        finally { older.Release.TrySetResult(); }
        await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await Assert.That(form.Snapshot().Values).IsEmpty();
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
        await Assert.That(component.Markup).DoesNotContain("synthetic-local-import-secret");
        await Assert.That(older.CapturedBuffer.ToArray().All(value => value == 0)).IsTrue();
    }

    [Test]
    [Arguments("edit")]
    [Arguments("clear")]
    [Arguments("replacement")]
    [Arguments("revoke")]
    public async Task TransitionFencesLateReadAndClearsOwnedBuffer(string transition)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        using var older = new GatedReadStream(OrdinaryArtifact);
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task pending = actions.Start(async () =>
            await component.InvokeAsync(() => component.Instance.LoadAsync(older)).ConfigureAwait(continueOnCapturedContext: true));
        await older.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            if (transition == "edit")
                await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "retained.test" }).ConfigureAwait(continueOnCapturedContext: true);
            else if (transition == "clear")
            {
                await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
                await component.Find("#clear-workspace").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
            }
            else if (transition == "replacement")
                await component.InvokeAsync(() => component.Render(parameters => parameters.Add(item => item.Definition, BrowserFixture.Revision(2)))).ConfigureAwait(continueOnCapturedContext: true);
            else await BrowserFixture.SetSecretConsentAsync(component, enabled: false).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { older.Release.TrySetResult(); }
        await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        if (transition == "clear")
        {
            await Assert.That(component.Find("[data-startup-state]").GetAttribute("data-startup-state")).IsEqualTo("before-entry");
            await Assert.That(component.FindAll("input, select, textarea, .configuration-editor__controls")).IsEmpty();
            await component.Find("[data-action='start-workspace']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        }
        await Assert.That(component.Find("[data-field='hostname'] input").GetAttribute("value")).IsEqualTo(transition == "edit" ? "retained.test" : "");
        await Assert.That(older.CapturedBuffer.ToArray().All(value => value == 0)).IsTrue();
    }

    [Test]
    public async Task NavigationFencesPendingRead()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo($"/launch/{BrowserFixture.Family}");
        var app = context.Render<App>();
        var editor = app.FindComponent<ConfigurationEditor>();
        await BrowserFixture.SetSecretConsentAsync(editor, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        using var older = new GatedReadStream(OrdinaryArtifact);
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task pending = actions.Start(async () =>
            await editor.InvokeAsync(() => editor.Instance.LoadAsync(older)).ConfigureAwait(continueOnCapturedContext: true));
        await older.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        try { await app.InvokeAsync(() => navigation.NavigateTo("/")).ConfigureAwait(continueOnCapturedContext: true); }
        finally { older.Release.TrySetResult(); }
        await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(app.FindAll(".configuration-editor__artifact")).IsEmpty();
        await Assert.That(older.CapturedBuffer.ToArray().All(value => value == 0)).IsTrue();
    }

    [Test]
    public async Task ImportSuccessAndFailureBothClearReadBuffer()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "fill" }).ConfigureAwait(continueOnCapturedContext: true);
        using var stream = new GatedReadStream(OrdinaryArtifact);
        stream.Release.TrySetResult();
        await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='hostname'] input").GetAttribute("value")).IsEqualTo("example.test");
        await Assert.That(stream.CapturedBuffer.ToArray().All(value => value == 0)).IsTrue();
        using var failed = new FailedReadStream();
        await component.InvokeAsync(() => component.Instance.LoadAsync(failed)).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
        await Assert.That(component.Find("[role=status]").GetAttribute("data-code")).IsEqualTo("import-read-failed");
    }

    private sealed class FailedReadStream : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => ValueTask.FromException<int>(new IOException("read-failed"));
    }
    private sealed class GatedReadStream(byte[] bytes) : MemoryStream(bytes)
    {
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Memory<byte> CapturedBuffer { get; private set; }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (CapturedBuffer.IsEmpty) CapturedBuffer = buffer;
            Started.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            return await base.ReadAsync(buffer, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        }
    }
}
