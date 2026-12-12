namespace Configurator.Browser.Tests;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Browser.Components.Configuration;
using Configurator.Browser.Layout;
using Configurator.Browser.Pages;
using Configurator.Browser.Services.Docking;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed partial class BrowserShellTests
{
    [Test]
    public async Task CleanFormBoundaryRemovesBottomAccordionsUsesSemanticGroupWrapperAndExposesHeaderCustodyControls()
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<MainLayout> component = BrowserFixture.RenderWorkspace(context, BrowserFixture.Definition);

        // S01: Semantic <div role="group"> replaces outer <fieldset>; zero legacy bottom clutter blocks render.
        AngleSharp.Dom.IElement controls = component.Find(".configuration-editor__controls");
        await Assert.That(controls.TagName.Equals("DIV", StringComparison.OrdinalIgnoreCase)).IsTrue();
        await Assert.That(controls.GetAttribute("role")).IsEqualTo("group");
        await Assert.That(component.FindAll("[data-returning-entry]")).IsEmpty();
        await Assert.That(component.FindAll(".configuration-editor__view-options")).IsEmpty();
        await Assert.That(component.FindAll("#configuration-locale")).IsEmpty();
        await Assert.That(component.FindAll("details[data-import-panel]")).IsEmpty();
        await Assert.That(component.FindAll("details[data-profile-panel]")).IsEmpty();
        await Assert.That(component.FindAll("details[data-secret-consent]")).IsEmpty();
        await Assert.That(component.FindAll(".configuration-editor__boundary")).IsEmpty();
        await Assert.That(component.FindAll("#workspace-advanced-options [data-editing-mode]")).IsEmpty();
        await Assert.That(component.FindAll("#workspace-advanced-options [data-action='toggle-inspector']")).IsEmpty();
        await Assert.That(component.FindAll("#workspace-advanced-options [data-workspace-consent-chip]")).IsEmpty();

        // S04 & S06: Header promotes interactive consent chip, unlocked Revoke control, and narrow MudMenu Tools trigger.
        AngleSharp.Dom.IElement header = component.Find("header.workspace-header");
        AngleSharp.Dom.IElement consentChip = header.QuerySelector("[data-workspace-consent-chip]")!;
        await Assert.That(consentChip).IsNotNull();
        await Assert.That(consentChip.GetAttribute("data-consent-active")).IsEqualTo("false");
        await Assert.That(header.QuerySelectorAll("[data-action='revoke-secret-entry']").Length).IsEqualTo(0);
        await Assert.That(header.QuerySelectorAll("[data-action='open-workspace-tools']").Length).IsEqualTo(1);

        // S01 & S02: Quiet status footer opens Trust & Privacy cleanly; scoped WeakRef focus save & restore run with preventScroll.
        AngleSharp.Dom.IElement footer = component.Find("[data-workspace-status-footer]");
        await footer.QuerySelector("[data-action='open-trust-privacy-footer']")!.ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-trust-privacy-panel]")).Count().IsEqualTo(1);
        await Assert.That(context.JSInterop.Invocations.Any(call =>
            call.Identifier == "saveActiveElement"
            && call.Arguments.Count > 0
            && call.Arguments[0]?.ToString() == "workspace-utility")).IsTrue();

        await component.Find("#secret-consent").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("header.workspace-header [data-workspace-consent-chip]").GetAttribute("data-consent-active")).IsEqualTo("true");
        await Assert.That(component.FindAll("header.workspace-header [data-action='revoke-secret-entry']")).Count().IsEqualTo(1);

        await component.Find("[data-action='close-dock-panel']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-trust-privacy-panel]")).IsEmpty();
        await Assert.That(context.JSInterop.Invocations.Any(call =>
            call.Identifier == "restoreFocus"
            && call.Arguments.Count >= 3
            && Equals(objA: call.Arguments[1], objB: true)
            && call.Arguments[2]?.ToString() == "workspace-utility")).IsTrue();

        // Narrow Tools MudMenu opens any utility in-context.
        await component.Find("header.workspace-header [data-action='open-workspace-tools']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<IComponent> popover = BrowserFixture.PopoverSurface(context, component);
        await popover.Find("[data-tools-utility='profiles']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("#dock-panel-heading-workspace-profiles")).Count().IsEqualTo(1);
    }

    [Test]
    public async Task UtilityWorkbenchOperatesInContextAcrossAllStagesAndCtrlKSurfacesBrowserCommands()
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<MainLayout> component = BrowserFixture.RenderWorkspace(context, BrowserFixture.Definition);
        IRenderedComponent<ConfigurationEditor> editor = component.FindComponent<ConfigurationEditor>();
        DockLayoutState dockState = context.Services.GetRequiredService<DockLayoutState>();

        // Move to Review stage: rail remains mounted, workspace width floor stays protected at 500px (420 + 80px labeled rail),
        // and opening Trust & Privacy keeps user on Review stage without yanking back to Configure.
        await BrowserFixture.SelectPanelAsync(component, "review").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-workflow-step='review']").GetAttribute("aria-current")).IsEqualTo("step");
        await Assert.That(component.FindAll("[data-workspace-utility-rail]")).Count().IsEqualTo(1);
        IRenderedComponent<Configurator.Browser.Components.Docking.DockLayoutHost> workspaceHost = component
            .FindComponents<Configurator.Browser.Components.Docking.DockLayoutHost>()
            .Single(host => host.Instance.Scope == DockScope.Workspace);
        await Assert.That(workspaceHost.Instance.MinimumContentWidth).IsEqualTo(500);

        await component.Find("[data-utility-rail-action='trust-privacy']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-trust-privacy-panel]")).Count().IsEqualTo(1);
        await Assert.That(component.Find("[data-workflow-step='review']").GetAttribute("aria-current")).IsEqualTo("step");

        // Switch to Files stage: rail and Import utility operate in-context without leaving Files.
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-workflow-step='prepare']").GetAttribute("aria-current")).IsEqualTo("step");
        await component.Find("[data-utility-rail-action='import']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-import-panel]")).Count().IsEqualTo(1);
        await Assert.That(component.Find("[data-workflow-step='prepare']").GetAttribute("aria-current")).IsEqualTo("step");

        // Ctrl+K exposes wired OpenDocumentEditor + Browser surface commands (import, profiles, trust-privacy).
        await component.Find("#configuration-search").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-command-id='OpenDocumentEditor']")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll("[data-browser-command-id='browser.open-import']")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll("[data-browser-command-id='browser.open-profiles']")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll("[data-browser-command-id='browser.open-trust-privacy']")).Count().IsEqualTo(1);

        await component.Find("[data-command-id='OpenDocumentEditor']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-developer-panel]")).Count().IsEqualTo(1);

        // At <= 960px viewport width, workspace minimum content width drops back to 420px because rail hides.
        await component.InvokeAsync(() => dockState.UpdateViewport(960, isMobile: false, DockScope.Workspace, 420)).ConfigureAwait(continueOnCapturedContext: true);
        await editor.InvokeAsync(() => editor.Render()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspaceHost.Instance.MinimumContentWidth).IsEqualTo(420);
    }

    [Test]
    public async Task MobileTopbarSearchTriggerUsesAccessibleIconButtonAndExpandsOnClick()
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<MainLayout> component = BrowserFixture.RenderWorkspace(context, BrowserFixture.Definition);

        var trigger = component.Find("[data-action='open-workspace-search']");
        await Assert.That(trigger.GetAttribute("aria-label")).IsEqualTo(Configurator.Browser.Resources.BrowserStrings.Get(key: "OpenSettingSearch", locale: "en"));
        await Assert.That(trigger.GetAttribute("aria-expanded")).IsEqualTo("false");
        await Assert.That(trigger.QuerySelector("svg")).IsNotNull();

        await trigger.ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-action='open-workspace-search']").GetAttribute("aria-expanded")).IsEqualTo("true");
        await Assert.That(component.FindAll("#workspace-search-results")).Count().IsEqualTo(1);
    }

    [Test]
    public async Task AllFiveWorkspaceUtilitiesRenderUnifiedDockPanelHeaderWithoutDuplicateInternalCloseButtons()
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<MainLayout> app = BrowserFixture.RenderWorkspace(context, BrowserFixture.Definition);

        (string Action, string ExpectedHeadingId)[] utilities =
        [
            ("inspector", "dock-panel-heading-workspace-inspector"),
            ("document", "dock-panel-heading-workspace-document-json"),
            ("import", "dock-panel-heading-workspace-import"),
            ("profiles", "dock-panel-heading-workspace-profiles"),
            ("trust-privacy", "dock-panel-heading-workspace-trust-privacy")
        ];

        string[] legacyCloseSelectors =
        [
            "[data-action='close-inspector-pane']",
            "[data-action='close-document-json-dock']",
            "[data-action='close-import-panel']",
            "[data-action='close-profile-panel']",
            "[data-action='close-trust-privacy-panel']"
        ];

        foreach ((string action, string expectedHeadingId) in utilities)
        {
            await app.Find($"[data-utility-rail-action='{action}']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

            await Assert.That(app.FindAll("[data-dock-panel-header]")).Count().IsEqualTo(1);
            var heading = app.Find($"[data-dock-panel-header] h3#{expectedHeadingId}");
            await Assert.That(heading.GetAttribute("tabindex")).IsEqualTo("-1");
            await Assert.That(string.IsNullOrWhiteSpace(heading.TextContent)).IsFalse();
            await Assert.That(app.FindAll("[data-dock-panel-header] [data-action='close-dock-panel']")).Count().IsEqualTo(1);

            foreach (string legacySelector in legacyCloseSelectors)
                await Assert.That(app.FindAll(legacySelector)).IsEmpty();

            if (action is "profiles" or "document")
            {
                await Assert.That(context.JSInterop.Invocations.Any(call =>
                    call.Identifier == "setFocusById"
                    && call.Arguments.Count >= 1
                    && string.Equals(a: call.Arguments[0]?.ToString(), b: expectedHeadingId, StringComparison.Ordinal))).IsTrue();
            }

            await app.Find("[data-action='close-dock-panel']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(app.FindAll("[data-dock-panel-header]")).IsEmpty();
        }
    }

    [Test]
    [Arguments(1440, false)]
    [Arguments(900, true)]
    public async Task DirtyDocumentJsonUnifiedHostCloseTriggersResolutionGuardInBothDockedAndOverlayModes(int viewportWidth, bool expectOverlay)
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var bridge = new DocumentCloseGuardBoundary(context.JSInterop.JSRuntime);
        await using var bridgeLifetime = bridge.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<IJSRuntime>(bridge);
        DockLayoutState dockState = context.Services.GetRequiredService<DockLayoutState>();

        IRenderedComponent<MainLayout> app = BrowserFixture.RenderWorkspace(context, BrowserFixture.Definition);
        await app.InvokeAsync(() =>
        {
            dockState.UpdateViewport(viewportWidth, isMobile: false, DockScope.Shell, DockLayoutState.DefaultMinimumContentWidth);
            dockState.UpdateViewport(viewportWidth, isMobile: false, DockScope.Workspace, expectOverlay ? 700 : 500);
        }).ConfigureAwait(continueOnCapturedContext: true);

        await BrowserFixture.OpenWorkspaceUtilityAsync(app, "document").ConfigureAwait(continueOnCapturedContext: true);
        var panel = app.FindComponent<ConfigurationDeveloper>();
        await panel.InvokeAsync(() => panel.Instance.Form.SetSecretEntryEnabled(enabled: true)).ConfigureAwait(continueOnCapturedContext: true);
        await bridge.Mounted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await panel.InvokeAsync(() => bridge.ChangeAsync("""{"answerContractVersion":"0.0.1","values":{"mode":"single","hostname":"dirty-close.example.test"},"omitted":[]}""")).ConfigureAwait(continueOnCapturedContext: true);

        DockPanelEntry entry = dockState.GetPanel(BrowserDockPanels.DocumentJsonId)!;
        await Assert.That(dockState.ShouldRenderDockedPanelAsOverlay(entry)).IsEqualTo(expectOverlay);

        // Clicking unified DockPanelHost close button MUST invoke ResolvePendingAsync and refuse to discard/close while dirty.
        Task? closeTask = null;
        await app.InvokeAsync(() =>
        {
            closeTask = app.Find("[data-dock-panel-close='workspace.document-json']").ClickAsync(new MouseEventArgs());
        }).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(closeTask!.IsCompleted).IsFalse();
        await Assert.That(app.FindAll("[data-developer-resolution]")).Count().IsEqualTo(1);
        await Assert.That(dockState.GetPanel(BrowserDockPanels.DocumentJsonId)!.State.IsOpen).IsTrue();
        await Assert.That(bridge.Active).IsTrue();

        // Choosing "stay" keeps the document open and preserves the active editor lease.
        await app.Find("[data-action='developer-resolve-stay']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await closeTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(dockState.GetPanel(BrowserDockPanels.DocumentJsonId)!.State.IsOpen).IsTrue();
        await Assert.That(bridge.Active).IsTrue();

        // Choosing "discard" cleanly retires the editor lease and closes the unified drawer.
        Task? discardCloseTask = null;
        await app.InvokeAsync(() =>
        {
            discardCloseTask = app.Find("[data-dock-panel-close='workspace.document-json']").ClickAsync(new MouseEventArgs());
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(app.FindAll("[data-developer-resolution]")).Count().IsEqualTo(1);
        await app.Find("[data-action='developer-resolve-discard']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await discardCloseTask!.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(dockState.GetPanel(BrowserDockPanels.DocumentJsonId)!.State.IsOpen).IsFalse();
        await Assert.That(bridge.Active).IsFalse();
    }

    [Test]
    [Arguments("en", "ltr")]
    [Arguments("ar", "rtl")]
    public async Task QuickTourLaunchesStrictlyOnUserActionFromShortcutsOrHelpNavigatesFourStepsAndWritesZeroStorage(string locale, string direction)
    {
        JsonNode document = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        document["locales"] = new JsonArray("ar", "en");
        document["localization"] = JsonNode.Parse("""
            {"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}}
            """);
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(document.ToJsonString()));

        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<MainLayout> app = context.Render<MainLayout>(parameters => parameters.Add(item => item.Body, builder =>
        {
            builder.OpenComponent<ConfigurationEditor>(0);
            builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), definition);
            builder.AddAttribute(2, name: nameof(ConfigurationEditor.InitialLocale), value: locale);
            builder.CloseComponent();
        }));

        // Never auto-opens on fresh workspace launch.
        await Assert.That(app.FindAll("[data-onboarding-cue]")).IsEmpty();
        await Assert.That(app.FindAll("[data-quick-tour]")).IsEmpty();

        int storageWritesBefore = context.JSInterop.Invocations.Count(call =>
            call.Identifier is "write" or "localStorage.setItem" or "sessionStorage.setItem");

        // Trigger explicitly from Keyboard Shortcuts dialog (?).
        await app.Find(".configuration-editor").KeyDownAsync(new KeyboardEventArgs { Key = "?" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(app.FindAll("[data-shortcuts-dialog]")).Count().IsEqualTo(1);
        await Assert.That(app.FindAll("[data-action='start-quick-tour']")).Count().IsEqualTo(1);
        await app.Find("[data-action='start-quick-tour']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        var tour = app.Find("[data-quick-tour]");
        await Assert.That(tour.GetAttribute("lang")).IsEqualTo(locale);
        await Assert.That(tour.GetAttribute("dir")).IsEqualTo(direction);
        await Assert.That(tour.GetAttribute("data-quick-tour-step")).IsEqualTo("1");
        await Assert.That(tour.GetAttribute("data-quick-tour-total")).IsEqualTo("4");
        await Assert.That(tour.TextContent).Contains(Configurator.Browser.Resources.BrowserStrings.Get(key: "QuickTourStep1Title", locale: locale));

        // Navigate Next -> Back -> Next -> Next -> Next -> Finish.
        await app.Find("[data-action='quick-tour-next']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(app.Find("[data-quick-tour]").GetAttribute("data-quick-tour-step")).IsEqualTo("2");
        await app.Find("[data-action='quick-tour-back']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(app.Find("[data-quick-tour]").GetAttribute("data-quick-tour-step")).IsEqualTo("1");
        await app.Find("[data-action='quick-tour-next']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await app.Find("[data-action='quick-tour-next']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await app.Find("[data-action='quick-tour-next']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(app.Find("[data-quick-tour]").GetAttribute("data-quick-tour-step")).IsEqualTo("4");

        int restoreBefore = context.JSInterop.Invocations.Count(call => call.Identifier == "restoreFocus");
        await app.Find("[data-action='quick-tour-finish']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(app.FindAll("[data-quick-tour]")).IsEmpty();
        await Assert.That(context.JSInterop.Invocations.Count(call => call.Identifier == "restoreFocus"))
            .IsGreaterThan(restoreBefore);

        // Also triggerable directly from /help page and dismissible via Escape with zero storage writes.
        var help = context.Render<Help>(parameters => parameters.AddCascadingValue((locale, direction)));
        await Assert.That(help.FindAll("[data-action='start-quick-tour']")).Count().IsEqualTo(1);
        await help.Find("[data-action='start-quick-tour']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(app.FindAll("[data-quick-tour]")).Count().IsEqualTo(1);

        await app.Find("[data-quick-tour]").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(app.FindAll("[data-quick-tour]")).IsEmpty();

        int storageWritesAfter = context.JSInterop.Invocations.Count(call =>
            call.Identifier is "write" or "localStorage.setItem" or "sessionStorage.setItem");
        await Assert.That(storageWritesAfter).IsEqualTo(storageWritesBefore);
    }

    private sealed class DocumentCloseGuardBoundary(IJSRuntime fallback) : IJSRuntime, IJSInProcessObjectReference
    {
        private byte[] _source = [];
        internal TaskCompletionSource Mounted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal ConfigurationDeveloper? Owner { get; private set; }
        internal long Generation { get; private set; }
        internal long Version { get; private set; }
        internal bool Active { get; private set; }

        internal Task ChangeAsync(string text)
        {
            CryptographicOperations.ZeroMemory(_source);
            _source = Encoding.UTF8.GetBytes(text);
            Version++;
            return Owner!.OnEditorChangedAsync(generation: Generation, version: Version, dirty: true, historyLimited: false);
        }

        public TValue Invoke<TValue>(string identifier, params object?[]? args)
        {
            if (identifier == "retire" && args is not null && (long)args[0]! >= Generation)
                Retire();
            return default!;
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "import" && args is [string path] && (path == "./js/configuration-developer.js" || path == "./js/configuration-rendering.js"))
                return ValueTask.FromResult((TValue)(object)this);
            if (identifier == "createBridge")
                return ValueTask.FromResult((TValue)(object)this);
            if (identifier is "nextFrame" or "nextTask" or "metadata" or "diagnostics")
                return ValueTask.FromResult(default(TValue)!);
            if (identifier == "mount")
            {
                Generation = (long)args![0]!;
                Owner = ((DotNetObjectReference<ConfigurationDeveloper>)args[2]!).Value;
                var options = (ConfigurationDeveloper.EditorOptions)args[3]!;
                CryptographicOperations.ZeroMemory(_source);
                _source = options.Source.ToArray();
                Version = 1;
                Active = true;
                Mounted.TrySetResult();
                return ValueTask.FromResult((TValue)(object)Version);
            }
            if (identifier == "freeze")
                return ValueTask.FromResult((TValue)(object)true);
            if (identifier == "read")
                return ValueTask.FromResult((TValue)(object)_source.ToArray());
            if (identifier == "retire" && args is not null && (long)args[0]! >= Generation)
            {
                Retire();
                return ValueTask.FromResult(default(TValue)!);
            }

            return fallback.InvokeAsync<TValue>(identifier, cancellationToken, args);
        }

        private void Retire()
        {
            CryptographicOperations.ZeroMemory(_source);
            _source = [];
            Active = false;
        }

        public void Dispose()
        {
            Retire();
            Owner = null;
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
