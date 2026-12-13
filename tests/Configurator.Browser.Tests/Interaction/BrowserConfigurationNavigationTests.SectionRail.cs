namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Browser.Components.Docking;
using Configurator.Browser.Layout;
using Configurator.Browser.Resources;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed partial class BrowserConfigurationNavigationTests
{
    [Test]
    public async Task HeldObserverCannotRedirectAReopenedContinuousLayout()
    {
        var context = BrowserFixture.Context();
        await using var lifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var module = context.JSInterop.SetupModule("./js/configuration-rendering.js");
        var attached = new TaskCompletionSource<ScrollspySubscription>(TaskCreationOptions.RunContinuationsAsynchronously);
        var held = module.SetupVoid("observeScrollspy", call =>
            attached.TrySetResult(((DotNetObjectReference<ScrollspySubscription>)call.Arguments[1]!).Value));
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, GroupedDefinition()));
        Task opening = component.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs());
        var retired = await attached.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-layout-mode='section-by-section']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => held.SetVoidResult()).ConfigureAwait(continueOnCapturedContext: true);
        await opening.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => retired.OnScrollspySectionChangedAsync("credentials")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-section='connection']").GetAttribute("aria-current")).IsEqualTo("location");
        await Assert.That(component.Find("[data-section='credentials']").GetAttribute("aria-current")).IsNull();
    }

    [Test]
    public async Task WizardNavigationSupportsBackNextJumpToRequiredAndOptionalMarkerWithoutMutatingAnswers()
    {
        JsonNode document = JsonNode.Parse(GroupedDefinition().CanonicalBytes.Span)!;
        BrowserFixture.WithField(document, name: "optional_note", schema: """
            {"type":"string","title":"Optional note","x-configurator":{"sensitivity":"public","detail":"advanced"}}
            """);
        document["presentation"]!["sections"]![0]!["pointers"]!.AsArray().Add("/optional_note");
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(document.ToJsonString()));

        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        var navigation = BrowserFixture.SectionNavigation(context, component);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;

        await Assert.That(navigation.FindAll("[data-navigation-mode='wizard']")).Count().IsEqualTo(1);
        await Assert.That(navigation.FindAll("[data-wizard-optional-available]")).IsEmpty();
        await Assert.That(navigation.Find("[data-action='wizard-back']").HasAttribute("disabled")).IsTrue();

        await navigation.Find("[data-action='wizard-next']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-section-panel='credentials']")).IsNotNull();
        await Assert.That(navigation.Find("[data-action='wizard-back']").HasAttribute("disabled")).IsFalse();

        // Jump to next required section from a section when another required section needs work.
        await navigation.Find("[data-action='jump-next-required']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-section-panel='connection']")).IsNotNull();
        await Assert.That(form.InputRevision).IsEqualTo(revision);

        // Switching to sections overview omits wizard chrome and preserves independent section progress + review status.
        JsonNode sectionsDoc = JsonNode.Parse(definition.CanonicalBytes.Span)!;
        sectionsDoc["presentation"]!["navigation"] = "sections";
        Definition sectionsDefinition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(sectionsDoc.ToJsonString()));
        var sectionsComponent = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, sectionsDefinition));
        var overviewNav = BrowserFixture.SectionNavigation(context, sectionsComponent);
        await Assert.That(overviewNav.FindAll("[data-navigation-mode='sections']")).Count().IsEqualTo(1);
        await Assert.That(overviewNav.Find("[data-section='credentials'] [data-review-state]").GetAttribute("data-review-state")).IsEqualTo("not-visited");
    }

    [Test]
    public async Task PersistentLeftSectionRailStaysPopulatedInAllSectionsWithScrollspyLocationAndSectionReviewedAction()
    {
        Definition definition = GroupedDefinition();
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<MainLayout>(parameters => parameters.Add(item => item.Body, builder =>
        {
            builder.OpenComponent<ConfigurationEditor>(0);
            builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), definition);
            builder.CloseComponent();
        }));
        var panel = component.FindComponent<ConfigurationConfigurePanel>();

        await component.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        // Persistent rail lives inside ConfigurationConfigurePanel __nav while [data-layout-switcher] leads __main above __fields.
        await Assert.That(component.FindAll("#application-navigation [data-section]")).IsEmpty();
        await Assert.That(component.FindAll(".configuration-configure-panel__nav [data-section]").Count).IsEqualTo(2);
        await Assert.That(component.FindAll(".configuration-configure-panel__nav [data-layout-switcher]")).IsEmpty();
        await Assert.That(component.FindAll(".configuration-configure-panel__main > .configuration-configure-panel__toolbar[data-layout-switcher]")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll(".configuration-configure-panel__main > .configuration-configure-panel__fields")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll(".configuration-compact-workspace__jumps, [data-compact-section-jump]")).IsEmpty();
        await Assert.That(component.Find(".configuration-configure-panel__nav [data-section='connection']").GetAttribute("aria-current")).IsEqualTo("location");

        // Scrollspy intersection callback updates active section aria-current="location" cleanly.
        await panel.InvokeAsync(() => panel.Instance.OnScrollspySectionChangedAsync("credentials")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find(".configuration-configure-panel__nav [data-section='credentials']").GetAttribute("aria-current")).IsEqualTo("location");
        await Assert.That(component.Find(".configuration-configure-panel__nav [data-section='connection']").GetAttribute("aria-current")).IsNull();

        // Explicit review toggle marks section reviewed and preserves state across layout switching, while retaining active scrollspy section.
        await component.Find("[data-action='toggle-section-reviewed'][data-section-id='connection']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find(".configuration-configure-panel__nav [data-section='connection'] [data-review-state]").GetAttribute("data-review-state")).IsEqualTo("reviewed");

        await component.Find("[data-layout-mode='section-by-section']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find(".configuration-configure-panel__nav [data-section='connection'] [data-review-state]").GetAttribute("data-review-state")).IsEqualTo("reviewed");
        await Assert.That(component.FindAll("[data-section-panel='credentials']")).Count().IsEqualTo(1);
        await Assert.That(component.Find(".configuration-configure-panel__nav [data-section='credentials']").GetAttribute("aria-current")).IsEqualTo("step");
    }

    [Test]
    public async Task SingleSectionAndLiteralRootDefinitionsOmitPersistentFormNavAndLowerWorkspaceFloor()
    {
        JsonNode singleSectionDoc = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        Definition singleSectionDef = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(singleSectionDoc.ToJsonString()));
        Definition literalRootDef = BrowserRootEditingTests.Definition("Conformance.RootMap");

        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<ConfigurationEditor> singleEditor = context.Render<ConfigurationEditor>(p => p.Add(x => x.Definition, singleSectionDef));
        await Assert.That(singleEditor.FindAll(".configuration-configure-panel__nav")).IsEmpty();
        // Desktop viewport omits multi-section form nav but keeps the default 80px labeled utility rail: 420 + 80 = 500px.
        await Assert.That(singleEditor.FindComponent<DockLayoutHost>().Instance.MinimumContentWidth).IsEqualTo(DockLayoutState.DefaultMinimumContentWidth + 80);

        IRenderedComponent<ConfigurationEditor> rootEditor = context.Render<ConfigurationEditor>(p => p.Add(x => x.Definition, literalRootDef));
        await Assert.That(rootEditor.FindAll(".configuration-configure-panel__nav")).IsEmpty();
        await Assert.That(rootEditor.FindComponent<DockLayoutHost>().Instance.MinimumContentWidth).IsEqualTo(DockLayoutState.DefaultMinimumContentWidth + 80);
    }

    [Test]
    public async Task WorkspaceMinimumContentWidthProtects420PxFormCanvasAcrossDensitiesAndResetsOutsideDesktopConfigure()
    {
        Definition definition = GroupedDefinition();
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        DockLayoutState dockLayout = context.Services.GetRequiredService<DockLayoutState>();
        AppearanceThemeService appearance = context.Services.GetRequiredService<AppearanceThemeService>();

        IRenderedComponent<MainLayout> app = context.Render<MainLayout>(parameters => parameters.Add(item => item.Body, builder =>
        {
            builder.OpenComponent<ConfigurationEditor>(0);
            builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), definition);
            builder.CloseComponent();
        }));

        await app.InvokeAsync(() => dockLayout.UpdateViewport(1440, isMobile: false, DockScope.Shell, DockLayoutState.DefaultMinimumContentWidth)).ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<DockLayoutHost> workspaceDock = app.FindComponents<DockLayoutHost>().Single(h => h.Instance.Scope == DockScope.Workspace);

        // Default labeled rail (80px) Comfortable: 870px floor (790 + 80) -> Inspector (360) stays docked at 1230px, overlays at 1229px while StartNav (256) stays docked.
        await Assert.That(workspaceDock.Instance.MinimumContentWidth).IsEqualTo(870);
        await app.Find("[data-utility-rail-action='inspector']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await app.InvokeAsync(() => dockLayout.UpdateViewport(1230, isMobile: false)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(dockLayout.ShouldRenderDockedPanelAsOverlay(dockLayout.GetPanel(BrowserDockPanels.InspectorId)!)).IsFalse();

        await app.InvokeAsync(() => dockLayout.UpdateViewport(1229, isMobile: false)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(dockLayout.ShouldRenderDockedPanelAsOverlay(dockLayout.GetPanel(BrowserDockPanels.InspectorId)!)).IsTrue();
        await Assert.That(dockLayout.ShouldRenderDockedPanelAsOverlay(dockLayout.GetPanel(BrowserDockPanels.StartNavId)!)).IsFalse();

        // Labeled rail densities: Spacious (886px), Compact (854px), Dense (846px).
        await app.InvokeAsync(() => appearance.SetDensityAsync("spacious").AsTask()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspaceDock.Instance.MinimumContentWidth).IsEqualTo(886);

        await app.InvokeAsync(() => appearance.SetDensityAsync("compact").AsTask()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspaceDock.Instance.MinimumContentWidth).IsEqualTo(854);

        await app.InvokeAsync(() => appearance.SetDensityAsync("dense").AsTask()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspaceDock.Instance.MinimumContentWidth).IsEqualTo(846);

        await app.InvokeAsync(() => appearance.SetDensityAsync("comfortable").AsTask()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspaceDock.Instance.MinimumContentWidth).IsEqualTo(870);

        // At <= 1024px (960px and 1000px), Shell StartNav auto-overlays cleanly; Workspace floor still drops to 420px at <= 960px.
        await app.InvokeAsync(() => dockLayout.Close(BrowserDockPanels.InspectorId)).ConfigureAwait(continueOnCapturedContext: true);
        await app.InvokeAsync(() => dockLayout.UpdateViewport(1000, isMobile: false)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(dockLayout.ShouldRenderDockedPanelAsOverlay(dockLayout.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();

        await app.InvokeAsync(() => dockLayout.UpdateViewport(960, isMobile: false)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspaceDock.Instance.MinimumContentWidth).IsEqualTo(DockLayoutState.DefaultMinimumContentWidth);
        await Assert.That(dockLayout.ShouldRenderDockedPanelAsOverlay(dockLayout.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();

        // At 1050px (> 1024px), Configure keeps StartNav overlaid (1050 - 256 = 794 < 870); Settings (420) and Review (500) allow StartNav to dock.
        await app.InvokeAsync(() => dockLayout.UpdateViewport(1050, isMobile: false)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(dockLayout.ShouldRenderDockedPanelAsOverlay(dockLayout.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();

        await app.Find("header [data-action='open-settings']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspaceDock.Instance.MinimumContentWidth).IsEqualTo(DockLayoutState.DefaultMinimumContentWidth);
        await Assert.That(dockLayout.ShouldRenderDockedPanelAsOverlay(dockLayout.GetPanel(BrowserDockPanels.StartNavId)!)).IsFalse();

        await app.Find("[data-action='return-to-configuration']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspaceDock.Instance.MinimumContentWidth).IsEqualTo(870);
        await Assert.That(dockLayout.ShouldRenderDockedPanelAsOverlay(dockLayout.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();

        await BrowserFixture.SelectPanelAsync(app, "review").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspaceDock.Instance.MinimumContentWidth).IsEqualTo(500);
        await Assert.That(dockLayout.ShouldRenderDockedPanelAsOverlay(dockLayout.GetPanel(BrowserDockPanels.StartNavId)!)).IsFalse();

        // Switching global ToolbarLabels to "icons-only" shrinks the desktop rail to 44px and lowers all floors by 36px:
        // Review -> 464px, Configure Comfortable -> 834px (1194 docked / 1193 overlay), Spacious -> 850px, Compact -> 818px, Dense -> 810px.
        await app.InvokeAsync(() => appearance.SetToolbarLabelsAsync("icons-only").AsTask()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspaceDock.Instance.MinimumContentWidth).IsEqualTo(464);

        await BrowserFixture.SelectPanelAsync(app, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspaceDock.Instance.MinimumContentWidth).IsEqualTo(834);
        await app.Find("[data-utility-rail-action='inspector']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await app.InvokeAsync(() => dockLayout.UpdateViewport(1194, isMobile: false)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(dockLayout.ShouldRenderDockedPanelAsOverlay(dockLayout.GetPanel(BrowserDockPanels.InspectorId)!)).IsFalse();

        await app.InvokeAsync(() => dockLayout.UpdateViewport(1193, isMobile: false)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(dockLayout.ShouldRenderDockedPanelAsOverlay(dockLayout.GetPanel(BrowserDockPanels.InspectorId)!)).IsTrue();

        await app.InvokeAsync(() => appearance.SetDensityAsync("spacious").AsTask()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspaceDock.Instance.MinimumContentWidth).IsEqualTo(850);

        await app.InvokeAsync(() => appearance.SetDensityAsync("compact").AsTask()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspaceDock.Instance.MinimumContentWidth).IsEqualTo(818);

        await app.InvokeAsync(() => appearance.SetDensityAsync("dense").AsTask()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspaceDock.Instance.MinimumContentWidth).IsEqualTo(810);
    }

    [Test]
    public async Task MultiSectionNavigationRendersAccessibleOrderedStepperWithNonColorStatesAndJumpMenu()
    {
        Definition definition = GroupedDefinition();
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        var nav = BrowserFixture.SectionNavigation(context, component);

        // Semantic <ol data-stepper-track> with exactly one active aria-current="step" and non-color state glyphs.
        await Assert.That(nav.FindAll("ol[data-stepper-track]")).Count().IsEqualTo(1);
        await Assert.That(nav.FindAll("ol[data-stepper-track] button[aria-current='step']")).Count().IsEqualTo(1);
        await Assert.That(nav.Find("ol[data-stepper-track] button[data-section='connection']").GetAttribute("aria-current")).IsEqualTo("step");

        var items = nav.FindAll("ol[data-stepper-track] > li[data-step-state]");
        await Assert.That(items).Count().IsEqualTo(2);
        await Assert.That(items[0].GetAttribute("data-step-state")).IsEqualTo("active");
        await Assert.That(nav.FindAll("ol[data-stepper-track] [data-step-glyph]")).Count().IsEqualTo(2);
        await Assert.That(nav.FindAll("ol[data-stepper-track] [data-step-state-label]")).Count().IsEqualTo(2);

        // Narrow stepper summary ("Step 1 of 2") and interactive "All steps" jump menu.
        var summary = nav.Find("[data-stepper-summary]");
        await Assert.That(summary.TextContent).Contains("1");
        await Assert.That(summary.TextContent).Contains("2");
        await Assert.That(summary.TextContent).Contains("General");

        var toggle = nav.Find("[data-action='toggle-all-steps']");
        await Assert.That(toggle.GetAttribute("aria-expanded")).IsEqualTo("false");
        await Assert.That(nav.FindAll("[data-stepper-jump-menu]")).IsEmpty();

        await toggle.ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(nav.Find("[data-action='toggle-all-steps']").GetAttribute("aria-expanded")).IsEqualTo("true");
        await Assert.That(nav.FindAll("[data-stepper-jump-menu] [data-jump-section]")).Count().IsEqualTo(2);

        // Escape closes jump menu without changing active section.
        await nav.Find("[data-stepper-jump-menu]").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(nav.FindAll("[data-stepper-jump-menu]")).IsEmpty();
        await Assert.That(component.FindAll("[data-section-panel='connection']")).Count().IsEqualTo(1);

        // Reopen and choose second section -> switches section and closes menu cleanly.
        await nav.Find("[data-action='toggle-all-steps']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await nav.Find("[data-stepper-jump-menu] [data-jump-section='credentials']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(nav.FindAll("[data-stepper-jump-menu]")).IsEmpty();
        await Assert.That(component.FindAll("[data-section-panel='credentials']")).Count().IsEqualTo(1);
        await Assert.That(nav.Find("ol[data-stepper-track] button[data-section='credentials']").GetAttribute("aria-current")).IsEqualTo("step");
    }

    [Test]
    public async Task ArabicRtlPreservesSiblingNavLandmarksBidiIsolationAndZeroAppNavSections()
    {
        JsonNode document = JsonNode.Parse(GroupedDefinition().CanonicalBytes.Span)!;
        document["locales"] = new JsonArray("ar", "en");
        document["localization"] = JsonNode.Parse("""
            {"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}}
            """);
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(document.ToJsonString()));
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        BrowserNavigationState navState = context.Services.GetRequiredService<BrowserNavigationState>();
        navState.SelectLocale("ar");

        IRenderedComponent<MainLayout> component = context.Render<MainLayout>(parameters => parameters.Add(item => item.Body, builder =>
        {
            builder.OpenComponent<ConfigurationEditor>(0);
            builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), definition);
            builder.AddAttribute(2, name: nameof(ConfigurationEditor.InitialLocale), value: "ar");
            builder.CloseComponent();
        }));

        await Assert.That(component.Find(".main-layout").GetAttribute("dir")).IsEqualTo("rtl");
        await Assert.That(component.Find(".configuration-editor").GetAttribute("dir")).IsEqualTo("rtl");
        await Assert.That(component.Find("#application-navigation").GetAttribute("aria-label")).IsEqualTo(BrowserStrings.Get(key: "ApplicationNavigation", locale: "ar"));
        await Assert.That(component.Find(".configuration-configure-panel__nav nav.configuration-navigation").GetAttribute("aria-label")).IsEqualTo(BrowserStrings.Get(key: "Sections", locale: "ar"));
        await Assert.That(component.FindAll("#application-navigation [data-section]")).IsEmpty();
        await Assert.That(component.FindAll("nav nav")).IsEmpty();
        await Assert.That(component.FindAll("bdi").Count).IsGreaterThan(0);
    }

    [Test]
    public async Task InPlaceSettingsRoundTripPreservesSeparatedSectionRailAnswersAndConsent()
    {
        Definition definition = GroupedDefinition();
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<MainLayout> component = context.Render<MainLayout>(parameters => parameters.Add(item => item.Body, builder =>
        {
            builder.OpenComponent<ConfigurationEditor>(0);
            builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), definition);
            builder.CloseComponent();
        }));

        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "roundtrip.example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find(".configuration-configure-panel__nav [data-section='credentials']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await component.Find("header [data-action='open-settings']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("#application-navigation [data-section]")).IsEmpty();
        await Assert.That(component.FindAll("#application-navigation .nav-menu__workspace a")).Count().IsEqualTo(3);
        await Assert.That(component.FindAll("#application-navigation .nav-menu__footer .nav-menu__local")).Count().IsEqualTo(1);
        await Assert.That(component.Find("main#main-content").HasAttribute("hidden")).IsTrue();

        await component.Find("[data-action='return-to-configuration']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("main#main-content").HasAttribute("hidden")).IsFalse();
        await Assert.That(component.Find(".configuration-configure-panel__nav [data-section='credentials']").GetAttribute("aria-current")).IsEqualTo("step");
        await Assert.That(component.Find("#secret-consent").HasAttribute("checked")).IsTrue();

        await component.Find(".configuration-configure-panel__nav [data-section='connection']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='hostname'] input").GetAttribute("value")).IsEqualTo("roundtrip.example.test");
    }

    [Test]
    public async Task MarkSectionReviewedExposesVisibleReviewedBadgeAlongsideSemanticState()
    {
        Definition definition = GroupedDefinition();
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<ConfigurationEditor> component = context.Render<ConfigurationEditor>(p => p.Add(x => x.Definition, definition));

        AngleSharp.Dom.IElement initialStatus = component.Find(".configuration-configure-panel__nav [data-section='connection'] [data-review-state]");
        await Assert.That(initialStatus.GetAttribute("data-review-state")).IsEqualTo("not-visited");
        await Assert.That(initialStatus.ClassList.Contains("sr-only")).IsTrue();

        await component.Find(".configuration-configure-panel__nav [data-section='credentials']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        AngleSharp.Dom.IElement openedStatus = component.Find(".configuration-configure-panel__nav [data-section='credentials'] [data-review-state]");
        await Assert.That(openedStatus.GetAttribute("data-review-state")).IsEqualTo("opened");
        await Assert.That(openedStatus.ClassList.Contains("sr-only")).IsTrue();

        await component.Find(".configuration-configure-panel__nav [data-section='connection']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-action='toggle-section-reviewed'][data-section-id='connection']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        AngleSharp.Dom.IElement reviewedBadge = component.Find(".configuration-configure-panel__nav [data-section='connection'] [data-review-state='reviewed']");
        await Assert.That(reviewedBadge.ClassList.Contains("sr-only")).IsFalse();
        await Assert.That(reviewedBadge.ClassList.Contains("configuration-navigation__reviewed")).IsTrue();
        await Assert.That(reviewedBadge.TextContent.Trim()).IsEqualTo("Reviewed");
    }
}
