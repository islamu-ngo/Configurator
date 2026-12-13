namespace Configurator.Browser.Tests;

using System.Text.Json;
using Bunit;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed partial class BrowserIncrementalMountTests
{
    [Test]
    public async Task InitialDiscoveryReportsUnknownAndBusyUntilAllControlsAreDiscovered()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, Definition()));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        int mounted = component.FindAll("[data-configuration-mount] input").Count;

        await Assert.That(mounted).IsEqualTo(6);
        await Assert.That(Busy(component)).IsTrue();
        await Assert.That(component.Find("[data-configuration-mount]").GetAttribute("data-discovery-state")).IsEqualTo("pending");
        await Assert.That(component.Find("[data-configuration-mount]").GetAttribute("data-pending-fields")).IsEqualTo("unknown");
        bool initialBoundary = true;
        while (Busy(component))
        {
            Frame frame = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(frame.Kind).IsEqualTo(initialBoundary ? "nextFrame" : "nextTask");
            initialBoundary = false;
            await component.InvokeAsync(frame.Release).ConfigureAwait(continueOnCapturedContext: true);
            int current = component.FindAll("[data-configuration-mount] input").Count;
            await Assert.That(current - mounted).IsLessThanOrEqualTo(10);
            mounted = current;
            if (component.Find("[data-configuration-mount]").GetAttribute("data-discovery-state") == "pending")
            {
                await Assert.That(Busy(component)).IsTrue();
                await Assert.That(component.Find("[data-configuration-mount]").GetAttribute("data-pending-fields")).IsEqualTo("unknown");
            }
        }

        await Assert.That(mounted).IsEqualTo(36);
        await Assert.That(component.Find("[data-configuration-mount]").GetAttribute("data-discovery-state")).IsEqualTo("complete");
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task RemovingARowWithNoNewNodesWaitsForChildFocusAndVisibilitySettlement()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime, holdSettlement: true);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, RowDefinition()));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.InvokeAsync(() => form.SetValue(DefinitionPath.FromSegments(["items"]),
            JsonSerializer.SerializeToElement(new[] { new { weight = 7 }, new { weight = 42 }, new { weight = 7 } }))).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        var survivor = component.FindComponents<ConfigurationField>()
            .Single(field => field.Instance.Path.SequenceEqual(["items", "1", "weight"])).Instance;
        int focusCalls = frames.FocusCalls;

        await component.FindAll("[data-action='remove-item']")[0].ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(Pending(component)).IsEqualTo(0);
        await Assert.That(component.FindComponents<ConfigurationField>()).Count().IsEqualTo(5);
        await Assert.That(component.FindComponents<ConfigurationField>()
            .Single(field => field.Instance.Path.SequenceEqual(["items", "0", "weight"])).Instance).IsSameReferenceAs(survivor);
        await Assert.That(component.Find("[data-field='items.0.weight'] input").GetAttribute("value")).IsEqualTo("42");
        await Assert.That(Busy(component)).IsTrue();
        await Assert.That(frames.FocusCalls).IsEqualTo(focusCalls + 1);
        Frame childRenderTurn = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(childRenderTurn.Release).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(Busy(component)).IsTrue();
        Frame settlement = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(settlement.Release).ConfigureAwait(continueOnCapturedContext: true);
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    [Arguments("edit")]
    [Arguments("replacement")]
    [Arguments("disposal")]
    public async Task RetiredZeroAddSettlementTurnCannotCompleteOrRestoreTheCurrentOwner(string transition)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime, holdSettlement: true);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var host = RenderEditorHost(context, RowDefinition());
        await StartAsync(host, frames).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(host, frames).ConfigureAwait(continueOnCapturedContext: true);
        var original = host.FindComponents<ConfigurationField>()[0].Instance.Form;
        await host.InvokeAsync(() => original.SetValue(DefinitionPath.FromSegments(["items"]),
            JsonSerializer.SerializeToElement(new[] { new { weight = 7 }, new { weight = 42 }, new { weight = 7 } }))).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(host, frames).ConfigureAwait(continueOnCapturedContext: true);
        await host.FindAll("[data-action='remove-item']")[0].ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(Pending(host)).IsEqualTo(0);
        await Assert.That(Busy(host)).IsTrue();
        Frame obsolete = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);

        if (transition == "edit")
            await host.Find("[data-field='items.0.weight'] input").InputAsync(new ChangeEventArgs { Value = "43" }).ConfigureAwait(continueOnCapturedContext: true);
        else if (transition == "replacement")
        {
            await host.InvokeAsync(() => host.Render(parameters => parameters.Add(item => item.Definition, Definition(prefix: "replacement", revision: 2)))).ConfigureAwait(continueOnCapturedContext: true);
            await StartAsync(host, frames).ConfigureAwait(continueOnCapturedContext: true);
        }
        else
            await host.InvokeAsync(() => host.Render(parameters => parameters.Add(item => item.Show, value: false))).ConfigureAwait(continueOnCapturedContext: true);
        await host.InvokeAsync(obsolete.Release).ConfigureAwait(continueOnCapturedContext: true);

        if (transition == "disposal")
        {
            await Assert.That(host.FindAll("[data-configuration-mount]")).IsEmpty();
            await Assert.That(() => original.Snapshot()).Throws<ObjectDisposedException>();
        }
        else
        {
            await Assert.That(Busy(host)).IsTrue();
            await CompleteAsync(host, frames).ConfigureAwait(continueOnCapturedContext: true);
            await AssertCompleteAsync(host).ConfigureAwait(continueOnCapturedContext: true);
            if (transition == "edit")
                await Assert.That(host.Find("[data-field='items.0.weight'] input").GetAttribute("value")).IsEqualTo("43");
            else
            {
                await Assert.That(host.FindAll("[data-field^='items']")).IsEmpty();
                await Assert.That(() => original.Snapshot()).Throws<ObjectDisposedException>();
            }
        }
    }

    [Test]
    public async Task CompleteReadinessWaitsForVisibilitySettlementAfterTheFinalAdmissionRender()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime, holdSettlement: true);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, Definition()));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        var first = component.FindComponents<ConfigurationField>()[0].Instance;
        long revision = first.Form.InputRevision;
        while (HasPending(component))
        {
            Frame frame = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
            await component.InvokeAsync(frame.Release).ConfigureAwait(continueOnCapturedContext: true);
        }

        await Assert.That(component.FindAll("[data-configuration-mount] input")).Count().IsEqualTo(36);
        await Assert.That(Busy(component)).IsTrue();
        Frame childRenderTurn = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(childRenderTurn.Release).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(Busy(component)).IsTrue();
        Frame settlement = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(settlement.Release).ConfigureAwait(continueOnCapturedContext: true);

        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(first.Form.InputRevision).IsEqualTo(revision);
        await Assert.That(component.FindComponents<ConfigurationField>()
            .Single(field => field.Instance.Path.SequenceEqual(first.Path)).Instance).IsSameReferenceAs(first);
    }

    [Test]
    [Arguments("edit")]
    [Arguments("replacement")]
    [Arguments("disposal")]
    public async Task RetiredVisibilitySettlementCannotCompleteOrRestoreTheCurrentOwner(string transition)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime, holdSettlement: true);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var host = RenderEditorHost(context, Definition());
        await StartAsync(host, frames).ConfigureAwait(continueOnCapturedContext: true);
        var original = host.FindComponents<ConfigurationField>()[0].Instance.Form;
        while (HasPending(host))
        {
            Frame frame = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
            await host.InvokeAsync(frame.Release).ConfigureAwait(continueOnCapturedContext: true);
        }
        await Assert.That(Busy(host)).IsTrue();
        Frame childRenderTurn = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        await host.InvokeAsync(childRenderTurn.Release).ConfigureAwait(continueOnCapturedContext: true);
        Frame obsolete = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);

        if (transition == "edit")
            await host.Find("[data-field='setting0'] input").InputAsync(new ChangeEventArgs { Value = "synthetic-settlement-edit" }).ConfigureAwait(continueOnCapturedContext: true);
        else if (transition == "replacement")
        {
            await host.InvokeAsync(() => host.Render(parameters => parameters.Add(item => item.Definition, Definition(prefix: "replacement", revision: 2)))).ConfigureAwait(continueOnCapturedContext: true);
            await StartAsync(host, frames).ConfigureAwait(continueOnCapturedContext: true);
        }
        else
            await host.InvokeAsync(() => host.Render(parameters => parameters.Add(item => item.Show, value: false))).ConfigureAwait(continueOnCapturedContext: true);
        await host.InvokeAsync(obsolete.Release).ConfigureAwait(continueOnCapturedContext: true);

        if (transition == "disposal")
        {
            await Assert.That(host.FindAll("[data-configuration-mount]")).IsEmpty();
            await Assert.That(() => original.Snapshot()).Throws<ObjectDisposedException>();
        }
        else
        {
            await Assert.That(Busy(host)).IsTrue();
            await CompleteAsync(host, frames).ConfigureAwait(continueOnCapturedContext: true);
            await AssertCompleteAsync(host).ConfigureAwait(continueOnCapturedContext: true);
            if (transition == "edit")
                await Assert.That(original.Snapshot().Values["setting0"].GetString()).IsEqualTo("synthetic-settlement-edit");
            else
            {
                await Assert.That(host.FindAll("[data-field^='setting']")).IsEmpty();
                await Assert.That(() => original.Snapshot()).Throws<ObjectDisposedException>();
            }
        }
    }

    [Test]
    public async Task ReplacingRowsWithNoPendingNodesWaitsForVisibilitySettlement()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime, holdSettlement: true);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, RowDefinition()));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.InvokeAsync(() => form.SetValue(DefinitionPath.FromSegments(["items"]),
            JsonSerializer.SerializeToElement(new[] { new { weight = 7 }, new { weight = 42 }, new { weight = 7 } }))).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);

        await component.InvokeAsync(() => form.SetValue(DefinitionPath.FromSegments(["items"]),
            JsonSerializer.SerializeToElement(new[] { new { weight = 42 }, new { weight = 7 } }))).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(Pending(component)).IsEqualTo(0);
        await Assert.That(component.FindComponents<ConfigurationField>()).Count().IsEqualTo(5);
        await Assert.That(Busy(component)).IsTrue();
        Frame childRenderTurn = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(childRenderTurn.Release).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(Busy(component)).IsTrue();
        Frame settlement = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(settlement.Release).ConfigureAwait(continueOnCapturedContext: true);
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='items.0.weight'] input").GetAttribute("value")).IsEqualTo("42");
    }

    [Test]
    public async Task SettledScalarEditsDoNotStartAnotherVisibilitySettlement()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime, holdSettlement: true);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, Definition()));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        var first = component.FindComponents<ConfigurationField>()
            .Single(field => field.Instance.Path.SequenceEqual(["setting0"])).Instance;

        await component.Find("[data-field='setting0'] input").InputAsync(new ChangeEventArgs { Value = "synthetic-scalar-edit" }).ConfigureAwait(continueOnCapturedContext: true);

        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindComponents<ConfigurationField>()
            .Single(field => field.Instance.Path.SequenceEqual(["setting0"])).Instance).IsSameReferenceAs(first);
        await Assert.That(component.Find("[data-field='setting0'] input").GetAttribute("value")).IsEqualTo("synthetic-scalar-edit");
    }
}
