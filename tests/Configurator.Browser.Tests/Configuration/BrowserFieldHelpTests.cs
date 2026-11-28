namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

public sealed class BrowserFieldHelpTests
{
    [Test]
    public async Task InspectorUsesTheFieldLocaleForAccessibleActionsAndKeepsPublicPaths()
    {
        await using var context = BrowserFixture.Context();
        var component = BrowserFixture.RenderWorkspace(context, BrowserFixture.Definition);
        var actions = component.FindComponents<ConfigurationFieldActions>()
            .Single(item => item.Instance.Path.Count == 1 && item.Instance.Path[0] == "hostname");
        actions.Render(parameters => parameters.Add(item => item.Locale, "ar"));
        await actions.Find("[data-action='field-help']").ClickAsync(new MouseEventArgs());
        var inspector = component.FindComponent<ConfigurationInspector>();
        await Assert.That(inspector.Instance.Locale).IsEqualTo("ar");
        await Assert.That(inspector.Find("[data-definition-path]").TextContent).IsEqualTo("hostname");
        var close = inspector.Find("[data-action='close-field-help']");
        await Assert.That(close.GetAttribute("aria-label")!.Any(character => character is >= '\u0600' and <= '\u06ff')).IsTrue();
        await close.ClickAsync(new MouseEventArgs());
        await Assert.That(component.FindAll("[role='dialog']")).IsEmpty();
    }

    [Test]
    public async Task OmissionMenuStaysClosedBetweenEditsAndReopensWithCurrentAnswer()
    {
        await using var context = BrowserFixture.Context();
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        JsonArray required = source["configuration"]!["required"]!.AsArray();
        required.Remove(required.Single(field => field!.GetValue<string>() == "hostname"));
        var definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var component = BrowserFixture.RenderWorkspace(context, definition);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        for (int edit = 0; edit < 2; edit++)
        {
            await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "synthetic-" + edit + ".test" });
            await Assert.That(component.FindAll("[role='menuitem']")).IsEmpty();
            await Assert.That(component.Find("[data-field='hostname'] button[aria-haspopup='menu']").GetAttribute("aria-expanded")).IsEqualTo("false");
            long revision = form.InputRevision;
            var omission = await BrowserFixture.OpenOmissionAsync(context, component, "hostname");
            await Assert.That(form.InputRevision).IsEqualTo(revision);
            await Assert.That(component.Find("[data-field='hostname'] button[aria-haspopup='menu']").GetAttribute("aria-expanded")).IsEqualTo("true");
            await omission.ClickAsync(new MouseEventArgs());
            await Assert.That(form.Snapshot().Values.ContainsKey("hostname")).IsFalse();
        }
    }

    [Test]
    public async Task UnchangedFieldActionsReadCurrentBindingDelegate()
    {
        await using var context = BrowserFixture.Context();
        var component = BrowserFixture.RenderWorkspace(context, BrowserFixture.Definition);
        var actions = component.FindComponents<ConfigurationFieldActions>()
            .Single(item => item.Instance.Path.Count == 1 && item.Instance.Path[0] == "hostname");
        Func<(IReadOnlyList<string>, IReadOnlyList<string>)> previous = () => (new[] { "old-artifact" }, new[] { "OLD_KEY" });
        Func<(IReadOnlyList<string>, IReadOnlyList<string>)> current = () => (new[] { "current-artifact" }, new[] { "CURRENT_KEY" });
        actions.Render(parameters => parameters.Add(item => item.GetBindings, previous));
        actions.Render(parameters => parameters.Add(item => item.GetBindings, current));
        await actions.Find("[data-action='field-help']").ClickAsync(new MouseEventArgs());
        var inspector = component.FindComponent<ConfigurationInspector>().Instance;
        await Assert.That(inspector.OutputArtifactIds.Count).IsEqualTo(1);
        await Assert.That(inspector.OutputArtifactIds[0]).IsEqualTo("current-artifact");
        await Assert.That(inspector.BindingKeys.Count).IsEqualTo(1);
        await Assert.That(inspector.BindingKeys[0]).IsEqualTo("CURRENT_KEY");
    }

    [Test]
    public async Task InspectorNamesItsDialogAndShowsOnlyInertPublicMetadata()
    {
        await using var context = BrowserFixture.Context();
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        BrowserFixture.WithField(source, "credential", """
            {"type":"string","title":"Service credential","x-configurator":{
              "sensitivity":"secret","detail":"basic","guidance":{
                "instructions":"Acquire this value locally and review target instructions.",
                "links":[{"title":"Public guide","url":"https://docs.example.test/configure"}]}}}
            """);
        source["artifacts"]![0]!["projection"] = JsonNode.Parse("""{"op":"object","members":{"CREDENTIAL":{"op":"copy","reference":{"scope":"root","path":"/credential"}}}}""");
        var definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var component = BrowserFixture.RenderWorkspace(context, definition);
        await BrowserFixture.SetSecretConsentAsync(component, true);
        await component.Find("[data-field='credential'] input").InputAsync(new ChangeEventArgs { Value = "synthetic-help-private-answer" });
        await component.Find("[data-field='credential'] [data-action='field-help']").ClickAsync(new MouseEventArgs());
        var dialog = component.Find("[role='dialog']");
        string titleId = dialog.GetAttribute("aria-labelledby")!;
        await Assert.That(component.Find("#" + titleId).TextContent.Length).IsGreaterThan(0);
        await Assert.That(dialog.QuerySelectorAll("script")).IsEmpty();
        await Assert.That(dialog.QuerySelector("[data-help-instructions]")!.ChildElementCount).IsEqualTo(0);
        await Assert.That(dialog.QuerySelector("[data-definition-path]")!.TextContent).IsEqualTo("credential");
        await Assert.That(dialog.TextContent).DoesNotContain("synthetic-help-private-answer");
        await Assert.That(dialog.QuerySelector("[data-output-key]")!.TextContent).IsEqualTo("CREDENTIAL");
        var link = dialog.QuerySelector("a")!;
        await Assert.That(link.GetAttribute("rel")).Contains("noopener");
        await Assert.That(link.GetAttribute("rel")).Contains("noreferrer");
        await Assert.That(link.GetAttribute("referrerpolicy")).IsEqualTo("no-referrer");
        await component.Find("[aria-label='Close field help']").ClickAsync(new MouseEventArgs());
        await Assert.That(component.FindAll("[role='dialog']")).IsEmpty();
    }

    [Test]
    [Arguments(false, true)]
    [Arguments(true, true)]
    [Arguments(true, false)]
    public async Task ConsentOrWorkspaceReplacementClosesOnlyItsRetiredFieldInspector(bool replace, bool consent)
    {
        await using var context = BrowserFixture.Context();
        var component = BrowserFixture.RenderWorkspace(context, BrowserFixture.Definition);
        var editor = component.FindComponent<ConfigurationEditor>();
        var form = editor.FindComponents<ConfigurationField>()[0].Instance.Form;
        if (consent) await editor.InvokeAsync(() => form.SetSecretEntryEnabled(true));
        await component.Find("[data-field='hostname'] [data-action='field-help']").ClickAsync(new MouseEventArgs());
        await Assert.That(component.FindAll("[role='dialog']").Count).IsEqualTo(1);
        if (replace) editor.Render(parameters => parameters.Add(item => item.Definition, BrowserFixture.Revision(2)));
        else await editor.InvokeAsync(() => form.SetSecretEntryEnabled(false));
        await Assert.That(component.FindAll("[role='dialog']")).IsEmpty();
        await component.Find("[data-field='hostname'] [data-action='field-help']").ClickAsync(new MouseEventArgs());
        await Assert.That(component.FindAll("[role='dialog']").Count).IsEqualTo(1);
        await component.Find("[aria-label='Close field help']").ClickAsync(new MouseEventArgs());
        await Assert.That(component.FindAll("[role='dialog']")).IsEmpty();
    }

    [Test]
    public async Task DockedInspectorPaneTracksFocusedFieldAndShowsOnlyPublicMetadata()
    {
        await using var context = BrowserFixture.Context();
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        BrowserFixture.WithField(source, "credential", """
            {"type":"string","title":"Service credential","x-configurator":{
              "sensitivity":"secret","detail":"basic","units":"token",
              "guidance":{"instructions":"Keep local and never commit."}}}
            """);
        source["artifacts"]![0]!["projection"] = JsonNode.Parse("""{"op":"object","members":{"CREDENTIAL":{"op":"copy","reference":{"scope":"root","path":"/credential"}}}}""");
        var definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var component = BrowserFixture.RenderWorkspace(context, definition);
        await BrowserFixture.SetSecretConsentAsync(component, true);
        await component.Find("[data-field='credential'] input").InputAsync(new ChangeEventArgs { Value = "synthetic-docked-secret-value" });

        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "inspector");
        var pane = component.Find("[data-inspector-pane]");
        await Assert.That(component.FindAll("[role='dialog']")).IsEmpty();

        await component.Find("[data-field='credential']").FocusInAsync(new FocusEventArgs());
        pane = component.Find("[data-inspector-pane]");
        await Assert.That(pane.QuerySelector("[data-definition-path]")!.TextContent).IsEqualTo("credential");
        await Assert.That(pane.QuerySelector("[data-help-units]")!.TextContent).IsEqualTo("token");
        await Assert.That(pane.QuerySelector("[data-output-key]")!.TextContent).IsEqualTo("CREDENTIAL");
        await Assert.That(pane.TextContent).DoesNotContain("synthetic-docked-secret-value");
    }

    [Test]
    public async Task MobileInspectorSheetExposesDismissibleDialogSemanticsAndClosesOnEscape()
    {
        await using var context = BrowserFixture.Context();
        var dockState = context.Services.GetRequiredService<Configurator.Browser.Services.Docking.DockLayoutState>();
        var component = BrowserFixture.RenderWorkspace(context, BrowserFixture.Definition);
        await component.InvokeAsync(() => dockState.UpdateViewport(
            760,
            isMobile: true,
            Configurator.Browser.Services.Docking.DockScope.Workspace,
            Configurator.Browser.Services.Docking.DockLayoutState.DefaultMinimumContentWidth));

        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "inspector");

        var overlayHost = component.Find("[data-testid='dock-overlay-host'] [data-testid='dock-panel-host']");
        await Assert.That(overlayHost.GetAttribute("role")).IsEqualTo("dialog");
        await Assert.That(overlayHost.GetAttribute("aria-modal")).IsEqualTo("true");
        var pane = component.Find("[data-inspector-pane]");
        await Assert.That(pane.GetAttribute("role")).IsNull();
        await Assert.That(pane.GetAttribute("aria-modal")).IsNull();

        await pane.KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });
        await Assert.That(component.FindAll("[data-inspector-pane]")).IsEmpty();
    }

    [Test]
    public async Task InheritedSecretLeafDisplaysSecretBadgeAndNeverLeaksSentinelInHelpModalAndDockedInspector()
    {
        const string sentinel = "SYNTH-INHERITED-SECRET-991";
        await using var context = BrowserFixture.Context();
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        BrowserFixture.WithField(source, "vault", """
            {"type":"object","title":"Vault credentials","additionalProperties":false,
             "x-configurator":{"sensitivity":"secret","detail":"basic"},
             "properties":{
               "nestedApiKey":{"type":"string","title":"Nested API key","description":"Used only for local target sign-in."}}}
            """);
        source["artifacts"]![0]!["projection"] = JsonNode.Parse(
            """{"op":"object","members":{"VAULT_NESTED_KEY":{"op":"copy","reference":{"scope":"root","path":"/vault/nestedApiKey"}}}}""");
        var definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var component = BrowserFixture.RenderWorkspace(context, definition);

        await BrowserFixture.SetSecretConsentAsync(component, true);
        await component.Find("[data-field='vault.nestedApiKey'] input").InputAsync(new ChangeEventArgs { Value = sentinel });

        // 1. Open ? Help modal on inherited secret leaf omitting local sensitivity keyword.
        await component.Find("[data-field='vault.nestedApiKey'] [data-action='field-help']").ClickAsync(new MouseEventArgs());
        var dialog = component.Find("[role='dialog']");
        string titleId = dialog.GetAttribute("aria-labelledby")!;
        string dialogTitle = component.Find("#" + titleId).TextContent.Trim();
        await Assert.That(dialogTitle).IsEqualTo("Nested API key");
        await Assert.That(dialogTitle).DoesNotContain("Help with ");
        await Assert.That(dialog.QuerySelectorAll("[data-help-title]")).IsEmpty();

        // Fail-closed inherited privacy badge MUST be "secret", NEVER "standard".
        var privacyBadge = dialog.QuerySelector("[data-badge-kind='privacy']")!;
        await Assert.That(privacyBadge).IsNotNull();
        await Assert.That(privacyBadge.GetAttribute("data-badge-value")).IsEqualTo("secret");
        await Assert.That(dialog.QuerySelectorAll("[data-badge-kind='privacy'][data-badge-value='standard']")).IsEmpty();

        // WCAG 1.4.13 AccessibleBadgeTooltip: role="tooltip", aria-describedby, focus activation & Escape dismissal.
        var tooltipTrigger = dialog.QuerySelector("[data-badge-tooltip-trigger][aria-describedby]")!;
        await Assert.That(tooltipTrigger).IsNotNull();
        string tooltipId = tooltipTrigger.GetAttribute("aria-describedby")!;
        await tooltipTrigger.FocusInAsync(new FocusEventArgs());
        var tooltip = component.Find($"#{tooltipId}[role='tooltip']");
        await Assert.That(tooltip.HasAttribute("hidden")).IsFalse();
        await Assert.That(tooltip.TextContent).DoesNotContain(sentinel);
        await tooltipTrigger.KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });
        await Assert.That(component.Find($"#{tooltipId}[role='tooltip']").HasAttribute("hidden")).IsTrue();

        // Technical details collapsed by default; contains path, copy wire key, and output binding key.
        var techDetails = dialog.QuerySelector("details[data-technical-details]")!;
        await Assert.That(techDetails).IsNotNull();
        await Assert.That(techDetails.HasAttribute("open")).IsFalse();
        await Assert.That(techDetails.QuerySelector("[data-definition-path]")!.TextContent).Contains("nestedApiKey");
        await Assert.That(techDetails.QuerySelector("[data-output-key]")!.TextContent).IsEqualTo("VAULT_NESTED_KEY");
        await Assert.That(dialog.TextContent).DoesNotContain(sentinel);

        await component.Find("[data-action='close-field-help']").ClickAsync(new MouseEventArgs());

        // 2. Open docked Inspector and focus the inherited secret leaf.
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "inspector");
        await component.Find("[data-field='vault.nestedApiKey']").FocusInAsync(new FocusEventArgs());
        var pane = component.Find("[data-inspector-pane]");
        var panePrivacyBadge = pane.QuerySelector("[data-badge-kind='privacy']")!;
        await Assert.That(panePrivacyBadge).IsNotNull();
        await Assert.That(panePrivacyBadge.GetAttribute("data-badge-value")).IsEqualTo("secret");
        await Assert.That(pane.QuerySelectorAll("[data-badge-kind='privacy'][data-badge-value='standard']")).IsEmpty();
        var paneDetails = pane.QuerySelector("details[data-technical-details]")!;
        await Assert.That(paneDetails).IsNotNull();
        await Assert.That(paneDetails.HasAttribute("open")).IsFalse();
        await Assert.That(pane.TextContent).DoesNotContain(sentinel);
    }
}
