namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Browser.Components.Configuration;
using Configurator.Browser.Layout;
using Configurator.Browser.Services.Docking;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components.Web;

internal sealed partial class BrowserConfigurationNavigationTests
{
    [Test]
    public async Task EditorModeFocusTargetsTheMountedPanelWithoutChangingAnswers()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, GroupedDefinition()));
        var form = component.FindComponent<ConfigurationConfigurePanel>().Instance.Form;
        long revision = form.InputRevision;

        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "document").ConfigureAwait(continueOnCapturedContext: true);
        string expectedHeadingId = DockElementIds.PanelHeadingId(BrowserDockPanels.DocumentJsonId);
        await Assert.That(component.FindAll($"#{expectedHeadingId}")).Count().IsEqualTo(1);
        await Assert.That(context.JSInterop.Invocations.Last(call => call.Identifier == "setFocusById").Arguments[0])
            .IsEqualTo(expectedHeadingId);

        int restoreBefore = context.JSInterop.Invocations.Count(call => call.Identifier == "restoreFocus");
        await BrowserFixture.CloseWorkspaceUtilityAsync(component).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(context.JSInterop.Invocations.Count(call => call.Identifier == "restoreFocus"))
            .IsGreaterThan(restoreBefore);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
    }

    [Test]
    [Arguments("standard")]
    [Arguments("advanced")]
    public async Task AuthoredOptionalTuningDisclosurePreservesTheAcceptedRevision(string detail)
    {
        JsonNode document = JsonNode.Parse(GroupedDefinition().CanonicalBytes.Span)!;
        BrowserFixture.WithField(document, name: "tuning", schema: """
            {"type":"string","title":"Optional tuning","x-configurator":{"sensitivity":"public","detail":"advanced"}}
            """);
        document["presentation"]!["sections"]![0]!["pointers"]!.AsArray().Add("/tuning");
        document["configuration"]!["properties"]!["tuning"]!["x-configurator"]!["detail"] = detail;
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(document.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await Assert.That(component.FindAll("[data-field='tuning'] input")).IsEmpty();
        await component.Find("[data-action='show-section-options']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-field='tuning'] input")).Count().IsEqualTo(1);
        await Assert.That(form.InputRevision).IsEqualTo(0);
        await Assert.That(form.Definition).IsSameReferenceAs(definition.Preparation);
    }

    [Test]
    public async Task SectionSwitchingPreservesConsentAnswersAndPinnedIdentity()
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
        await Assert.That(component.FindAll("#application-navigation [data-section]")).IsEmpty();
        await Assert.That(component.FindAll(".configuration-configure-panel .configuration-configure-panel__nav nav.configuration-navigation[aria-label='Sections'] [data-section]").Count).IsEqualTo(2);
        await Assert.That(component.FindAll("nav nav")).IsEmpty();
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("button[aria-controls='application-navigation']").GetAttribute("aria-expanded")).IsEqualTo("true");
        await component.Find("button[aria-controls='application-navigation']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("button[aria-controls='application-navigation']").GetAttribute("aria-expanded")).IsEqualTo("false");

        // Form section rail remains mounted, interactive, and retains entered answers + secret consent while global Menu is collapsed.
        await Assert.That(component.FindAll(".configuration-configure-panel nav [data-section]").Count).IsEqualTo(2);
        await component.Find(".configuration-configure-panel nav [data-section='credentials']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(context.JSInterop.Invocations.Last(call => call.Identifier == "Blazor._internal.domWrapper.focus").Arguments[0])
            .IsEqualTo(component.FindComponent<ConfigurationConfigurePanel>().Instance.SectionHeading!.Value);
        await component.Find("[data-field='credential'] input").InputAsync(new() { Value = "synthetic-navigation-secret" }).ConfigureAwait(continueOnCapturedContext: true);

        await component.Find("button[aria-controls='application-navigation']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("button[aria-controls='application-navigation']").GetAttribute("aria-expanded")).IsEqualTo("true");
        await component.Find(".configuration-configure-panel nav [data-section='connection']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='hostname'] input").GetAttribute("value")).IsEqualTo("example.test");
        await Assert.That(component.Find("#secret-consent").HasAttribute("checked")).IsTrue();
        await Assert.That(component.FindAll("[data-section-panel='credentials']")).IsEmpty();
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await Assert.That(form.Snapshot().Values["credential"].GetString()).IsEqualTo("synthetic-navigation-secret");
        await Assert.That(form.Definition).IsSameReferenceAs(definition.Preparation);
    }

    [Test]
    public async Task HiddenCorrectionOpensItsSectionAndDeniedSecretOffersConsentRecovery()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, GroupedDefinition()));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
        await BrowserFixture.SelectPanelAsync(component, "review").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-correction='credential']").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-section-panel='credentials']").HasAttribute("hidden")).IsFalse();
        await Assert.That(component.FindAll("[data-field='credential'] input")).IsEmpty();
        await Assert.That(component.Find("#secret-consent").HasAttribute("checked")).IsFalse();
        await BrowserFixture.SelectPanelAsync(component, "review").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-action='enable-secret-entry']")).Count().IsEqualTo(1);
        await component.Find("[data-action='enable-secret-entry']").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='credential'] input").HasAttribute("disabled")).IsFalse();
        await Assert.That(component.Find("[data-field='credential'] input").GetAttribute("type")).IsEqualTo("password");
    }

    [Test]
    public async Task MechanicalFallbackPreservesAuthoredTitlesAndExactKeys()
    {
        JsonNode document = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        BrowserFixture.WithField(document, name: "HTTPServer_URL", schema: """
            {"type":"string","x-configurator":{"sensitivity":"public","detail":"standard"}}
            """);
        BrowserFixture.WithField(document, name: "authored_key", schema: """
            {"type":"string","title":"Publisher's exact wording","x-configurator":{"sensitivity":"public","detail":"standard"}}
            """);
        BrowserFixture.WithField(document, name: "optional_note", schema: """
            {"type":"string","title":"Optional note","x-configurator":{"sensitivity":"public","detail":"advanced"}}
            """);
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(document.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<MainLayout>(parameters => parameters.Add(item => item.Body, builder =>
        {
            builder.OpenComponent<ConfigurationEditor>(0);
            builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), definition);
            builder.CloseComponent();
        }));
        string fallbackInputId = component.Find("[data-field='HTTPServer_URL'] input").Id!;
        await Assert.That(component.Find($"label[for='{fallbackInputId}']").TextContent).Contains("HTTP Server URL");
        await component.Find("[data-field='HTTPServer_URL'] [data-action='field-help']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-definition-path]").TextContent).IsEqualTo("HTTPServer_URL");
        await component.Find("[aria-label='Close field help']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        string authoredInputId = component.Find("[data-field='authored_key'] input").Id!;
        await Assert.That(component.Find($"label[for='{authoredInputId}']").TextContent).Contains("Publisher's exact wording");
        await Assert.That(component.FindAll("#configuration-experience")).IsEmpty();
        await Assert.That(component.Find("[data-experience]").GetAttribute("data-experience")).IsEqualTo("configure");
        await Assert.That(component.Find("[data-field='optional_note'] input").HasAttribute("disabled")).IsFalse();
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.InvokeAsync(() => form.SetAllSectionsExpanded(expanded: true)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='optional_note'] input").HasAttribute("disabled")).IsFalse();
        await component.InvokeAsync(() => form.SetAllSectionsExpanded(expanded: false)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='optional_note'] input").HasAttribute("disabled")).IsFalse();
        await Assert.That(component.FindComponents<ConfigurationField>()[0].Instance.Form.Definition).IsSameReferenceAs(definition.Preparation);
    }

    [Test]
    public async Task AuthoredExperienceAndDisclosureChangesPreservePreparedOutput()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, GroupedDefinition()));
        var navigation = BrowserFixture.SectionNavigation(context, component);
        await Assert.That(component.Find("#configuration-experience").GetAttribute("value")).IsEqualTo("quick-start");
        await Assert.That(component.FindAll("#configuration-experience option")).Count().IsEqualTo(2);
        await Assert.That(component.Find("#configuration-experience option[value='quick-start']").TextContent).IsEqualTo("Connect service");
        await Assert.That(component.Find("#configuration-experience option[value='inspect-settings']").TextContent).IsEqualTo("Inspect configuration");
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await navigation.Find("[data-section='credentials']").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='credential'] input").InputAsync(new() { Value = "synthetic-experience-secret" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).Count().IsEqualTo(1);
        long revision = form.InputRevision;

        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#configuration-experience").ChangeAsync(new() { Value = "inspect-settings" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.SelectedExperienceId).IsEqualTo("inspect-settings");
        await Assert.That(component.Find("[data-navigation]").GetAttribute("data-navigation")).IsEqualTo("wizard");
        await Assert.That(navigation.FindAll("[data-section]")[0].GetAttribute("data-section")).IsEqualTo("credentials");
        await component.Find("#configuration-detail").ChangeAsync(new() { Value = "advanced" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.DisclosureOverride).IsEqualTo(FieldDisclosure.Advanced);
        await component.Find("#configuration-detail").ChangeAsync(new() { Value = "essential" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.DisclosureOverride).IsEqualTo(FieldDisclosure.Essential);
        await component.Find("#configuration-experience").ChangeAsync(new() { Value = "quick-start" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.DisclosureOverride).IsEqualTo(FieldDisclosure.Essential);

        await Assert.That(component.Find("[data-navigation]").GetAttribute("data-navigation")).IsEqualTo("wizard");
        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).Count().IsEqualTo(1);
        await Assert.That(component.Find("[role=status]").GetAttribute("data-code")).IsEqualTo("preparation-ready");
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values["credential"].GetString()).IsEqualTo("synthetic-experience-secret");
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("#secret-consent").HasAttribute("checked")).IsTrue();
    }

    [Test]
    public async Task InvalidNestedAdvancedInputRemainsReachableAndBlocksPreparationAfterSwitchingViews()
    {
        JsonNode document = JsonNode.Parse(GroupedDefinition().CanonicalBytes.Span)!;
        BrowserFixture.WithField(document, name: "options", schema: """
            {"type":"object","additionalProperties":false,"title":"Options","x-configurator":{"sensitivity":"public","detail":"advanced"},"properties":{
              "dotted.count":{"type":"integer","title":"Count","x-configurator":{"sensitivity":"public","detail":"advanced"}}}}
            """, "schema.object", "schema.integer");
        document["presentation"]!["sections"]!.AsArray().Add(JsonNode.Parse("""
            {"id":"tuning","title":"Advanced settings","pointers":["/options"]}
            """));
        foreach (JsonNode? experience in document["presentation"]!["journeys"]!.AsArray())
            experience!["sections"]!.AsArray().Add("tuning");
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(document.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        var navigation = BrowserFixture.SectionNavigation(context, component);
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new() { Value = "example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-field='options.dotted.count'] input")).IsEmpty();
        await component.Find("#configuration-experience").ChangeAsync(new() { Value = "inspect-settings" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#configuration-detail").ChangeAsync(new() { Value = "advanced" }).ConfigureAwait(continueOnCapturedContext: true);
        await navigation.Find("[data-section='tuning']").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='options.dotted.count'] input").InputAsync(new() { Value = "invalid-number" }).ConfigureAwait(continueOnCapturedContext: true);
        await navigation.Find("[data-section='connection']").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#configuration-experience").ChangeAsync(new() { Value = "quick-start" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await BrowserFixture.PrepareAsync(component, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).IsEmpty();
        await Assert.That(component.Find("[role=status]").GetAttribute("data-code")).IsEqualTo("input-type-invalid");
        await component.InvokeAsync(() => form.SetDiscovery("hostname")).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "review").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-correction='options']").ClickAsync(new()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-section-panel='tuning']").HasAttribute("hidden")).IsFalse();
        await Assert.That(component.Find("[data-field='options.dotted.count'] input").GetAttribute("aria-invalid")).IsEqualTo("true");
        await Assert.That(form.InputDiagnostics.Single().RelativePath.SequenceEqual(["dotted.count"])).IsTrue();
        await Assert.That(form.IsEditorVisible(["options", "dotted.count"])).IsTrue();
        await Assert.That(form.DiscoveryQuery).IsEqualTo("hostname");
        await Assert.That(component.FindComponents<ConfigurationField>().Single(field => field.Instance.Path.SequenceEqual(["options"]))
            .Instance.FocusPath.SequenceEqual(["options", "dotted.count"])).IsTrue();
        await component.Find("[data-field='options.dotted.count'] input").InputAsync(new() { Value = "2" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).Count().IsEqualTo(1);
    }

    private static Definition GroupedDefinition()
    {
        JsonNode document = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        document["presentation"] = JsonNode.Parse("""
            {"defaultJourney":"quick-start","navigation":"wizard","sections":[
              {"id":"connection","title":"General","pointers":["/mode","/replicas","/hostname"]},
              {"id":"credentials","title":"Security","pointers":["/credential"]}],
             "journeys":[
              {"id":"quick-start","title":"Connect service",
               "sections":["connection","credentials"]},
              {"id":"inspect-settings","title":"Inspect configuration",
               "sections":["credentials","connection"]}]}
            """);
        return DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(document.ToJsonString()));
    }
}
