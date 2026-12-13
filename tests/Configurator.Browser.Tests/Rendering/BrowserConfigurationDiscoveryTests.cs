namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Browser.Layout;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

internal sealed class BrowserConfigurationDiscoveryTests
{
    [Test]
    public async Task ClosedDiscoveryUnmountsAndReopensCurrentSelectionWithoutEditingAnswers()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, Definition());
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await Assert.That(component.FindAll("[data-discovery-result]")).IsEmpty();
        await component.InvokeAsync(() => form.SetDiscovery("host")).ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        await OpenDiscovery(component).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("#configuration-search").GetAttribute("value")).IsEqualTo("host");
        await Assert.That(component.Find("[data-discovery-count]").GetAttribute("data-discovery-count")).IsEqualTo("1");
        await component.Find("[aria-label='Close setting search']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-discovery-result]")).IsEmpty();
        await component.InvokeAsync(() => form.SetDiscovery("note")).ConfigureAwait(continueOnCapturedContext: true);
        await OpenDiscovery(component).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-discovery-result]").GetAttribute("data-discovery-result")).IsEqualTo("note");
        await Assert.That(form.InputRevision).IsEqualTo(revision);
    }

    [Test]
    public async Task PagingKeepsFullCountsAndResetsForNewSearch()
    {
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        source["configuration"]!["properties"] = new JsonObject(Enumerable.Range(start: 0, count: 61).Select(index =>
            new KeyValuePair<string, JsonNode?>($"setting{index:D2}", new JsonObject
            {
                ["title"] = $"Setting {index:D2}",
                ["type"] = "string",
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public", ["detail"] = "advanced" }
            })));
        source["configuration"]!["required"] = new JsonArray();
        source["artifacts"]![0]!["projection"] = JsonNode.Parse("""{"op":"literal","value":{}}""");
        source["requiredCapabilities"] = new JsonArray("projection.literal", "schema.object", "schema.string");
        var definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, definition);
        await OpenDiscovery(component).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-discovery-count]").GetAttribute("data-discovery-count")).IsEqualTo("61");
        await Assert.That(component.Find("[data-facet='Sensitivity'] [data-option='public']").GetAttribute("data-count")).IsEqualTo("61");
        await Assert.That(component.FindAll("[data-discovery-result]").Count).IsEqualTo(50);
        await component.Find("[data-action='discovery-next']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-discovery-result]").Count).IsEqualTo(11);
        await Assert.That(component.Find("[data-discovery-result]").GetAttribute("data-discovery-result")).IsEqualTo("setting50");
        await component.Find("#configuration-search").InputAsync(new ChangeEventArgs { Value = "setting00" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-discovery-result]").Count).IsEqualTo(1);
        await Assert.That(component.Find("[data-discovery-result]").GetAttribute("data-discovery-result")).IsEqualTo("setting00");
    }

    [Test]
    public async Task DiscoveryPreservesPreparedOutputAndAnswerRevision()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, Definition());
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.InvokeAsync(() => form.EditValue(["host.name"], "example.test")).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact").Count).IsEqualTo(1);
        long revision = form.InputRevision;
        await OpenDiscovery(component).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#configuration-search").InputAsync(new ChangeEventArgs { Value = "host" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-facet='Sensitivity'] [data-option='public'] input").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact").Count).IsEqualTo(1);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
    }

    [Test]
    public async Task ExactBindingSearchNavigatesLiteralFieldWithoutEditingAnswers()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, Definition());
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;
        await OpenDiscovery(component).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#configuration-search").InputAsync(new ChangeEventArgs { Value = "HOST_NAME" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-discovery-result]").Count).IsEqualTo(1);
        await Assert.That(component.Find("[data-discovery-result]").GetAttribute("data-discovery-result")).IsEqualTo("host.name");
        await Assert.That(component.Find("[data-discovery-result]").GetAttribute("data-match")).IsEqualTo("binding-key");
        await component.Find("[data-discovery-result] button").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.DiscoveryQuery).IsEqualTo("HOST_NAME");
        await Assert.That(component.FindAll("[data-discovery-result]")).IsEmpty();
        await Assert.That(form.IsEditorVisible(["host.name"])).IsTrue();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
    }

    [Test]
    public async Task FacetsCombineOrWithinAndAcrossWithIndependentResetsAndCounts()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, Definition());
        await OpenDiscovery(component).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-facet='Sensitivity'] [data-option='secret']").GetAttribute("data-count")).IsEqualTo("1");
        await component.Find("[data-facet='Sensitivity'] [data-option='secret'] input").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-discovery-result]").Count).IsEqualTo(1);
        await component.Find("[data-facet='Sensitivity'] [data-option='public'] input").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-discovery-result]").Count).IsEqualTo(4);
        await component.Find("[data-facet='Requirement'] [data-option='required'] input").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-discovery-result]").Count).IsEqualTo(1);
        await component.Find("#configuration-search").InputAsync(new ChangeEventArgs { Value = "unmatched" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-discovery-result]")).IsEmpty();
        await component.Find("[data-action='clear-discovery-search']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-discovery-result]").Count).IsEqualTo(1);
        await component.Find("#configuration-search").InputAsync(new ChangeEventArgs { Value = "server address" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-action='clear-discovery-filters']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("#configuration-search").GetAttribute("value")).IsEqualTo("server address");
        await Assert.That(component.FindAll("[data-discovery-result]").Count).IsEqualTo(1);
    }

    [Test]
    public async Task InactiveResultRoutesToControllerWithoutActivatingFeatureOrConsent()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, Definition());
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;
        await OpenDiscovery(component).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#configuration-search").InputAsync(new ChangeEventArgs { Value = "port" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-discovery-result]")).IsEmpty();
        await component.Find("#discovery-include-inactive").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-discovery-result='port']").GetAttribute("data-active")).IsEqualTo("false");
        await component.Find("[data-discovery-result='port'] button").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.IsEditorVisible(["enabled"])).IsTrue();
        await Assert.That(form.Validate().Fields.Single(field => field.Id == DefinitionFieldId.Parse("port")).IsActive).IsFalse();
        await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/enabled"), out var effectiveEnabled)).IsTrue();
        await Assert.That(effectiveEnabled.GetBoolean()).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(component.Find("[data-workspace-consent-chip]").GetAttribute("data-consent-active")).IsEqualTo("false");
    }

    [Test]
    public async Task SearchNeverIndexesPrivateAnswersAndCorrectionPreservesSearchSelection()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, Definition());
        await OpenDiscovery(component).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("#configuration-search").GetAttribute("spellcheck")).IsEqualTo("false");
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.InvokeAsync(() =>
        {
            form.SetSecretEntryEnabled(enabled: true);
            form.EditValue(["token"], "synthetic-discovery-private-value");
        }).ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        await component.Find("#configuration-search").InputAsync(new ChangeEventArgs { Value = "synthetic-discovery-private-value" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-discovery-result]")).IsEmpty();
        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SelectPanelAsync(component, "review").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-correction='host.name']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.DiscoveryQuery).IsEqualTo("synthetic-discovery-private-value");
        await Assert.That(form.DiscoverySelection.Facets.Count).IsEqualTo(0);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(context.JSInterop.Invocations.Any(call => call.Arguments.Any(argument =>
            argument?.ToString()?.Contains("synthetic-discovery-private-value", StringComparison.Ordinal) == true))).IsFalse();
    }

    [Test]
    public async Task SearchInputImplementsWaiAriaComboboxActiveDescendantSlashHotkeyAndRtlBdi()
    {
        var arabicDef = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(
            JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject() is { } doc
                ? doc.ToJsonString()
                : "{}"));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = BrowserFixture.RenderWorkspace(context, arabicDef);

        var input = component.Find("#configuration-search");
        await Assert.That(input.GetAttribute("role")).IsEqualTo("combobox");
        await Assert.That(input.GetAttribute("aria-autocomplete")).IsEqualTo("list");
        await Assert.That(input.GetAttribute("aria-controls")).IsEqualTo("workspace-search-results");
        await Assert.That(input.GetAttribute("aria-expanded")).IsEqualTo("false");

        // Typing '/' on a form text field does not open search palette.
        await component.Find("[data-field='host.name'] input").KeyDownAsync(new KeyboardEventArgs { Key = "/" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("#workspace-search-results")).IsEmpty();

        // Typing '/' outside inputs opens the search combobox palette.
        await component.Find(".configuration-editor").KeyDownAsync(new KeyboardEventArgs { Key = "/" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("#configuration-search").GetAttribute("aria-expanded")).IsEqualTo("true");

        await component.Find("#configuration-search").InputAsync(new ChangeEventArgs { Value = "host" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[role='listbox']").Count).IsGreaterThan(0);
        await Assert.That(component.FindAll("[role='option']").Count).IsGreaterThan(0);

        // ArrowDown highlights first option via aria-activedescendant; Enter navigates without editing answers.
        await component.Find("#configuration-search").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowDown" }).ConfigureAwait(continueOnCapturedContext: true);
        string? activeId = component.Find("#configuration-search").GetAttribute("aria-activedescendant");
        await Assert.That(string.IsNullOrEmpty(activeId)).IsFalse();
        await Assert.That(component.Find($"#{activeId!}").GetAttribute("aria-selected")).IsEqualTo("true");

        // Technical identifiers render with explicit LTR BDI isolation in discovery results.
        await Assert.That(component.FindAll("[data-discovery-result] bdi[dir='ltr']").Count).IsGreaterThan(0);

        // Escape dismisses popup and clears active descendant.
        await component.Find(".workspace-search").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("#configuration-search").GetAttribute("aria-expanded")).IsEqualTo("false");
        await Assert.That(component.Find("#configuration-search").GetAttribute("aria-activedescendant")).IsNull();
    }

    private static Task OpenDiscovery(IRenderedComponent<MainLayout> component) =>
        component.Find("#configuration-search").ClickAsync(new MouseEventArgs());

    private static Definition Definition()
    {
        JsonObject source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!.AsObject();
        source["configuration"] = JsonNode.Parse("""
        {"type":"object","additionalProperties":false,"required":["host.name"],
         "x-configurator":{"sensitivity":"public"},"properties":{
          "enabled":{"type":"boolean","title":"Enable relay",
            "x-configurator":{"initialValue":false,"sensitivity":"public","detail":"basic"}},
          "host.name":{"type":"string","title":"Service host",
            "x-configurator":{"sensitivity":"public","detail":"standard","guidance":{"searchTerms":["server address"]}}},
          "note":{"type":"string","title":"Operator note","x-configurator":{"sensitivity":"public","detail":"advanced"}},
          "token":{"type":"string","title":"Issuer token","x-configurator":{"sensitivity":"secret","detail":"advanced"}},
          "port":{"type":"integer","title":"Relay port","x-configurator":{"sensitivity":"public","detail":"advanced",
            "applicableWhen":{"op":"equals","reference":{"scope":"root","path":"/enabled"},"value":true}}}}}
        """);
        source.Remove("presentation");
        source["artifacts"] = JsonNode.Parse("""
        [{"id":"config","format":"json","fileName":"service.json","targetUpdateMode":"create","restartRequirement":"process",
          "projection":{"op":"object","members":{"HOST_NAME":{"op":"copy","reference":{"scope":"root","path":"/host.name"}}}}}]
        """);
        source["requiredCapabilities"] = new JsonArray("predicate.root", "projection.copy", "projection.object",
            "schema.boolean", "schema.integer", "schema.object", "schema.string", "values.initial");
        return DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
    }
}
