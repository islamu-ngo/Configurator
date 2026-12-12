namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Browser.Components.Docking;
using Configurator.Browser.Layout;
using Configurator.Browser.Services.Docking;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

internal sealed partial class BrowserDockLayoutTests
{
    private static readonly RenderFragment EmptyContent = static builder => { };

    [Test]
    public async Task DockLayoutStateEnforcesStartAndEndWidthDefaultsAndClamping()
    {
        var state = new DockLayoutState();
        state.Register(BrowserDockPanels.StartNav, EmptyContent);
        state.Register(BrowserDockPanels.Inspector, EmptyContent);
        state.Register(BrowserDockPanels.DocumentJson, EmptyContent);

        DockPanelEntry start = state.GetPanel(BrowserDockPanels.StartNavId)!;
        DockPanelEntry inspector = state.GetPanel(BrowserDockPanels.InspectorId)!;
        DockPanelEntry docJson = state.GetPanel(BrowserDockPanels.DocumentJsonId)!;

        await Assert.That(start.State.Width).IsEqualTo(256);
        await Assert.That(start.Descriptor.MinWidth).IsEqualTo(240);
        await Assert.That(start.Descriptor.MaxWidth).IsEqualTo(460);

        await Assert.That(inspector.State.Width).IsEqualTo(360);
        await Assert.That(inspector.Descriptor.MinWidth).IsEqualTo(300);
        await Assert.That(inspector.Descriptor.MaxWidth).IsEqualTo(620);

        await Assert.That(docJson.State.Width).IsEqualTo(360);

        state.Resize(BrowserDockPanels.StartNavId, 120);
        await Assert.That(state.GetPanel(BrowserDockPanels.StartNavId)!.State.Width).IsEqualTo(240);
        state.Resize(BrowserDockPanels.StartNavId, 900);
        await Assert.That(state.GetPanel(BrowserDockPanels.StartNavId)!.State.Width).IsEqualTo(460);

        state.Resize(BrowserDockPanels.InspectorId, 100);
        await Assert.That(state.GetPanel(BrowserDockPanels.InspectorId)!.State.Width).IsEqualTo(300);
        state.Resize(BrowserDockPanels.InspectorId, 999);
        await Assert.That(state.GetPanel(BrowserDockPanels.InspectorId)!.State.Width).IsEqualTo(620);
    }

    [Test]
    [Arguments(DockSide.Start, false, "ArrowRight", 256, 272)]
    [Arguments(DockSide.Start, false, "ArrowLeft", 256, 240)]
    [Arguments(DockSide.End, false, "ArrowLeft", 360, 376)]
    [Arguments(DockSide.End, false, "ArrowRight", 360, 344)]
    [Arguments(DockSide.Start, true, "ArrowLeft", 256, 272)]
    [Arguments(DockSide.Start, true, "ArrowRight", 256, 240)]
    [Arguments(DockSide.End, true, "ArrowRight", 360, 376)]
    [Arguments(DockSide.End, true, "ArrowLeft", 360, 344)]
    public async Task DockResizeHandleInvertsDeltaInRtlForKeyboardStepResize(
        DockSide side,
        bool isRtl,
        string key,
        int initialWidth,
        int expectedWidth)
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        int? requested = null;
        int min = side == DockSide.Start ? 240 : 300;
        int max = side == DockSide.Start ? 460 : 620;
        IRenderedComponent<DockResizeHandle> handle = context.Render<DockResizeHandle>(parameters => parameters
            .Add(p => p.PanelId, side == DockSide.Start ? BrowserDockPanels.StartNavId : BrowserDockPanels.InspectorId)
            .Add(p => p.Side, side)
            .Add(p => p.Width, initialWidth)
            .Add(p => p.MinWidth, min)
            .Add(p => p.MaxWidth, max)
            .Add(p => p.IsRtl, isRtl)
            .Add(p => p.OnResizeRequested, EventCallback.Factory.Create<int>(this, width => requested = width)));

        await handle.Find("[role='separator']").KeyDownAsync(new KeyboardEventArgs { Key = key }).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(requested).IsEqualTo(expectedWidth);
    }

    [Test]
    public async Task DockLayoutDegradesToOverlayAtMobileBreakpointAndBelow420PxContentFloor()
    {
        var state = new DockLayoutState();
        state.Register(BrowserDockPanels.StartNav, EmptyContent);
        state.Register(BrowserDockPanels.Inspector, EmptyContent);
        state.Open(BrowserDockPanels.StartNavId);
        state.Open(BrowserDockPanels.InspectorId);

        // 1280 - 256 - 360 = 664px >= 420px content floor -> both docked.
        state.UpdateViewport(1280, isMobile: false, DockScope.Workspace, 420);
        await Assert.That(state.ViewportWidth).IsEqualTo(1280);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsFalse();
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsFalse();

        // 1000 - 256 - 360 = 384px < 420px content floor -> lower-priority start panel auto-degrades to overlay.
        state.UpdateViewport(1000, isMobile: false, DockScope.Workspace, 420);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsFalse();

        // 760px mobile breakpoint -> overlay mode everywhere.
        state.UpdateViewport(760, isMobile: true, DockScope.Shell, 420);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsTrue();

        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<Configurator.Browser.Layout.MainLayout> shell = context.Render<Configurator.Browser.Layout.MainLayout>(parameters =>
            parameters.Add(item => item.Body, builder => builder.AddContent(0, "Workspace")));
        await Assert.That(shell.FindAll("#application-navigation .nav-menu__workspace")).Count().IsEqualTo(1);
        await Assert.That(shell.FindAll("#application-navigation .nav-menu__footer .nav-menu__local")).Count().IsEqualTo(1);
        await Assert.That(shell.FindAll("#application-navigation .nav-menu__sections")).IsEmpty();
    }

    [Test]
    public async Task UtilityRailSwitchesBetweenSingleActiveInspectorAndDocumentJsonWithRovingFocus()
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<ConfigurationEditor> editor = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));

        await editor.Find("[data-utility-rail-action='inspector']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(editor.FindAll("[data-testid='dock-tab-strip-tab']")).IsEmpty();
        await Assert.That(editor.Find("[data-utility-rail-action='inspector']").GetAttribute("aria-expanded")).IsEqualTo("true");
        await Assert.That(editor.Find("[data-utility-rail-action='document']").GetAttribute("aria-expanded")).IsEqualTo("false");
        await Assert.That(editor.FindAll("[data-inspector-pane]")).Count().IsEqualTo(1);

        await editor.Find("[data-workspace-utility-rail] [role='toolbar']").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowDown" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.Find("[data-utility-rail-action='document']").GetAttribute("tabindex")).IsEqualTo("0");

        await editor.Find("[data-utility-rail-action='document']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.Find("[data-utility-rail-action='inspector']").GetAttribute("aria-expanded")).IsEqualTo("false");
        await Assert.That(editor.Find("[data-utility-rail-action='document']").GetAttribute("aria-expanded")).IsEqualTo("true");
        await Assert.That(editor.FindAll("[data-developer-panel]")).Count().IsEqualTo(1);
        await Assert.That(editor.FindAll("[data-inspector-pane]")).IsEmpty();

        await editor.Find("[data-utility-rail-action='inspector']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.Find("[data-utility-rail-action='inspector']").GetAttribute("aria-expanded")).IsEqualTo("true");
        await Assert.That(editor.FindAll("[data-developer-panel]")).IsEmpty();
    }

    [Test]
    public async Task ShellStartDockHostsStickyFooterAndUtilityRailLeadsNonFormUtilities()
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.GetRequiredService<NavigationManager>()
            .NavigateTo($"launch/{BrowserFixture.Family}?digest={BrowserFixture.Definition.Digest.Value}");
        IRenderedComponent<App> app = context.Render<App>();

        await Assert.That(app.FindAll("[data-dock-scope='shell'] [data-dock-panel-id='shell.start-nav']")).Count().IsEqualTo(1);
        await Assert.That(app.FindAll("#application-navigation .nav-menu__footer")).Count().IsEqualTo(1);
        await Assert.That(app.FindAll("[data-configure-ribbon]")).Count().IsEqualTo(1);
        await Assert.That(app.FindAll("[data-configure-ribbon] [data-action='undo']")).Count().IsEqualTo(1);
        await Assert.That(app.FindAll("[data-configure-ribbon] [data-action='redo']")).Count().IsEqualTo(1);
        await Assert.That(app.FindAll("[data-configure-ribbon] [data-action='toggle-naming-mode']")).Count().IsEqualTo(1);
        await Assert.That(app.FindAll("[data-configure-ribbon] #configuration-density")).Count().IsEqualTo(1);
        await Assert.That(app.FindAll("[data-configure-ribbon] [data-action='toggle-inspector']")).IsEmpty();
        await Assert.That(app.FindAll("[data-configure-ribbon] [data-editing-mode='developer']")).IsEmpty();
        await Assert.That(app.FindAll("[data-utility-rail-action='inspector']")).Count().IsEqualTo(1);
        await Assert.That(app.FindAll("[data-utility-rail-action='document']")).Count().IsEqualTo(1);
    }

    [Test]
    public async Task DockLayoutStateAllocatesCrossScopePanelsByPriorityAndClearsFloorOnUnregister()
    {
        await Assert.That(BrowserDockPanels.StartNav.DefaultWidth).IsEqualTo(256);
        await Assert.That(BrowserDockPanels.StartNav.MinWidth).IsEqualTo(240);
        await Assert.That(BrowserDockPanels.StartNav.MaxWidth).IsEqualTo(460);

        var state = new DockLayoutState();
        state.Register(BrowserDockPanels.StartNav, EmptyContent);
        state.Register(BrowserDockPanels.Inspector, EmptyContent);
        state.Open(BrowserDockPanels.StartNavId);
        state.Open(BrowserDockPanels.InspectorId);

        DockPanelEntry startNav = state.GetPanel(BrowserDockPanels.StartNavId)!;
        DockPanelEntry inspector = state.GetPanel(BrowserDockPanels.InspectorId)!;

        // 1440px with 790px Workspace floor: 1440 - 256 - 360 = 824 >= 790 -> both docked.
        state.UpdateViewport(1440, isMobile: false, DockScope.Shell, 420);
        state.UpdateViewport(1440, isMobile: false, DockScope.Workspace, 790);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(startNav)).IsFalse();
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(inspector)).IsFalse();

        // 1280px with 790px Workspace floor: StartNav (priority 10) yields to overlay; Inspector (priority 20) stays docked (920 >= 790).
        state.UpdateViewport(1280, isMobile: false, DockScope.Workspace, 790);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsFalse();

        // 1149px Worst Break boundary: Inspector (360) cannot fit (1149 - 360 = 789 < 790), freeing width so StartNav (256) stays docked (893 >= 790).
        state.UpdateViewport(1149, isMobile: false, DockScope.Workspace, 790);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsTrue();
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsFalse();

        // 1050px with 790px Workspace floor: Inspector overlays (690 < 790), StartNav stays docked (794 >= 790).
        state.UpdateViewport(1050, isMobile: false, DockScope.Workspace, 790);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsTrue();
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsFalse();

        // Leaving Workspace unregisters Workspace panels and clears stale 790px floor back to 420px Shell floor.
        // At <= 1024px Shell auto-overlays regardless of cleared floor; at 1025px StartNav docks cleanly.
        state.Unregister(BrowserDockPanels.InspectorId);
        state.UpdateViewport(1024, isMobile: false, DockScope.Shell, 420);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();
        state.UpdateViewport(1025, isMobile: false, DockScope.Shell, 420);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsFalse();

        // 760px mobile breakpoint overlays StartNav.
        state.UpdateViewport(760, isMobile: true, DockScope.Shell, 420);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();
    }

    [Test]
    public async Task DualHostViewportUpdatesDeterministicallyOverlayShellAt1024PxIndependentOfCallOrder()
    {
        await Assert.That(DockLayoutState.MobileOverlayBreakpointPx).IsEqualTo(760);
        await Assert.That(DockLayoutState.ShellOverlayBreakpointPx).IsEqualTo(1024);

        foreach (bool shellFirst in new[] { true, false })
        {
            var state = new DockLayoutState();
            state.Register(BrowserDockPanels.StartNav, EmptyContent);
            state.Register(BrowserDockPanels.Inspector, EmptyContent);
            state.Open(BrowserDockPanels.StartNavId);
            state.Open(BrowserDockPanels.InspectorId);

            void ApplyWidth(int width, int workspaceFloor = 420)
            {
                bool isMobile = width <= 760;
                if (shellFirst)
                {
                    state.UpdateViewport(width, isMobile, DockScope.Shell, 420);
                    state.UpdateViewport(width, isMobile, DockScope.Workspace, workspaceFloor);
                }
                else
                {
                    state.UpdateViewport(width, isMobile, DockScope.Workspace, workspaceFloor);
                    state.UpdateViewport(width, isMobile, DockScope.Shell, 420);
                }
            }

            // 1025px with Inspector closed -> StartNav docks cleanly (1025 - 256 = 769 >= 420).
            state.Close(BrowserDockPanels.InspectorId);
            ApplyWidth(1025);
            await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsFalse();
            await Assert.That(state.GetEffectiveDockedWidth(DockScope.Shell, DockSide.Start)).IsEqualTo(256);

            // 1024px -> Shell forces overlay even with Inspector closed, never consuming horizontal budget.
            ApplyWidth(1024);
            await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();
            await Assert.That(state.GetEffectiveDockedWidth(DockScope.Shell, DockSide.Start)).IsEqualTo(0);

            // 900px tablet with BOTH open -> StartNav forced overlay BEFORE budget subtraction, so Inspector (360) stays docked (900 - 360 = 540 >= 420).
            state.Open(BrowserDockPanels.InspectorId);
            ApplyWidth(900);
            await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();
            await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsFalse();
            await Assert.That(state.GetEffectiveDockedWidth(DockScope.Shell, DockSide.Start)).IsEqualTo(0);
            await Assert.That(state.GetEffectiveDockedWidth(DockScope.Workspace, DockSide.End)).IsEqualTo(360);

            // 780px above mobile with Shell floor 420 / Workspace floor 400 -> effective floor is 420;
            // StartNav is forced overlay while Inspector docks cleanly (780 - 360 = 420 >= 420).
            ApplyWidth(780, workspaceFloor: 400);
            await Assert.That(state.IsScopeForcedOverlay(DockScope.Shell)).IsTrue();
            await Assert.That(state.IsScopeForcedOverlay(DockScope.Workspace)).IsFalse();
            await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();
            await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsFalse();
            await Assert.That(state.GetEffectiveDockedWidth(DockScope.Workspace, DockSide.End)).IsEqualTo(360);

            // 761px above mobile -> Workspace is NOT forced overlay by mobile breakpoint,
            // yet Inspector overlays deterministically via width floor (761 - 360 = 401 < 420).
            ApplyWidth(761, workspaceFloor: 400);
            await Assert.That(state.IsScopeForcedOverlay(DockScope.Workspace)).IsFalse();
            await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();
            await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsTrue();

            // 760px mobile -> both scopes forced overlay.
            ApplyWidth(760, workspaceFloor: 400);
            await Assert.That(state.IsScopeForcedOverlay(DockScope.Shell)).IsTrue();
            await Assert.That(state.IsScopeForcedOverlay(DockScope.Workspace)).IsTrue();
            await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();
            await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsTrue();
            await Assert.That(state.GetEffectiveDockedWidth(DockScope.Workspace, DockSide.End)).IsEqualTo(0);
        }
    }

    [Test]
    public async Task DualScopeDockLayoutHostsPreserveViewportWidthAcrossAsymmetricResizeAndEditorRerenders()
    {
        JsonNode document = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        document["presentation"] = JsonNode.Parse("""
            {"defaultJourney":"quick-start","navigation":"wizard","sections":[
              {"id":"connection","title":"General","pointers":["/mode","/replicas","/hostname"]},
              {"id":"credentials","title":"Security","pointers":["/credential"]}],
             "journeys":[
              {"id":"quick-start","title":"Connect service",
               "sections":["connection","credentials"]}]}
            """);
        Definition groupedDefinition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(document.ToJsonString()));

        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<MainLayout> app = context.Render<MainLayout>(
            parameters => parameters.Add(item => item.Body, builder =>
            {
                builder.OpenComponent<ConfigurationEditor>(0);
                builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), groupedDefinition);
                builder.CloseComponent();
            }));
        DockLayoutState dockState = context.Services.GetRequiredService<DockLayoutState>();

        await app.Find("[data-utility-rail-action='inspector']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        IRenderedComponent<DockLayoutHost> shellHost = app.FindComponents<DockLayoutHost>()
            .Single(host => host.Instance.Scope == DockScope.Shell);
        IRenderedComponent<DockLayoutHost> workspaceHost = app.FindComponents<DockLayoutHost>()
            .Single(host => host.Instance.Scope == DockScope.Workspace);
        IRenderedComponent<ConfigurationEditor> editor = app.FindComponent<ConfigurationEditor>();

        // Multi-section Comfortable Configure + 80px default labeled desktop utility rail => 790 + 80 = 870px.
        await Assert.That(workspaceHost.Instance.MinimumContentWidth).IsEqualTo(870);

        var shellObserver = (IBrowserViewportObserver)shellHost.Instance;
        var workspaceObserver = (IBrowserViewportObserver)workspaceHost.Instance;

        // At 1130px: StartNav (256) fits (1130 - 256 = 874 >= 870), Inspector (360) overlays (1130 - 360 = 770 < 870).
        await app.InvokeAsync(async () =>
        {
            await shellObserver.NotifyBrowserViewportChangeAsync(new BrowserViewportEventArgs(
                shellObserver.Id,
                new BrowserWindowSize { Width = 1130, Height = 800 },
                Breakpoint.Md,
                isImmediate: true)).ConfigureAwait(continueOnCapturedContext: true);
            await workspaceObserver.NotifyBrowserViewportChangeAsync(new BrowserViewportEventArgs(
                workspaceObserver.Id,
                new BrowserWindowSize { Width = 1130, Height = 800 },
                Breakpoint.Md,
                isImmediate: true)).ConfigureAwait(continueOnCapturedContext: true);
        }).ConfigureAwait(continueOnCapturedContext: true);
        await app.InvokeAsync(() => { }).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(dockState.ViewportWidth).IsEqualTo(1130);
        await Assert.That(app.FindAll("[data-dock-scope='shell'].dock-layout-host--has-start")).Count().IsEqualTo(1);
        await Assert.That(app.FindAll("[data-dock-scope='workspace'].dock-layout-host--has-end")).IsEmpty();

        int notifications = 0;
        dockState.Changed += () => notifications++;

        // Notify only Shell host of 1440px resize first while Workspace host still caches _viewportWidth = 1130:
        // 1440 - 256 - 360 = 824 < 870, so StartNav yields to overlay while Inspector remains docked (1080 >= 870).
        await app.InvokeAsync(() => shellObserver.NotifyBrowserViewportChangeAsync(new BrowserViewportEventArgs(
            shellObserver.Id,
            new BrowserWindowSize { Width = 1440, Height = 900 },
            Breakpoint.Lg,
            isImmediate: false))).ConfigureAwait(continueOnCapturedContext: true);
        await editor.InvokeAsync(() => editor.Render()).ConfigureAwait(continueOnCapturedContext: true);
        await app.InvokeAsync(() => { }).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(dockState.ViewportWidth).IsEqualTo(1440);
        await Assert.That(notifications).IsLessThanOrEqualTo(2);
        await Assert.That(app.FindAll("[data-dock-scope='shell'].dock-layout-host--has-start")).IsEmpty();
        await Assert.That(app.FindAll("[data-dock-scope='workspace'].dock-layout-host--has-end")).Count().IsEqualTo(1);

        // Widen to 1536px: 1536 - 256 - 360 = 920 >= 870 => both StartNav and Inspector dock simultaneously.
        notifications = 0;
        await app.InvokeAsync(() => shellObserver.NotifyBrowserViewportChangeAsync(new BrowserViewportEventArgs(
            shellObserver.Id,
            new BrowserWindowSize { Width = 1536, Height = 900 },
            Breakpoint.Xl,
            isImmediate: false))).ConfigureAwait(continueOnCapturedContext: true);
        await editor.InvokeAsync(() => editor.Render()).ConfigureAwait(continueOnCapturedContext: true);
        await app.InvokeAsync(() => { }).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(dockState.ViewportWidth).IsEqualTo(1536);
        await Assert.That(notifications).IsLessThanOrEqualTo(2);
        await Assert.That(app.FindAll("[data-dock-scope='shell'].dock-layout-host--has-start")).Count().IsEqualTo(1);
        await Assert.That(app.FindAll("[data-dock-scope='workspace'].dock-layout-host--has-end")).Count().IsEqualTo(1);

        // Shrink Workspace observer first to 1280px (StartNav overlays, Inspector remains docked) while Shell is stale at 1536.
        notifications = 0;
        await app.InvokeAsync(() => workspaceObserver.NotifyBrowserViewportChangeAsync(new BrowserViewportEventArgs(
            workspaceObserver.Id,
            new BrowserWindowSize { Width = 1280, Height = 720 },
            Breakpoint.Lg,
            isImmediate: false))).ConfigureAwait(continueOnCapturedContext: true);
        await app.InvokeAsync(() => app.Render()).ConfigureAwait(continueOnCapturedContext: true);
        await app.InvokeAsync(() => { }).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(dockState.ViewportWidth).IsEqualTo(1280);
        await Assert.That(notifications).IsLessThanOrEqualTo(2);
        await Assert.That(app.FindAll("[data-dock-scope='shell'].dock-layout-host--has-start")).IsEmpty();
        await Assert.That(app.FindAll("[data-dock-scope='workspace'].dock-layout-host--has-end")).Count().IsEqualTo(1);
    }
}
