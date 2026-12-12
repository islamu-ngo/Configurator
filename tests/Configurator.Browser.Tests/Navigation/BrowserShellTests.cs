namespace Configurator.Browser.Tests;

using Bunit;
using Configurator.Browser.Components.Configuration;
using Configurator.Browser.Layout;
using Configurator.Browser.Pages;
using Configurator.Browser.Services;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed partial class BrowserShellTests
{
    [Test]
    public async Task ClearingWorkspaceRetiresOldConsentActionsAndCreatesWorkingRecovery()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var editor = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));
        var oldConsent = editor.FindComponents<ConfigurationField>().Single(field => field.Instance.Path.SequenceEqual(["credential"])).Instance.RequestSecretConsent;
        await BrowserFixture.SelectPanelAsync(editor, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await editor.Find("#clear-workspace").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await editor.InvokeAsync(editor.Instance.BeginAsync).ConfigureAwait(continueOnCapturedContext: true);
        await editor.InvokeAsync(() => oldConsent.InvokeAsync()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.FindAll("[data-trust-privacy-panel]")).IsEmpty();
        await editor.Find("[data-field='credential'] [data-action='field-secret-consent']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.FindAll("[data-trust-privacy-panel]")).Count().IsEqualTo(1);
        await Assert.That(editor.Find("#secret-consent").HasAttribute("checked")).IsFalse();
    }

    [Test]
    public async Task SearchResultCapturedBeforeAnAnswerEditCannotNavigate()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var shell = context.Render<NavMenu>();
        var editor = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));
        var form = editor.FindComponents<ConfigurationField>()[0].Instance.Form;
        await shell.Find("#configuration-search").InputAsync(new ChangeEventArgs { Value = "credential" }).ConfigureAwait(continueOnCapturedContext: true);
        var navigate = shell.FindComponent<ConfigurationDiscovery>().Instance.Navigate;
        await editor.InvokeAsync(() => form.EditValue(["hostname"], "synthetic-updated.test")).ConfigureAwait(continueOnCapturedContext: true);
        int focusCount = context.JSInterop.Invocations.Count(call => call.Identifier == "Blazor._internal.domWrapper.focus");
        await editor.InvokeAsync(() => navigate.InvokeAsync(new Configurator.Core.Definitions.DefinitionDiagnostic(Code: "discovery", FieldId: "credential"))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(context.JSInterop.Invocations.Count(call => call.Identifier == "Blazor._internal.domWrapper.focus")).IsEqualTo(focusCount);
        await Assert.That(shell.FindAll("[data-discovery-result]").Count).IsEqualTo(1);
        await Assert.That(form.InputRevision).IsEqualTo(1);
    }

    [Test]
    public async Task SecretSearchSelectionReachesConsentWithoutChangingAnswers()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var shell = context.Render<NavMenu>();
        var editor = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));
        var form = editor.FindComponents<ConfigurationField>()[0].Instance.Form;
        await shell.Find("#configuration-search").InputAsync(new ChangeEventArgs { Value = "credential" }).ConfigureAwait(continueOnCapturedContext: true);
        await shell.Find("[data-discovery-result='credential'] button").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.FindAll("[data-discovery-result]")).IsEmpty();
        await Assert.That(editor.Find("#secret-consent").HasAttribute("checked")).IsFalse();
        await Assert.That(editor.FindAll("[data-trust-privacy-panel]")).Count().IsEqualTo(1);
        await Assert.That(editor.Find("[data-workflow-step='configure']").GetAttribute("aria-current")).IsEqualTo("step");
        await Assert.That(form.InputRevision).IsEqualTo(0);
        await Assert.That(form.CanEdit(["credential"])).IsFalse();
        await Assert.That(context.JSInterop.Invocations.Last(call => call.Identifier == "Blazor._internal.domWrapper.focus").Arguments[0]).IsNotNull();
        await editor.Find("[data-action='close-dock-panel']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.FindAll("[data-trust-privacy-panel]")).IsEmpty();
        await shell.Find("button[aria-controls='workspace-search-results']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await shell.Find("[data-discovery-result='credential'] button").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(editor.FindAll("[data-trust-privacy-panel]")).Count().IsEqualTo(1);
    }

    [Test]
    public async Task ClosedSearchReflectsExternalQueryAndCurrentWorkspaceWhenReopened()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var shell = context.Render<NavMenu>();
        var editor = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));
        var form = editor.FindComponents<ConfigurationField>()[0].Instance.Form;
        await editor.InvokeAsync(() => form.SetDiscovery("hostname")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.Find("#configuration-search").GetAttribute("value")).IsEqualTo("hostname");
        await Assert.That(shell.FindAll("[data-discovery-result]")).IsEmpty();
        await editor.InvokeAsync(() => form.EditValue(["hostname"], "synthetic-local.test")).ConfigureAwait(continueOnCapturedContext: true);
        var search = shell.FindComponent<WorkspaceSearch>();
        long generation = context.Services.GetRequiredService<WorkspaceSearchState>().Generation;
        await search.InvokeAsync(() => search.Instance.OpenAsync(generation)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.FindAll("[data-discovery-result]").Count).IsEqualTo(1);
        await Assert.That(form.DiscoveryQuery).IsEqualTo("hostname");
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("synthetic-local.test");
    }

    [Test]
    public async Task RetiredEditorDisposalLeavesCurrentSearchAndEscapeUsable()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var shell = context.Render<NavMenu>();
        var previous = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));
        var search = shell.FindComponent<WorkspaceSearch>();
        long retiredGeneration = context.Services.GetRequiredService<WorkspaceSearchState>().Generation;
        var current = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));
        var form = current.FindComponents<ConfigurationField>()[0].Instance.Form;
        await previous.InvokeAsync(() => previous.Instance.DisposeAsync().AsTask()).ConfigureAwait(continueOnCapturedContext: true);
        await search.InvokeAsync(() => search.Instance.OpenAsync(retiredGeneration)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.FindAll("[data-discovery-result]")).IsEmpty();
        await shell.Find("#configuration-search").InputAsync(new() { Value = "hostname" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.FindAll("[data-discovery-result]").Count).IsEqualTo(1);
        await shell.Find(".workspace-search").KeyDownAsync(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.FindAll("[data-discovery-result]")).IsEmpty();
        await Assert.That(form.DiscoveryQuery).IsEqualTo("hostname");
        await Assert.That(form.InputRevision).IsEqualTo(0);
        await Assert.That(form.CanEdit(["credential"])).IsFalse();
    }

    [Test]
    public async Task RetiredSearchOwnerCannotClearOrRetargetTheCurrentWorkspace()
    {
        using var previousForm = new DefinitionFormModel(BrowserFixture.Definition.Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        using var currentForm = new DefinitionFormModel(BrowserFixture.Definition.Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        currentForm.EditValue(["mode"], "single");
        var search = new WorkspaceSearchState();
        object previous = new();
        object current = new();
        long previousLease = search.Register(previous, () => previousForm.DiscoveryQuery,
            previousForm.SetDiscovery, builder => builder.AddContent(0, "Previous public metadata"));
        long currentLease = search.Register(current, () => currentForm.DiscoveryQuery,
            currentForm.SetDiscovery, builder => builder.AddContent(0, "Current public metadata"));

        search.Release(previous, previousLease);
        await Assert.That(search.IsActive).IsTrue();
        search.Search(currentLease, "hostname");
        search.Search(previousLease, "credential");

        await Assert.That(search.Query).IsEqualTo("hostname");
        await Assert.That(currentForm.DiscoveryQuery).IsEqualTo("hostname");
        await Assert.That(previousForm.DiscoveryQuery).IsEqualTo("");
        await Assert.That(currentForm.InputRevision).IsEqualTo(1);
        await Assert.That(currentForm.Snapshot().Values["mode"].GetString()).IsEqualTo("single");
        await Assert.That(currentForm.CanEdit(["credential"])).IsFalse();
        search.Release(current, currentLease);
        await Assert.That(search.IsActive).IsFalse();
        await Assert.That(search.Content).IsNull();
        await Assert.That(search.Query).IsEqualTo("");
    }

    [Test]
    public async Task RetiredRegistrationCannotReleaseReplacementWithinTheSameEditor()
    {
        using var form = new DefinitionFormModel(BrowserFixture.Definition.Preparation);
        var search = new WorkspaceSearchState();
        object editor = new();
        long previousLease = search.Register(editor, () => form.DiscoveryQuery,
            form.SetDiscovery, builder => builder.AddContent(0, "Public metadata"));
        long currentLease = search.Register(editor, () => form.DiscoveryQuery,
            form.SetDiscovery, builder => builder.AddContent(0, "Replacement metadata"));

        search.Release(editor, previousLease);
        search.Search(currentLease, "hostname");

        await Assert.That(search.IsActive).IsTrue();
        await Assert.That(form.DiscoveryQuery).IsEqualTo("hostname");
        await Assert.That(form.InputRevision).IsEqualTo(0);
    }

    [Test]
    public async Task ShellProvidesNamedRoutesMainSkipAndLocalSourceWhenDirectoryUnavailable()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.AddSingleton<Configurator.Presentation.Store.IDefinitionStoreProvider>(
            new TestDefinitionStoreProvider(
                _ => Task.FromException<IReadOnlyList<Configurator.Presentation.Store.DefinitionStoreProject>>(
                    new Configurator.Presentation.Store.DefinitionStoreException("store-unavailable"))));
        var component = context.Render<App>();
        await Assert.That(component.FindAll("main")).Count().IsEqualTo(1);
        await Assert.That(component.Find("a[href='#main-content']").TextContent).IsEqualTo("Skip to main content");
        await Assert.That(component.Find("main").GetAttribute("id")).IsEqualTo("main-content");
        await Assert.That(component.FindAll("h1")).Count().IsEqualTo(1);
        await Assert.That(component.Find("nav[aria-label='Application navigation'] a[href='']").TextContent).IsNotEmpty();
        await Assert.That(component.FindAll("nav[aria-label='Application navigation'] a[href='store']")).IsEmpty();
        await Assert.That(component.Find("nav[aria-label='Application navigation'] a[href='open']").TextContent).IsNotEmpty();
        await Assert.That(component.Find("nav[aria-label='Application navigation'] a[href='help']").TextContent).IsEqualTo("Help");
        await Assert.That(component.FindAll("header .nav-menu__brand")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll("footer")).Count().IsEqualTo(1);
        await Assert.That(component.FindComponents<WorkspaceSearch>()).Count().IsEqualTo(1);
        await Assert.That(component.FindComponents<WorkspaceNavigationGuard>()).Count().IsEqualTo(1);
        await Assert.That(component.FindAll("[data-code='store-unavailable']")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll("a[href^='launch/']")).Count().IsEqualTo(1);
        var help = context.Render<Help>();
        await Assert.That(help.FindAll("h1")).Count().IsEqualTo(1);
        await Assert.That(help.Find("a[href='open']").TextContent).IsNotEmpty();
    }

    [Test]
    public async Task NavigationDisclosureSupportsEscapeCloseAndReturnsFocusToItsTrigger()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<NavMenu>();
        const string trigger = "button[aria-controls='application-navigation']";
        await Assert.That(component.Find(trigger).TextContent).IsEqualTo("Menu");
        await Assert.That(component.Find(trigger).GetAttribute("aria-expanded")).IsEqualTo("false");
        await Assert.That(component.Find("#application-navigation").GetAttribute("aria-label")).IsEqualTo("Application navigation");
        await component.Find(trigger).ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find(trigger).GetAttribute("aria-expanded")).IsEqualTo("true");
        await component.Find("nav").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find(trigger).GetAttribute("aria-expanded")).IsEqualTo("false");
        await Assert.That(context.JSInterop.Invocations.Count(call => call.Identifier == "Blazor._internal.domWrapper.focus")).IsEqualTo(1);
        object menuFocusTarget = context.JSInterop.Invocations.Last(call => call.Identifier == "Blazor._internal.domWrapper.focus").Arguments[0]!;

        await component.Find(trigger).ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find(trigger).KeyDownAsync(new KeyboardEventArgs { Key = "Escape" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find(trigger).GetAttribute("aria-expanded")).IsEqualTo("false");
        await component.Find(trigger).ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("nav button").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find(trigger).GetAttribute("aria-expanded")).IsEqualTo("false");
        await Assert.That(context.JSInterop.Invocations.Count(call => call.Identifier == "Blazor._internal.domWrapper.focus")).IsEqualTo(3);
        await Assert.That(context.JSInterop.Invocations.Last(call => call.Identifier == "Blazor._internal.domWrapper.focus").Arguments[0]).IsEqualTo(menuFocusTarget);
    }

    [Test]
    public async Task NavigationSelectionClosesTheDisclosureWithoutReplacingSearch()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<NavMenu>();
        var search = component.FindComponent<WorkspaceSearch>().Instance;
        await component.Find("button[aria-controls='application-navigation']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("nav a[href='open']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("button[aria-controls='application-navigation']").GetAttribute("aria-expanded")).IsEqualTo("false");
        await Assert.That(ReferenceEquals(objA: component.FindComponent<WorkspaceSearch>().Instance, objB: search)).IsTrue();
    }

    [Test]
    public async Task TopBarProvidesQuickThemeLanguageAndSettingsWithoutSidebarSettingsDisclosure()
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<NavMenu> component = context.Render<NavMenu>();
        IRenderedComponent<Microsoft.AspNetCore.Components.IComponent> surface = BrowserFixture.PopoverSurface(context, component);

        await Assert.That(component.FindAll("nav #navigation-settings")).IsEmpty();
        await Assert.That(component.FindAll("header [data-action='toggle-language-picker']")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll("header [data-action='toggle-theme-switcher']")).Count().IsEqualTo(1);
        await Assert.That(component.FindAll("header [data-action='open-settings']")).Count().IsEqualTo(1);

        await component.Find("[data-action='toggle-theme-switcher']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(surface.FindAll("[data-theme-preset]")).Count().IsEqualTo(8);
        await Assert.That(surface.FindAll("[data-theme-mode]")).Count().IsEqualTo(5);
        await Assert.That(component.Find("button[aria-controls='application-navigation']").GetAttribute("aria-expanded")).IsEqualTo("false");

        await component.Find("[data-action='toggle-language-picker']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(surface.FindAll("[data-locale='en']")).Count().IsEqualTo(1);
        await Assert.That(surface.FindAll("[data-locale='ar']")).Count().IsEqualTo(1);
    }

    [Test]
    public async Task NamedAppearanceControlsPreserveCurrentRouteAndMainContent()
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<App> component = context.Render<App>();
        string heading = component.Find("h1").TextContent;
        string route = context.Services.GetRequiredService<NavigationManager>().Uri;

        await component.Find("[data-action='toggle-theme-switcher']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-theme-preset='emerald-green']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-action='toggle-theme-switcher']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-theme-mode='darkhighcontrast']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.Find("h1").TextContent).IsEqualTo(heading);
        await Assert.That(context.Services.GetRequiredService<NavigationManager>().Uri).IsEqualTo(route);

        await component.Find("[data-action='toggle-language-picker']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-locale='ar']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find(".main-layout").GetAttribute("dir")).IsEqualTo("rtl");
        await Assert.That(context.Services.GetRequiredService<NavigationManager>().Uri).IsEqualTo(route);
    }

    [Test]
    public async Task PreferenceChangesRefreshTheSwitcherWithoutRecreatingItsParent()
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<ThemeQuickSwitcher> component = context.Render<ThemeQuickSwitcher>();
        IRenderedComponent<Microsoft.AspNetCore.Components.IComponent> surface = BrowserFixture.PopoverSurface(context, component);
        AppearanceThemeService service = context.Services.GetRequiredService<AppearanceThemeService>();

        await component.InvokeAsync(async () =>
        {
            await service.SetThemePresetAsync("abyssal-dark").ConfigureAwait(continueOnCapturedContext: true);
            await service.SetModeAsync("dark").ConfigureAwait(continueOnCapturedContext: true);
            await service.SetDirectionAsync("rtl").ConfigureAwait(continueOnCapturedContext: true);
        }).ConfigureAwait(continueOnCapturedContext: true);

        await component.Find("[data-action='toggle-theme-switcher']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(surface.Find("[data-theme-preset='abyssal-dark']").GetAttribute("aria-pressed")).IsEqualTo("true");
        await Assert.That(surface.Find("[data-theme-mode='dark']").GetAttribute("aria-pressed")).IsEqualTo("true");
    }

    [Test]
    public async Task AppearanceChangesPreserveCurrentAnswersAndPreparedOutput()
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var exports = context.JSInterop.SetupModule("./js/browser-artifacts.js");
        exports.SetupVoid("open", _ => true).SetVoidResult();
        exports.Setup<bool>("copy", _ => true).SetResult(result: true);
        exports.SetupVoid("invalidate", _ => true).SetVoidResult();
        context.Services.GetRequiredService<NavigationManager>().NavigateTo($"launch/{BrowserFixture.Family}?digest={BrowserFixture.Definition.Digest.Value}");
        IRenderedComponent<App> component = context.Render<App>();
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "synthetic.example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find(".configuration-editor__artifact button").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        byte[] before = (byte[])exports.Invocations.Single(call => call.Identifier == "open").Arguments[2]!;

        await component.Find("[data-action='toggle-theme-switcher']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-theme-preset='emerald-green']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-action='toggle-theme-switcher']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-theme-mode='dark']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => context.Services.GetRequiredService<AppearanceThemeService>().SetDirectionAsync("rtl").AsTask()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("a[href='#main-content']").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.FindAll(".configuration-editor__artifact")).Count().IsEqualTo(1);
        await component.Find(".configuration-editor__artifact button").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        byte[] after = (byte[])exports.Invocations.Last(call => call.Identifier == "open").Arguments[2]!;
        await Assert.That(after).IsEquivalentTo(before);
        await Assert.That(exports.Invocations.Count(call => call.Identifier == "open")).IsEqualTo(1);
        await Assert.That(exports.Invocations.Count(call => call.Identifier == "copy")).IsEqualTo(2);
        await Assert.That(exports.Invocations.Any(call => call.Identifier == "invalidate")).IsFalse();
        await Assert.That(context.JSInterop.Invocations.Any(call => call.Identifier == "Blazor._internal.domWrapper.focus")).IsTrue();
    }
}
