namespace Configurator.Browser.Tests;

using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed partial class BrowserIncrementalMountTests
{
    [Test]
    public async Task CompleteContentRemainsBusyUntilItsFinalBatchAndDensityPreservesMountedControls()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, Definition()));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        Frame firstFrame = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        var first = component.FindComponents<ConfigurationField>().Single(field => field.Instance.Path.SequenceEqual(["setting0"])).Instance;
        var form = first.Form;
        long revision = form.InputRevision;
        await Assert.That(HasPending(component)).IsTrue();
        await Assert.That(component.FindAll("[data-field='setting35'] input")).IsEmpty();
        await Assert.That(Busy(component)).IsTrue();

        await component.Find("#configuration-density").ChangeAsync(new ChangeEventArgs { Value = "compact" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindComponents<ConfigurationField>()
            .Single(field => field.Instance.Path.SequenceEqual(["setting0"])).Instance).IsSameReferenceAs(first);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await component.InvokeAsync(firstFrame.Release).ConfigureAwait(continueOnCapturedContext: true);
        while (HasPending(component))
        {
            Frame frame = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
            await component.InvokeAsync(frame.Release).ConfigureAwait(continueOnCapturedContext: true);
        }

        await Assert.That(component.FindAll("[data-configuration-mount] input")).Count().IsEqualTo(36);
        await Assert.That(Busy(component)).IsTrue();
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindComponents<ConfigurationField>().All(field => ReferenceEquals(objA: field.Instance.Form, objB: form))).IsTrue();
        await Assert.That(component.FindComponents<ConfigurationField>()
            .Single(field => field.Instance.Path.SequenceEqual(["setting0"])).Instance).IsSameReferenceAs(first);
    }

    [Test]
    public async Task DetailChangesSupersedeHeldMountWithoutChangingAnswersOrCollapsingOrdinaryControls()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, Definition(advancedTail: true)));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        var first = component.FindComponents<ConfigurationField>().Single(field => field.Instance.Path.SequenceEqual(["setting0"])).Instance;
        long revision = first.Form.InputRevision;
        Frame obsolete = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(Pending(component)).IsNull();
        string? generation = component.Find("[data-configuration-mount]").GetAttribute("data-mount-generation");
        await component.Find("#configuration-detail").ChangeAsync(new ChangeEventArgs { Value = "advanced" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#configuration-detail").ChangeAsync(new ChangeEventArgs { Value = "essential" }).ConfigureAwait(continueOnCapturedContext: true);
        int focusCalls = frames.FocusCalls;
        await component.InvokeAsync(obsolete.Release).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-configuration-mount]").GetAttribute("data-mount-generation")).IsNotEqualTo(generation);
        await Assert.That(component.FindComponents<ConfigurationField>()).Count().IsEqualTo(6);
        await Assert.That(Pending(component)).IsEqualTo(30);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-field='setting35'] input")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll("[data-action='expand-field']")).IsEmpty();
        await Assert.That(frames.FocusCalls).IsEqualTo(focusCalls);
        await Assert.That(first.Form.InputRevision).IsEqualTo(revision);
        await Assert.That(component.FindComponents<ConfigurationField>()
            .Single(field => field.Instance.Path.SequenceEqual(["setting0"])).Instance).IsSameReferenceAs(first);

        await component.Find("#configuration-detail").ChangeAsync(new ChangeEventArgs { Value = "advanced" }).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-configuration-mount] input")).Count().IsEqualTo(36);
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task RevocationRetiresSecretAndOutputBeforeHeldMountOrOldInputCanResume()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.ComponentFactories.Add<ConfigurationField, BrowserCredentialEntryTests.EmittedInputField>();
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, Definition(advancedTail: true, secret: true)));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='setting0'] input").InputAsync(new ChangeEventArgs { Value = "ordinary-retained" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='setting1'] input").InputAsync(new ChangeEventArgs { Value = "synthetic-retired-secret" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).Count().IsEqualTo(1);
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        var secret = component.FindComponents<BrowserCredentialEntryTests.EmittedInputField>()
            .Single(field => field.Instance.Path.SequenceEqual(["setting1"]));
        object oldInput = secret.Instance.CaptureInput();
        Frame obsolete = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);

        await BrowserFixture.SetSecretConsentAsync(component, enabled: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values.ContainsKey("setting1")).IsFalse();
        await Assert.That(component.FindAll("[data-field='setting1'] input")).IsEmpty();
        int focusCalls = frames.FocusCalls;
        await component.InvokeAsync(obsolete.Release).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => InvokeInputAsync(oldInput, "synthetic-late-secret")).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(frames.FocusCalls).IsEqualTo(focusCalls);
        await Assert.That(form.Snapshot().Values["setting0"].GetString()).IsEqualTo("ordinary-retained");
        await Assert.That(form.Snapshot().Values.ContainsKey("setting1")).IsFalse();
        await Assert.That(component.FindAll("[data-field='setting1'] input")).IsEmpty();
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);

        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-configuration-mount] input")).Count().IsEqualTo(36);
        await Assert.That(component.Find("[data-field='setting1'] input").GetAttribute("value")).IsEqualTo("");
        await Assert.That(component.Markup).DoesNotContain("synthetic-retired-secret");
        await Assert.That(component.Markup).DoesNotContain("synthetic-late-secret");
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
    }

    [Test]
    public async Task DefinitionReplacementCannotMountOrFocusRetiredFields()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, Definition()));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        Frame obsolete = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        var previous = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.Find("[data-field='setting0'] input").InputAsync(new ChangeEventArgs { Value = "retired-answer" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => component.Render(parameters =>
            parameters.Add(item => item.Definition, Definition(prefix: "replacement", revision: 2)))).ConfigureAwait(continueOnCapturedContext: true);
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        var current = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        int focusCalls = frames.FocusCalls;
        await component.InvokeAsync(obsolete.Release).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(ReferenceEquals(objA: previous, objB: current)).IsFalse();
        await Assert.That(() => previous.Snapshot()).Throws<ObjectDisposedException>();
        await Assert.That(current.Snapshot().Values).IsEmpty();
        await Assert.That(component.FindAll("[data-field^='setting']")).IsEmpty();
        await Assert.That(component.FindAll("[data-configuration-mount] input")).Count().IsEqualTo(36);
        await Assert.That(component.Find("[data-field='replacement35'] input").GetAttribute("value")).IsEqualTo("");
        await Assert.That(component.Markup).DoesNotContain("retired-answer");
        await Assert.That(frames.FocusCalls).IsEqualTo(focusCalls);
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task RemovingEditorFencesHeldFrameAndRetiresItsForm()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var host = RenderEditorHost(context, Definition());
        await StartAsync(host, frames).ConfigureAwait(continueOnCapturedContext: true);
        Frame obsolete = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        var form = host.FindComponents<ConfigurationField>()[0].Instance.Form;
        await host.InvokeAsync(() => host.Render(parameters => parameters.Add(item => item.Show, value: false))).ConfigureAwait(continueOnCapturedContext: true);
        await frames.ModuleDisposed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        int focusCalls = frames.FocusCalls;
        await host.InvokeAsync(obsolete.Release).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(host.FindAll("[data-field]")).IsEmpty();
        await Assert.That(host.FindAll("[data-configuration-mount]")).IsEmpty();
        await Assert.That(() => form.Snapshot()).Throws<ObjectDisposedException>();
        await Assert.That(frames.FocusCalls).IsEqualTo(focusCalls);
    }

    [Test]
    public async Task SectionNavigationRetainsTheAuthoritativeFormButCannotReviveOldSectionFields()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, Definition(sectioned: true)));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        var navigation = BrowserFixture.SectionNavigation(context, component);
        Frame obsolete = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.Find("[data-field='setting0'] input").InputAsync(new ChangeEventArgs { Value = "retained-section-answer" }).ConfigureAwait(continueOnCapturedContext: true);
        await navigation.Find("[data-section='second']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        int focusCalls = frames.FocusCalls;
        await component.InvokeAsync(obsolete.Release).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.FindAll("[data-section-panel='first']")).IsEmpty();
        await Assert.That(component.FindAll("[data-field='setting0']")).IsEmpty();
        await Assert.That(component.FindAll("[data-configuration-mount] input")).Count().IsEqualTo(18);
        await Assert.That(component.FindAll("[data-field='setting35'] input")).Count().IsEqualTo(1);
        await Assert.That(component.FindComponents<ConfigurationField>().All(field => ReferenceEquals(objA: field.Instance.Form, objB: form))).IsTrue();
        await Assert.That(form.Snapshot().Values["setting0"].GetString()).IsEqualTo("retained-section-answer");
        await Assert.That(frames.FocusCalls).IsEqualTo(focusCalls);
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    [Arguments("search")]
    [Arguments("review")]
    public async Task SearchAndReviewCanReachAnUnmountedFieldWithoutCompletingTheRestEarly(string route)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var component = RenderWorkspace(context);
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        Frame obsolete = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;
        int focusCalls = frames.FocusCalls;
        if (route == "search")
        {
            await component.Find("#configuration-search").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
            await component.Find("#configuration-search").InputAsync(new ChangeEventArgs { Value = "setting35" }).ConfigureAwait(continueOnCapturedContext: true);
            await component.Find("[data-discovery-result='setting35'] button").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        }
        else
        {
            await component.Find("[data-workflow-step='review']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
            await component.Find("#review-include-omitted").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
            await component.Find("[data-review-path='setting35'] button").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        }
        await component.InvokeAsync(obsolete.Release).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-field='setting35'] input")).Count().IsEqualTo(1);
        var target = component.FindComponents<ConfigurationField>().Single(field => field.Instance.Path.SequenceEqual(["setting35"])).Instance;
        await Assert.That(target.FocusFirstControl).IsTrue();
        await Assert.That(target.FocusPath.SequenceEqual(["setting35"])).IsTrue();
        await Assert.That(frames.FocusCalls > focusCalls).IsTrue();
        await Assert.That(Busy(component)).IsTrue();
        await Assert.That(HasPending(component)).IsTrue();
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        if (route == "search") await Assert.That(form.DiscoveryQuery).IsEqualTo("setting35");
        await Assert.That(component.FindAll("[data-configuration-mount] input")).Count().IsEqualTo(36);
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task ReviewNavigationSupersedesPendingSearchFocusWithoutDroppingCurrentFields()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var component = RenderWorkspace(context);
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        Frame initial = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#configuration-search").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#configuration-search").InputAsync(new ChangeEventArgs { Value = "setting35" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-discovery-result='setting35'] button").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        Frame correction = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-workflow-step='review']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        int focusCalls = frames.FocusCalls;
        await component.InvokeAsync(initial.Release).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(correction.Release).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(frames.FocusCalls).IsEqualTo(focusCalls);
        await Assert.That(component.Find("[data-workflow-step='review']").GetAttribute("aria-current")).IsEqualTo("step");
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindComponents<ConfigurationField>().All(field => !field.Instance.FocusFirstControl)).IsTrue();
        await Assert.That(component.FindAll("[data-configuration-mount] input")).Count().IsEqualTo(36);
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
    }
}
