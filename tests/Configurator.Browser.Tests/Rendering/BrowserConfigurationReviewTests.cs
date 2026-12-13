namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

internal sealed class BrowserConfigurationReviewTests
{
    [Test]
    public async Task FailedPreparationOffersCurrentCorrectionsWithoutChangingAnswers()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;
        await BrowserFixture.PrepareAsync(component, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-prepared-file]")).IsEmpty();
        await component.Find("[data-correction='hostname']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-field='hostname'] input").Count).IsEqualTo(1);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
    }

    [Test]
    public async Task ReviewPlacesCorrectionsBeforeOutputDecisions()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.SelectPanelAsync(component, "review").ConfigureAwait(continueOnCapturedContext: true);
        var sections = component.FindAll(".configuration-review, [data-review-effects]");
        await Assert.That(sections[0].ClassList.Contains("configuration-review")).IsTrue();
    }

    [Test]
    public async Task ReadyReviewOffersPreparationWithoutChangingAnswers()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, Definition()));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;

        await BrowserFixture.SelectPanelAsync(component, "review").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.Find("[data-review-readiness]").GetAttribute("data-review-readiness"))
            .IsEqualTo("complete");
        await Assert.That(component.FindAll("[data-review-output='config']").Count).IsEqualTo(1);
        await Assert.That(component.Find("[data-action='prepare-reviewed']").HasAttribute("disabled")).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(revision);

        await component.Find("[data-action='prepare-reviewed']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.Find("[data-workflow-step='prepare']").GetAttribute("aria-current")).IsEqualTo("step");
        await Assert.That(component.FindAll("[data-readiness='complete']").Count).IsEqualTo(1);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
    }

    [Test]
    public async Task ReviewPagesActiveObligationsAndInspectsInactiveMetadataDeliberately()
    {
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        source["configuration"]!["properties"] = new JsonObject(Enumerable.Range(start: 0, count: 61).Select(index =>
            new KeyValuePair<string, JsonNode?>($"setting{index:D2}", new JsonObject
            {
                ["title"] = $"Setting {index:D2}",
                ["type"] = "string",
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public", ["detail"] = "advanced" }
            })));
        source["configuration"]!["required"] = new JsonArray(Enumerable.Range(start: 0, count: 61)
            .Select(index => (JsonNode?)JsonValue.Create($"setting{index:D2}")).ToArray());
        source["configuration"]!["properties"]!["inactive"] = JsonNode.Parse("""
        {"title":"Inactive","type":"string","x-configurator":{"sensitivity":"public","detail":"advanced",
         "applicableWhen":{"op":"equals","reference":{"scope":"root","path":"/setting00"},"value":"enabled"}}}
        """);
        source["artifacts"]![0]!["projection"] = JsonNode.Parse("""{"op":"literal","value":{}}""");
        source["requiredCapabilities"] = new JsonArray("predicate.root", "projection.literal", "schema.object", "schema.string");
        var definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;
        await component.Find("[data-workflow-step='review']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-review-count]").GetAttribute("data-review-count")).IsEqualTo("61");
        await Assert.That(component.FindAll("[data-review-path]").Count).IsEqualTo(50);
        await Assert.That(component.FindAll("[data-correction]").Count).IsEqualTo(25);
        await Assert.That(component.Find("[data-correction='setting24']")).IsNotNull();
        await component.Find("[data-action='review-corrections-next']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-action='review-corrections-next']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-correction='setting60']")).IsNotNull();
        await component.Find("[data-action='review-next']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-review-path]").Count).IsEqualTo(11);
        await component.Find("#review-include-inactive").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-review-count]").GetAttribute("data-review-count")).IsEqualTo("62");
        await component.Find("[data-action='review-next']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-review-path='inactive'] button")).IsEmpty();
        await Assert.That(form.Validate().Fields.Single(field => field.Id == DefinitionFieldId.Parse("inactive")).IsActive).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
    }

    [Test]
    public async Task InactiveImportedFindingExplainsSchemaWithoutActivatingOrFocusingWorkspaceFields()
    {
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        source["configuration"]!["properties"]!["enabled"] = JsonNode.Parse("""
        {"type":"boolean","title":"Enable integration","x-configurator":{"initialValue":false,"sensitivity":"public","detail":"basic"}}
        """);
        source["configuration"]!["properties"]!["dependent"] = JsonNode.Parse("""
        {"type":"string","title":"Dependent setting","x-configurator":{"sensitivity":"public","detail":"advanced",
         "applicableWhen":{"op":"equals","reference":{"scope":"root","path":"/enabled"},"value":true}}}
        """);
        source["artifacts"]![0]!["projection"]!["members"]!["dependent"] =
            JsonNode.Parse("""{"op":"copy","reference":{"scope":"root","path":"/dependent"}}""");
        source["requiredCapabilities"] = new JsonArray("predicate.root", "projection.copy", "projection.object",
            "schema.boolean", "schema.object", "schema.string", "values.initial");
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => form.SetDiscovery("obstructing-query")).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "compare" }).ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("""{"dependent":"synthetic-file-canary"}"""));
        await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-import-schema='dependent']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("#import-schema-explanation").Count).IsEqualTo(1);
        await Assert.That(component.FindAll("[data-import-correction]")).IsEmpty();
        await Assert.That(form.DiscoveryQuery).IsEqualTo("obstructing-query");
        await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/enabled"), out var effectiveEnabled)).IsTrue();
        await Assert.That(effectiveEnabled.GetBoolean()).IsFalse();
        await Assert.That(form.Snapshot().Values.ContainsKey("dependent")).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(component.Markup).DoesNotContain("synthetic-file-canary");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task FileFindingsAndWorkspaceAutofillRefusalStaySeparateAndValueFree(bool conflict)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, Definition()));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        if (conflict) await component.InvokeAsync(() => form.EditValue(["name"], "manual-answer")).ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        string json = conflict ? """{"name":"synthetic-file-canary"}""" : """{"name":42}""";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.ImportAutofillCode)
            .IsEqualTo(conflict ? "answer-conflict" : "import-field-invalid");
        await Assert.That(component.Find("[data-import-file-autofill]").GetAttribute("data-import-file-autofill"))
            .IsEqualTo(conflict ? "true" : "false");
        await Assert.That(component.Find("[data-action='adopt-import-comparison']").HasAttribute("disabled")).IsTrue();
        await Assert.That(component.Markup).DoesNotContain("synthetic-file-canary");
        if (!conflict)
        {
            await component.Find("[data-import-schema='name']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(component.FindAll("#import-schema-explanation").Count).IsEqualTo(1);
        }
        await Assert.That(form.IsEditorVisible(["name"])).IsTrue();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/name"), out var effectiveName)).IsTrue();
        await Assert.That(effectiveName.GetString()).IsEqualTo(conflict ? "manual-answer" : "authored");
        await Assert.That(form.Snapshot().Values.ContainsKey("name")).IsEqualTo(conflict);
        await component.Find("[data-field='name'] input").InputAsync(new ChangeEventArgs { Value = "corrected" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-import-comparison]")).IsEmpty();
    }

    [Test]
    public async Task DeniedSecretImportOffersConsentRecoveryWithoutEnablingOrApplyingIt()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, Definition()));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("""{"secret":"synthetic-file-canary"}"""));
        await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[role=status]").GetAttribute("data-code")).IsEqualTo("import-secret-consent-required");
        await Assert.That(stream.Position).IsEqualTo(0);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-action='review-import-consent']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("#secret-consent").HasAttribute("checked")).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values.ContainsKey("secret")).IsFalse();
        await Assert.That(component.FindAll("[data-field='secret'] input")).IsEmpty();
        await Assert.That(component.Markup).DoesNotContain("synthetic-file-canary");
    }

    [Test]
    public async Task OrdinaryEntryPrecedesOptionalConfigurationReuse()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, Definition()));
        await Assert.That(component.FindAll("#artifact-import")).IsEmpty();
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        var controls = component.FindAll("input").Select(control => control.Id).ToList();
        int importIndex = controls.IndexOf("artifact-import");
        int manualIndex = controls.IndexOf(component.Find("[data-field='name'] input").Id);
        await Assert.That(importIndex).IsGreaterThanOrEqualTo(0);
        await Assert.That(manualIndex).IsGreaterThanOrEqualTo(0);
        await Assert.That(importIndex).IsGreaterThan(manualIndex);
    }

    [Test]
    public async Task ReviewExplainsOriginsWithoutExposingAnswersOrChangingRevision()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, Definition()));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.InvokeAsync(() =>
        {
            form.SetSecretEntryEnabled(enabled: true);
            form.EditValue(["secret"], "synthetic-review-canary");
        }).ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        await component.Find("[data-workflow-step='review']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        var review = component.Find("[data-review-effects]");
        await Assert.That(review.OuterHtml).DoesNotContain("synthetic-review-canary");
        await Assert.That(review.QuerySelector("[data-review-path='name']")!.GetAttribute("data-origin")).IsEqualTo("Defaulted");
        await Assert.That(review.QuerySelector("[data-review-path='note']")).IsNull();
        await Assert.That(review.QuerySelector("[data-review-path='secret']")!.GetAttribute("data-origin")).IsEqualTo("Explicit");
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await component.Find("#review-include-omitted").ChangeAsync(new ChangeEventArgs { Value = true }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-review-path='note']").GetAttribute("data-origin")).IsEqualTo("Omitted");
        await component.Find("[data-review-path='note'] button").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.IsEditorVisible(["note"])).IsTrue();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await component.Find("[data-action='return-to-review']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-workflow-step='review']").GetAttribute("aria-current")).IsEqualTo("step");
        await Assert.That(form.InputRevision).IsEqualTo(revision);
    }

    [Test]
    public async Task UnsupportedInverseExposesCapabilityWithoutReadingInput()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        source["artifacts"]![0]!["projection"] = JsonNode.Parse("""
            {"op":"object","members":{"first":{"op":"copy","reference":{"scope":"root","path":"/name"}},
             "nested":{"op":"object","members":{"second":{"op":"copy","reference":{"scope":"root","path":"/name"}}}}}}
            """);
        source["requiredCapabilities"] = new JsonArray("projection.copy", "projection.object", "schema.object", "schema.string", "values.initial");
        var definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-import-inspection]").GetAttribute("data-import-inspection")).IsEqualTo("false");
        await Assert.That(component.Find("#artifact-import").HasAttribute("disabled")).IsTrue();
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        using var input = new MemoryStream("{}"u8.ToArray());
        await component.InvokeAsync(() => component.Instance.LoadAsync(input)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(input.Position).IsEqualTo(0);
    }

    [Test]
    public async Task ReviewFiltersByOriginAndFocusesTargetAndFilesDisclosesBrowserCustody()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, Definition()));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;

        await component.Find("[data-field='note'] input").InputAsync(new ChangeEventArgs { Value = "explicit note value" }).ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;

        await BrowserFixture.SelectPanelAsync(component, "review").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.FindAll("[data-review-origin-filter='Explicit']").Count).IsEqualTo(1);
        await Assert.That(component.FindAll("[data-review-origin-filter='Defaulted']").Count).IsEqualTo(1);

        await component.Find("[data-review-origin-filter='Explicit']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-review-path='note']").Count).IsEqualTo(1);
        await Assert.That(component.FindAll("[data-review-path='name']")).IsEmpty();

        await component.Find("[data-review-origin-filter='Defaulted']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-review-path='name']").Count).IsEqualTo(1);
        await Assert.That(component.FindAll("[data-review-path='note']")).IsEmpty();

        await component.Find("[data-review-origin-filter='All']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-review-path='note']").Count).IsEqualTo(1);
        await Assert.That(component.FindAll("[data-review-path='name']").Count).IsEqualTo(1);

        // Click row focus action navigates back without mutating answers.
        await component.Find("[data-review-path='note'] [data-action='review-focus-row']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-field='note'] input").Count).IsEqualTo(1);
        await Assert.That(form.InputRevision).IsEqualTo(revision);

        await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-custody-disclosure]").Count).IsEqualTo(1);
    }

    [Test]
    public async Task ReviewDisplaysDeploymentScopeSummaryWithoutCompactPresentationInEitherConfigureLayout()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, BrowserDeploymentScopeTests.Deployment()));

        // Section-by-section Review shows [data-review-scope] without Compact status badges.
        await BrowserFixture.SelectPanelAsync(component, "review").ConfigureAwait(continueOnCapturedContext: true);
        var scopeSummary = component.Find("[data-review-scope]");
        await Assert.That(scopeSummary.TextContent).Contains("Standalone · All components");
        await Assert.That(scopeSummary.TextContent).Contains("dashboard.json");
        await Assert.That(component.FindAll("[data-review-compact-status]")).IsEmpty();

        // All-sections mode shares the single unified top-level Review stage with zero inline panel or CompactPresentation badges.
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-layout-mode='all-sections']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-workflow-step='review']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-compact-inline-panel]")).IsEmpty();
        await Assert.That(component.FindAll("[data-review-scope]").Count).IsEqualTo(1);
        await Assert.That(component.FindAll("[data-review-compact-status]")).IsEmpty();
    }

    private static Definition Definition()
    {
        JsonObject source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!.AsObject();
        source["configuration"] = JsonNode.Parse("""
        {"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
          "name":{"type":"string","title":"Name","x-configurator":{"initialValue":"authored","sensitivity":"public","detail":"basic"}},
          "note":{"type":"string","title":"Note","x-configurator":{"sensitivity":"public","detail":"advanced"}},
          "secret":{"type":"string","title":"Secret","x-configurator":{"sensitivity":"secret","detail":"advanced"}}}}
        """);
        source.Remove("presentation");
        source["artifacts"] = JsonNode.Parse("""
        [{"id":"config","format":"json","fileName":"service.json","targetUpdateMode":"create","restartRequirement":"process",
          "projection":{"op":"object","members":{
            "name":{"op":"copy","reference":{"scope":"root","path":"/name"}},
            "note":{"op":"copy","reference":{"scope":"root","path":"/note"}},
            "secret":{"op":"copy","reference":{"scope":"root","path":"/secret"}}}}}]
        """);
        source["requiredCapabilities"] = new JsonArray("projection.copy", "projection.object",
            "schema.object", "schema.string", "values.initial");
        return DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
    }
}
