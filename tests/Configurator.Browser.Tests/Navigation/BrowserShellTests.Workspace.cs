namespace Configurator.Browser.Tests;

using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Browser.Components.Configuration;
using Configurator.Browser.Layout;
using Configurator.Browser.Services;
using Configurator.Browser.Services.Docking;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed partial class BrowserShellTests
{
    [Test]
    public async Task ActiveWorkspaceOmitsFooterAndRendersConnectedWorkspaceHeader()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.GetRequiredService<NavigationManager>()
            .NavigateTo($"launch/{BrowserFixture.Family}?digest={BrowserFixture.Definition.Digest.Value}");
        var component = context.Render<App>();

        await Assert.That(component.FindAll("footer")).IsEmpty();
        await Assert.That(component.FindComponents<WorkspaceHeader>()).Count().IsEqualTo(1);
        await Assert.That(component.Find("[data-workspace-consent-chip]")).IsNotNull();
        await Assert.That(component.Find("[data-action='toggle-naming-mode']")).IsNotNull();
        string[] densities = component.FindAll("#configuration-density option").Select(item => item.GetAttribute("value") ?? "").ToArray();
        await Assert.That(densities).IsEquivalentTo(["spacious", "comfortable", "compact", "dense"]);
        string[] workflowSteps = component.FindAll("[data-workflow-step]").Select(item => item.GetAttribute("data-workflow-step") ?? "").ToArray();
        await Assert.That(workflowSteps).IsEquivalentTo(["configure", "review", "prepare"]);
        string[] layoutModes = component.FindAll("[data-layout-mode]").Select(item => item.GetAttribute("data-layout-mode") ?? "").ToArray();
        await Assert.That(layoutModes).IsEquivalentTo(["section-by-section", "all-sections"]);

        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;
        await component.Find("[data-action='toggle-naming-mode']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.WorkspaceNamingMode).IsEqualTo(WorkspaceNamingMode.Technical);
        await Assert.That(form.InputRevision).IsEqualTo(revision);

        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-workspace-consent-chip]").GetAttribute("data-consent-active")).IsEqualTo("true");
    }

    [Test]
    public async Task WorkspaceHeaderDisplaysTitleAlongsideScopeAndFencesConsentAndStaleStageActions()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        Definition definition = BrowserDeploymentScopeTests.Deployment();
        var editor = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, definition));
        var form = editor.FindComponents<ConfigurationField>()[0].Instance.Form;

        await Assert.That(editor.Find("[data-workspace-title]").TextContent).Contains(definition.Title);
        await Assert.That(editor.Find("[data-workspace-scope]").TextContent).Contains("Standalone");

        var staleStageSelected = editor.FindComponent<WorkspaceHeader>().Instance.StageSelected;
        await editor.InvokeAsync(() => form.EditValue(["dashboard"], "updated-dashboard")).ConfigureAwait(continueOnCapturedContext: true);
        await editor.InvokeAsync(() => staleStageSelected.InvokeAsync(WorkspaceStage.Review)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.ConfigureLayoutMode).IsEqualTo(ConfigureLayoutMode.SectionBySection);
        await Assert.That(editor.Find("[data-workflow-step='configure']").GetAttribute("aria-current")).IsEqualTo("step");

        await BrowserFixture.SelectPanelAsync(editor, "review").ConfigureAwait(continueOnCapturedContext: true);
        int focusCountBefore = context.JSInterop.Invocations.Count(call => call.Identifier == "Blazor._internal.domWrapper.focus");
        await editor.Find("[data-workspace-consent-chip]").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.FindAll("[data-trust-privacy-panel]")).Count().IsEqualTo(1);
        await Assert.That(context.JSInterop.Invocations.Count(call => call.Identifier == "Blazor._internal.domWrapper.focus"))
            .IsGreaterThan(focusCountBefore);
    }

    [Test]
    public async Task ConfigurationDiagnosticTextRetiresAdHocTitleHelper()
    {
        Type? helper = typeof(ConfigurationEditor).Assembly
            .GetType("Configurator.Browser.Components.Configuration.ConfigurationDiagnosticText", throwOnError: false);
        await Assert.That(helper).IsNotNull();
        MethodInfo[] leftoverTitles = helper!
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)
            .Where(method => method.Name == "Title")
            .ToArray();
        await Assert.That(leftoverTitles).IsEmpty();
    }

    [Test]
    public async Task ArabicRtlWorkspaceIsolatesWireIdentifiersAndPathsInLtr()
    {
        JsonNode document = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        document["locales"] = new JsonArray("ar", "en");
        document["localization"] = JsonNode.Parse("""
            {"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}}
            """);
        BrowserFixture.WithField(document, name: "HTTPServer_URL", schema: """
            {"type":"string","x-configurator":{"sensitivity":"public","detail":"standard"}}
            """);
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(document.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<MainLayout>(parameters => parameters.Add(item => item.Body, builder =>
        {
            builder.OpenComponent<ConfigurationEditor>(0);
            builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), definition);
            builder.AddAttribute(2, name: nameof(ConfigurationEditor.InitialLocale), value: "ar");
            builder.CloseComponent();
        }));

        await Assert.That(component.Find(".configuration-editor").GetAttribute("dir")).IsEqualTo("rtl");
        await component.Find("[data-field='HTTPServer_URL'] [data-action='field-help']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-definition-path]").GetAttribute("dir")).IsEqualTo("ltr");
        await Assert.That(component.Find("[data-wire-key]").GetAttribute("dir")).IsEqualTo("ltr");
    }

    [Test]
    public async Task UnifiedHeaderSeparatesStagesFromLayoutToggleScopeChipTogglesContextAndProgressBarIsTrimmed()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        Definition definition = BrowserDeploymentScopeTests.Deployment();
        var editor = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, definition));
        var form = editor.FindComponents<ConfigurationField>()[0].Instance.Form;

        // Stage bar strictly contains 3 workflow steps and zero layout toggles.
        var header = editor.Find("header.workspace-header");
        string[] steps = header.QuerySelectorAll("[data-workflow-step]").Select(el => el.GetAttribute("data-workflow-step") ?? "").ToArray();
        await Assert.That(steps).IsEquivalentTo(["configure", "review", "prepare"]);
        await Assert.That(header.QuerySelectorAll("[data-layout-mode]").Length).IsEqualTo(0);

        // Configure panel owns the orthogonal layout switcher.
        var configurePanel = editor.Find(".configuration-configure-panel");
        string[] layoutSwitches = configurePanel.QuerySelectorAll("[data-layout-mode]").Select(el => el.GetAttribute("data-layout-mode") ?? "").ToArray();
        await Assert.That(layoutSwitches).IsEquivalentTo(["section-by-section", "all-sections"]);

        // Progress bar excludes returning-user entry choices; fresh workspaces render zero onboarding strip or auto-launched tour, while utility rail provides labeled Import/Profiles.
        await Assert.That(editor.FindAll(".configuration-editor__progress [data-returning-entry]")).IsEmpty();
        await Assert.That(editor.FindAll("[data-onboarding-cue]")).IsEmpty();
        await Assert.That(editor.FindAll("[data-quick-tour]")).IsEmpty();
        await Assert.That(editor.FindAll("[data-utility-rail-action='profiles']")).Count().IsEqualTo(1);

        // Context disclosure starts hidden/collapsed at rest and toggles open via Scope chip.
        var scopeChip = editor.Find("[data-workspace-scope][data-action='change-scope']");
        await Assert.That(scopeChip.GetAttribute("aria-expanded")).IsEqualTo("false");
        await Assert.That(editor.Find("#configuration-context").HasAttribute("hidden")).IsTrue();
        await scopeChip.ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(scopeChip.GetAttribute("aria-expanded")).IsEqualTo("true");
        await Assert.That(editor.Find("#configuration-context").HasAttribute("hidden")).IsFalse();
        await scopeChip.ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(scopeChip.GetAttribute("aria-expanded")).IsEqualTo("false");

        // AllSections mode navigates to the single top-level Review stage preserving unparsed drafts without inline panels or CompactPresentation.
        await editor.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await editor.Find("[data-field='dashboard'] input").InputAsync(new ChangeEventArgs { Value = "draft-before-review" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(editor, "review").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.FindAll("[data-compact-inline-panel]")).IsEmpty();
        await Assert.That(editor.FindAll("[data-review-compact-status]")).IsEmpty();
        await Assert.That(editor.Find("[data-workflow-step='review']").GetAttribute("aria-current")).IsEqualTo("step");

        await BrowserFixture.SelectPanelAsync(editor, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.ConfigureLayoutMode).IsEqualTo(ConfigureLayoutMode.AllSections);
        await Assert.That(editor.Find("[data-field='dashboard'] input").GetAttribute("value")).IsEqualTo("draft-before-review");
    }

    [Test]
    public async Task SettingsRouteOffersAppearancePresetsCustomBuilderLanguagePrivacyAndShortcuts()
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("settings");
        IRenderedComponent<App> component = context.Render<App>();
        AppearanceThemeService appearance = context.Services.GetRequiredService<AppearanceThemeService>();

        await Assert.That(component.FindAll("[data-action='return-to-configuration']")).IsEmpty();
        await Assert.That(component.FindAll("[data-settings-section]")).Count().IsEqualTo(4);
        await Assert.That(component.FindAll("[data-settings-preset]")).Count().IsEqualTo(8);
        await Assert.That(component.FindAll("[data-settings-theme-mode]")).Count().IsEqualTo(5);
        await Assert.That(component.FindAll("[data-settings-density]")).Count().IsEqualTo(4);
        await Assert.That(component.FindAll("[data-settings-naming]")).Count().IsEqualTo(2);
        await Assert.That(component.FindAll("#settings-custom-theme")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll("[data-settings-custom-preview]")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll("[data-settings-locale]")).Count().IsEqualTo(2);

        await component.Find("[data-settings-preset='abyssal-dark']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-settings-theme-mode='dark']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-settings-density='compact']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-settings-naming='technical']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(appearance.Current.ThemeKey).IsEqualTo("abyssal-dark");
        await Assert.That(appearance.Current.ThemeMode).IsEqualTo("dark");
        await Assert.That(appearance.Current.Density).IsEqualTo("compact");
        await Assert.That(appearance.Current.NamingMode).IsEqualTo("technical");

        await component.Find("[data-custom-natural-hex] input").ChangeAsync(new ChangeEventArgs { Value = "#5C6BC0" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-custom-brand-hex] input").ChangeAsync(new ChangeEventArgs { Value = "#0D9488" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-action='apply-custom-theme']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(appearance.Current.ThemeKey).IsEqualTo("custom");
        await Assert.That(appearance.Current.CustomNaturalHex).IsEqualTo("#5C6BC0");
        await Assert.That(appearance.Current.CustomBrandHex).IsEqualTo("#0D9488");
    }

    [Test]
    public async Task SettingsOpenedDuringActiveWorkspacePreservesSessionAndReturnsViaTopLeftAction()
    {
        System.Text.Json.Nodes.JsonNode doc = System.Text.Json.Nodes.JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        BrowserFixture.WithField(doc, name: "retries", schema: """
            {"type":"integer","title":"Retry count","x-configurator":{"sensitivity":"public","detail":"standard"}}
            """, "schema.integer");
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(doc.ToJsonString()));
        BunitContext context = BrowserFixture.Context(new BrowserDefinitionRegistry([definition]));
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        NavigationManager navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo($"launch/{BrowserFixture.Family}?digest={definition.Digest.Value}");
        string launchUri = navigation.Uri;
        IRenderedComponent<App> component = context.Render<App>();
        AppearanceThemeService appearance = context.Services.GetRequiredService<AppearanceThemeService>();

        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "preserved-settings.example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsNotEmpty();

        await component.Find("header [data-action='open-settings']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(navigation.Uri).IsEqualTo(launchUri);
        await Assert.That(component.FindAll("[data-action='return-to-configuration']")).Count().IsEqualTo(1);
        await Assert.That(component.Find("main#main-content").HasAttribute("hidden")).IsTrue();

        await component.Find("[data-settings-preset='emerald-green']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-action='return-to-configuration']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.FindAll("[data-action='return-to-configuration']")).IsEmpty();
        await Assert.That(component.Find("main#main-content").HasAttribute("hidden")).IsFalse();
        await Assert.That(appearance.Current.ThemeKey).IsEqualTo("emerald-green");
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsNotEmpty();

        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='hostname'] input").GetAttribute("value")).IsEqualTo("preserved-settings.example.test");

        await component.Find("[data-field='retries'] input").InputAsync(new ChangeEventArgs { Value = "not-a-number-draft" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("header [data-action='open-settings']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-settings-density='dense']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-action='return-to-configuration']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(appearance.Current.Density).IsEqualTo("dense");
        await Assert.That(navigation.Uri).IsEqualTo(launchUri);
        await Assert.That(component.Find("[data-field='retries'] input").GetAttribute("value")).IsEqualTo("not-a-number-draft");
    }

    [Test]
    public async Task GlobalNavigationDrawerSeparatesWorkspaceLinksFromFooterAndShowsCloseInOverlay()
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<App> app = context.Render<App>();
        DockLayoutState dockLayout = context.Services.GetRequiredService<DockLayoutState>();

        await app.InvokeAsync(() => dockLayout.UpdateViewport(1440, isMobile: false, DockScope.Shell, 420)).ConfigureAwait(continueOnCapturedContext: true);

        // Docked StartNav places global workspace links ahead of bottom custody footer with zero form sections or close button.
        await Assert.That(app.FindAll("#application-navigation .nav-menu__sections")).IsEmpty();
        await Assert.That(app.FindAll("#application-navigation .nav-menu__workspace a[href='']")).Count().IsEqualTo(1);
        await Assert.That(app.FindAll("#application-navigation .nav-menu__workspace a[href='open']")).Count().IsEqualTo(1);
        await Assert.That(app.FindAll("#application-navigation .nav-menu__workspace a[href='help']")).Count().IsEqualTo(1);
        await Assert.That(app.FindAll("#application-navigation .nav-menu__footer .nav-menu__local")).Count().IsEqualTo(1);
        await Assert.That(app.FindAll("#application-navigation .nav-menu__footer a")).IsEmpty();
        await Assert.That(app.FindAll("#application-navigation .nav-menu__close")).IsEmpty();

        // Degrade StartNav into DockOverlayHost (mobile / tight desktop) and re-open Menu -> visible interactive Close restores toggle focus.
        await app.InvokeAsync(() => dockLayout.UpdateViewport(760, isMobile: true, DockScope.Shell, 420)).ConfigureAwait(continueOnCapturedContext: true);
        await app.Find("#nav-menu-toggle").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        IReadOnlyList<AngleSharp.Dom.IElement> overlayCloseButtons = app.FindAll("[data-testid='dock-overlay-host'][data-dock-scope='shell'] nav#application-navigation.nav-menu--overlay .nav-menu__close");
        await Assert.That(overlayCloseButtons).Count().IsEqualTo(1);

        await overlayCloseButtons[0].ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(app.Find("#nav-menu-toggle").GetAttribute("aria-expanded")).IsEqualTo("false");
        await Assert.That(app.FindAll("[data-testid='dock-overlay-host'][data-dock-scope='shell'] #application-navigation")).IsEmpty();
        await Assert.That(context.JSInterop.Invocations.Last(call => call.Identifier == "setFocusById").Arguments[0]).IsEqualTo("nav-menu-toggle");

        // Backdrop close inside DockOverlayHost also routes through CloseStartDockAsync and restores toggle focus.
        await app.Find("#nav-menu-toggle").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await app.Find("[data-testid='dock-overlay-host'][data-dock-scope='shell'] [data-testid='dock-overlay-backdrop']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(app.Find("#nav-menu-toggle").GetAttribute("aria-expanded")).IsEqualTo("false");
        await Assert.That(context.JSInterop.Invocations.Last(call => call.Identifier == "setFocusById").Arguments[0]).IsEqualTo("nav-menu-toggle");
    }

    [Test]
    public async Task LaunchWorkspaceUsesSinglePrimaryHeaderWithCollapsedAdvancedOptionsDisclosure()
    {
        BrowserDefinitionRegistry registry = BrowserDefinitionRegistry.LoadBundled();
        Definition definition = registry.Current.Resolve(Guid.Parse("f79259e8-af23-49b0-8d8d-6e371cc96080"));
        BunitContext context = BrowserFixture.Context(registry);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.GetRequiredService<NavigationManager>()
            .NavigateTo($"/launch/{definition.FamilyId:D}?digest={definition.Digest.Value}&entry=environment");
        IRenderedComponent<App> app = context.Render<App>();

        // Route keeps a screen-reader h1 without stacking a redundant visual hero box above WorkspaceHeader.
        await Assert.That(app.Find("#launch-heading").ClassList.Contains("sr-only")).IsTrue();
        await Assert.That(app.FindAll(".launch-header")).IsEmpty();

        AngleSharp.Dom.IElement header = app.Find("header.workspace-header");
        AngleSharp.Dom.IElement advancedToggle = header.QuerySelector("[data-action='toggle-advanced-options']")!;
        await Assert.That(advancedToggle.GetAttribute("aria-expanded")).IsEqualTo("false");
        await Assert.That(advancedToggle.GetAttribute("aria-controls")).IsEqualTo("workspace-advanced-options");
        await Assert.That(header.QuerySelectorAll(".workspace-header__advanced-badge").Length).IsEqualTo(0);

        AngleSharp.Dom.IElement advancedPanel = app.Find("#workspace-advanced-options");
        await Assert.That(advancedPanel.HasAttribute("hidden")).IsTrue();
        await Assert.That(advancedPanel.HasAttribute("inert")).IsTrue();

        // Opening Advanced reveals secondary controls and source digest disclosure cleanly.
        await app.Find("[data-action='toggle-advanced-options']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(app.Find("[data-action='toggle-advanced-options']").GetAttribute("aria-expanded")).IsEqualTo("true");
        advancedPanel = app.Find("#workspace-advanced-options");
        await Assert.That(advancedPanel.HasAttribute("hidden")).IsFalse();
        await Assert.That(advancedPanel.HasAttribute("inert")).IsFalse();
        await Assert.That(advancedPanel.QuerySelectorAll("#configuration-output").Length).IsEqualTo(1);
        await Assert.That(advancedPanel.QuerySelectorAll("#configuration-detail").Length).IsEqualTo(1);
        await Assert.That(advancedPanel.QuerySelectorAll("#configuration-density").Length).IsEqualTo(1);
        await Assert.That(advancedPanel.QuerySelectorAll("[data-workspace-scope]").Length).IsEqualTo(1);
        await Assert.That(advancedPanel.QuerySelectorAll("[data-digest-disclosure] [data-digest]").Length).IsEqualTo(1);

        // Activating Inspector via utility rail does not inflate the Advanced badge; overriding detail updates the badge when collapsed.
        await app.Find("[data-utility-rail-action='inspector']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await app.Find("#configuration-detail").ChangeAsync(new ChangeEventArgs { Value = "advanced" }).ConfigureAwait(continueOnCapturedContext: true);
        await app.Find("[data-action='toggle-advanced-options']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(app.Find("#workspace-advanced-options").HasAttribute("hidden")).IsTrue();
        await Assert.That(app.Find(".workspace-header__advanced-badge").TextContent.Trim()).IsEqualTo("1");

        // Closing End dock while Advanced is collapsed restores focus safely without throwing or focusing an inert element.
        int restoreBefore = context.JSInterop.Invocations.Count(call => call.Identifier == "restoreFocus");
        await app.Find("[data-action='close-dock-panel']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(context.JSInterop.Invocations.Count(call => call.Identifier == "restoreFocus"))
            .IsGreaterThan(restoreBefore);
    }
}
