namespace Configurator.Browser.Tests;

using Bunit;
using Configurator.Browser.Services.Docking;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

internal sealed partial class BrowserDockLayoutTests
{
    [Test]
    public async Task WorkspaceUtilitiesAndBrowserDockPanelsExposeFiveNonPersistedDescriptors()
    {
        await Assert.That(WorkspaceUtilities.All.Length).IsEqualTo(5);
        await Assert.That(WorkspaceUtilities.All.Select(item => item.Kind).ToArray()).IsEquivalentTo(
        [
            WorkspaceUtilityKind.Inspector,
            WorkspaceUtilityKind.DocumentJson,
            WorkspaceUtilityKind.Import,
            WorkspaceUtilityKind.Profiles,
            WorkspaceUtilityKind.TrustPrivacy
        ]);

        DockPanelDescriptor[] descriptors =
        [
            BrowserDockPanels.Inspector,
            BrowserDockPanels.DocumentJson,
            BrowserDockPanels.Import,
            BrowserDockPanels.Profiles,
            BrowserDockPanels.TrustPrivacy
        ];

        var state = new DockLayoutState();
        foreach (DockPanelDescriptor descriptor in descriptors)
        {
            await Assert.That(descriptor.Scope).IsEqualTo(DockScope.Workspace);
            await Assert.That(descriptor.Side).IsEqualTo(DockSide.End);
            await Assert.That(descriptor.PersistState).IsFalse();
            await Assert.That(descriptor.DefaultWidth).IsEqualTo(360);
            await Assert.That(descriptor.MinWidth).IsEqualTo(300);
            await Assert.That(descriptor.MaxWidth).IsEqualTo(620);
            await Assert.That(descriptor.CanClose).IsTrue();
            await Assert.That(descriptor.IsResizable).IsTrue();
            state.Register(descriptor, EmptyContent);
        }

        state.OpenExclusive(BrowserDockPanels.TrustPrivacyId);
        DockLayoutSnapshot snapshot = state.CreateSnapshot("workspace.test", DockScope.Workspace);
        await Assert.That(snapshot.Panels).IsEmpty();
    }

    [Test]
    public async Task DockLayoutOpenExclusiveSwitchesUtilitiesAtomicallyWithoutZeroWidthIntermediateRender()
    {
        var state = new DockLayoutState();
        state.Register(BrowserDockPanels.Inspector, EmptyContent);
        state.Register(BrowserDockPanels.DocumentJson, EmptyContent);
        state.Register(BrowserDockPanels.Import, EmptyContent);
        state.Register(BrowserDockPanels.Profiles, EmptyContent);
        state.Register(BrowserDockPanels.TrustPrivacy, EmptyContent);

        state.OpenExclusive(BrowserDockPanels.InspectorId);
        await Assert.That(state.GetEffectiveDockedWidth(DockScope.Workspace, DockSide.End)).IsEqualTo(360);

        int notifications = 0;
        int minObservedEndWidth = int.MaxValue;
        state.Changed += () =>
        {
            notifications++;
            minObservedEndWidth = Math.Min(val1: minObservedEndWidth, val2: state.GetEffectiveDockedWidth(DockScope.Workspace, DockSide.End));
        };

        state.OpenExclusive(BrowserDockPanels.ImportId);

        await Assert.That(notifications).IsEqualTo(1);
        await Assert.That(minObservedEndWidth).IsEqualTo(360);
        await Assert.That(state.GetPanel(BrowserDockPanels.InspectorId)!.State.IsOpen).IsFalse();
        await Assert.That(state.GetPanel(BrowserDockPanels.InspectorId)!.State.IsActive).IsFalse();
        await Assert.That(state.GetPanel(BrowserDockPanels.ImportId)!.State.IsOpen).IsTrue();
        await Assert.That(state.GetPanel(BrowserDockPanels.ImportId)!.State.IsActive).IsTrue();

        // Mobile overlay switch also happens in one atomic notification without dropping active overlay state.
        state.UpdateViewport(760, isMobile: true, DockScope.Workspace, DockLayoutState.DefaultMinimumContentWidth);
        state.OpenExclusive(BrowserDockPanels.ImportId);
        notifications = 0;
        bool sawNoActiveOverlay = false;
        state.Changed += () =>
        {
            bool anyActiveOverlay = state.GetPanels(DockScope.Workspace, DockSide.End)
                .Any(entry => entry.State is { IsOpen: true, IsActive: true });
            if (!anyActiveOverlay) sawNoActiveOverlay = true;
        };

        state.OpenExclusive(BrowserDockPanels.TrustPrivacyId);

        await Assert.That(notifications).IsEqualTo(1);
        await Assert.That(sawNoActiveOverlay).IsFalse();
        await Assert.That(state.GetPanel(BrowserDockPanels.TrustPrivacyId)!.State.IsOpen).IsTrue();
        await Assert.That(state.GetPanel(BrowserDockPanels.TrustPrivacyId)!.State.IsActive).IsTrue();
        await Assert.That(state.GetPanel(BrowserDockPanels.ImportId)!.State.IsOpen).IsFalse();
    }

    [Test]
    public async Task WorkspaceUtilityDockCoordinatorEnforcesSingleActiveAndGatesDirtyDocumentSwitch()
    {
        var state = new DockLayoutState();
        state.Register(BrowserDockPanels.Inspector, EmptyContent);
        state.Register(BrowserDockPanels.DocumentJson, EmptyContent);
        state.Register(BrowserDockPanels.Import, EmptyContent);
        state.Register(BrowserDockPanels.Profiles, EmptyContent);
        state.Register(BrowserDockPanels.TrustPrivacy, EmptyContent);

        bool allowDocumentLeave = true;
        int retireCount = 0;
        using var coordinator = new WorkspaceUtilityDockCoordinator(
            state,
            () => Task.FromResult(allowDocumentLeave),
            () => retireCount++);

        await Assert.That(coordinator.IsAnyOpen).IsFalse();
        await Assert.That(coordinator.ActiveUtility).IsNull();

        await Assert.That(await coordinator.OpenAsync(WorkspaceUtilityKind.Inspector).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(coordinator.ActiveUtility).IsEqualTo(WorkspaceUtilityKind.Inspector);

        await Assert.That(await coordinator.OpenAsync(WorkspaceUtilityKind.DocumentJson).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(coordinator.ActiveUtility).IsEqualTo(WorkspaceUtilityKind.DocumentJson);
        await Assert.That(state.GetPanels(DockScope.Workspace, DockSide.End).Count(entry => entry.State.IsOpen)).IsEqualTo(1);

        // Dirty Document (JSON) cancellation must leave dock state completely untouched.
        allowDocumentLeave = false;
        await Assert.That(await coordinator.OpenAsync(WorkspaceUtilityKind.Import).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(coordinator.ActiveUtility).IsEqualTo(WorkspaceUtilityKind.DocumentJson);
        await Assert.That(retireCount).IsEqualTo(0);
        await Assert.That(state.GetPanel(BrowserDockPanels.ImportId)!.State.IsOpen).IsFalse();

        // Allowing leave retires Document and switches atomically to Import.
        allowDocumentLeave = true;
        await Assert.That(await coordinator.OpenAsync(WorkspaceUtilityKind.Import).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(retireCount).IsEqualTo(1);
        await Assert.That(coordinator.ActiveUtility).IsEqualTo(WorkspaceUtilityKind.Import);
        await Assert.That(state.GetPanel(BrowserDockPanels.DocumentJsonId)!.State.IsOpen).IsFalse();

        // Toggle on active utility closes it cleanly.
        await Assert.That(await coordinator.ToggleAsync(WorkspaceUtilityKind.Import).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(coordinator.IsAnyOpen).IsFalse();
        await Assert.That(coordinator.ActiveUtility).IsNull();
    }

    [Test]
    public async Task WorkspaceUtilityRailRendersAccessibleVerticalToolbarWithWrappingRovingFocusAndNoAriaPressed()
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        WorkspaceUtilityKind? clicked = null;
        IRenderedComponent<WorkspaceUtilityRail> rail = context.Render<WorkspaceUtilityRail>(parameters => parameters
            .Add(item => item.Locale, "en")
            .Add(item => item.IsRtl, value: false)
            .Add(item => item.ActiveUtility, WorkspaceUtilityKind.Profiles)
            .Add(item => item.ImportAvailable, value: true)
            .Add(item => item.SecretsUnlocked, value: true)
            .Add(item => item.HasActiveProfile, value: true)
            .Add(item => item.UtilitySelected, EventCallback.Factory.Create<WorkspaceUtilityKind>(this, kind => clicked = kind)));

        AngleSharp.Dom.IElement toolbar = rail.Find("[role='toolbar']");
        await Assert.That(toolbar.GetAttribute("aria-orientation")).IsEqualTo("vertical");

        IReadOnlyList<AngleSharp.Dom.IElement> buttons = rail.FindAll("button[data-utility-rail-action]");
        await Assert.That(buttons.Select(item => item.GetAttribute("data-utility-rail-action") ?? string.Empty).ToArray())
            .IsEquivalentTo(["inspector", "document", "import", "profiles", "trust-privacy"]);

        foreach (AngleSharp.Dom.IElement button in buttons)
        {
            await Assert.That(button.HasAttribute("aria-pressed")).IsFalse();
            await Assert.That(button.GetAttribute("aria-label")).IsNotNull().And.IsNotEmpty();
            await Assert.That(button.GetAttribute("title")).IsNotNull().And.IsNotEmpty();
            await Assert.That(button.GetAttribute("aria-controls")).IsNotNull().And.IsNotEmpty();
            AngleSharp.Dom.IElement? visibleLabel = button.QuerySelector("[data-utility-rail-label]");
            await Assert.That(visibleLabel).IsNotNull();
            await Assert.That(string.IsNullOrWhiteSpace(visibleLabel!.TextContent)).IsFalse();
        }

        await Assert.That(rail.Find("[data-utility-rail-action='profiles']").GetAttribute("aria-expanded")).IsEqualTo("true");
        await Assert.That(rail.Find("[data-utility-rail-action='inspector']").GetAttribute("aria-expanded")).IsEqualTo("false");
        await Assert.That(rail.FindAll("[data-utility-rail-action='trust-privacy'] [data-utility-status]")).Count().IsEqualTo(1);
        await Assert.That(rail.FindAll("[data-utility-rail-action='profiles'] [data-utility-status]")).Count().IsEqualTo(1);

        // Wrapping roving tabindex calls FocusAsync on target buttons.
        int focusCallsBefore = context.JSInterop.Invocations.Count(call => call.Identifier == "Blazor._internal.domWrapper.focus");
        await toolbar.KeyDownAsync(new KeyboardEventArgs { Key = "End" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(rail.Find("[data-utility-rail-action='trust-privacy']").GetAttribute("tabindex")).IsEqualTo("0");
        await Assert.That(rail.Find("[data-utility-rail-action='inspector']").GetAttribute("tabindex")).IsEqualTo("-1");
        await Assert.That(context.JSInterop.Invocations.Count(call => call.Identifier == "Blazor._internal.domWrapper.focus"))
            .IsGreaterThan(focusCallsBefore);

        await toolbar.KeyDownAsync(new KeyboardEventArgs { Key = "ArrowDown" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(rail.Find("[data-utility-rail-action='inspector']").GetAttribute("tabindex")).IsEqualTo("0");

        await toolbar.KeyDownAsync(new KeyboardEventArgs { Key = "ArrowUp" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(rail.Find("[data-utility-rail-action='trust-privacy']").GetAttribute("tabindex")).IsEqualTo("0");

        await toolbar.KeyDownAsync(new KeyboardEventArgs { Key = "Home" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(rail.Find("[data-utility-rail-action='inspector']").GetAttribute("tabindex")).IsEqualTo("0");

        await rail.Find("[data-utility-rail-action='import']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(clicked).IsEqualTo(WorkspaceUtilityKind.Import);

        // Switching ToolbarLabelsMode to "icons-only" updates CurrentRenderState and omits visible text labels while keeping accessible attributes.
        rail.Render(parameters => parameters.Add(item => item.ToolbarLabelsMode, "icons-only"));
        await Assert.That(rail.Find("[data-workspace-utility-rail]").GetAttribute("data-toolbar-labels")).IsEqualTo("icons-only");
        await Assert.That(rail.FindAll("[data-utility-rail-label]")).IsEmpty();
        await Assert.That(rail.FindAll("button[data-utility-rail-action]")).Count().IsEqualTo(5);

        // When ImportAvailable is false, Import button is omitted cleanly.
        rail.Render(parameters => parameters.Add(item => item.ImportAvailable, value: false));
        await Assert.That(rail.FindAll("[data-utility-rail-action='import']")).IsEmpty();
        await Assert.That(rail.FindAll("button[data-utility-rail-action]")).Count().IsEqualTo(4);
    }

    [Test]
    public async Task UtilityDockWidthBudgetProtects420PxCanvasAcrossBreakpointsWith44PxRail()
    {
        var state = new DockLayoutState();
        state.Register(BrowserDockPanels.StartNav, EmptyContent);
        state.Register(BrowserDockPanels.Inspector, EmptyContent);
        state.Open(BrowserDockPanels.StartNavId);

        // 1440px multi-section Configure (834px floor = 790 + 44 rail): StartNav stays docked while utilities closed (1184 >= 834).
        state.UpdateViewport(1440, isMobile: false, DockScope.Shell, 420);
        state.UpdateViewport(1440, isMobile: false, DockScope.Workspace, 834);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsFalse();

        // Opening 360px utility at 1440px -> 1440 - 256 - 360 = 824 < 834 -> StartNav yields deliberately to overlay while End Dock stays docked.
        state.OpenExclusive(BrowserDockPanels.InspectorId);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsFalse();

        // At 1536px -> 1536 - 256 - 360 = 920 >= 834 -> both StartNav and End Dock stay docked side by side.
        state.UpdateViewport(1536, isMobile: false, DockScope.Workspace, 834);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsFalse();
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsFalse();

        // At 1280px -> StartNav overlays while End Dock stays docked (1280 - 360 = 920 >= 834).
        state.UpdateViewport(1280, isMobile: false, DockScope.Workspace, 834);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsFalse();

        // At 1149px -> End Dock (360) cannot fit (789 < 834), yields to overlay while StartNav stays docked (893 >= 834).
        state.UpdateViewport(1149, isMobile: false, DockScope.Workspace, 834);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsTrue();
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsFalse();

        // Single-section / Review / Files above 960px uses 464px floor (420 + 44 rail); 1149px fits both (1149 - 256 - 360 = 533 >= 464).
        state.UpdateViewport(1149, isMobile: false, DockScope.Workspace, 464);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsFalse();
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsFalse();

        // At 960px (rail hidden -> 420px floor), End Dock stays docked (600 >= 420) and StartNav overlays (344 < 420).
        state.UpdateViewport(960, isMobile: false, DockScope.Workspace, 420);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsFalse();

        // At 760px mobile -> both overlay.
        state.UpdateViewport(760, isMobile: true, DockScope.Workspace, 420);
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.StartNavId)!)).IsTrue();
        await Assert.That(state.ShouldRenderDockedPanelAsOverlay(state.GetPanel(BrowserDockPanels.InspectorId)!)).IsTrue();
    }
}
