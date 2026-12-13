namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

internal sealed class BrowserCollectionWorkflowTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OmittingInvalidObjectClearsItsDraftAndPreservesSibling(bool nested)
    {
        JsonNode document = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        BrowserFixture.WithField(document, name: "settings", schema: """
            {"type":"object","title":"Settings","additionalProperties":false,"x-configurator":{"sensitivity":"public","detail":"standard"},"properties":{
              "name":{"type":"string","title":"Name","x-configurator":{"sensitivity":"public","detail":"standard"}},
              "count":{"type":"integer","title":"Count","x-configurator":{"sensitivity":"public","detail":"standard"}},
              "inner":{"type":"object","title":"Inner","additionalProperties":false,"x-configurator":{"sensitivity":"public","detail":"standard"},"properties":{
                "count":{"type":"integer","title":"Inner count","x-configurator":{"sensitivity":"public","detail":"standard"}}}}}}
            """, "schema.integer");
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition,
            DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(document.ToJsonString()))));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "single").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "retained.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='settings.name'] input").InputAsync(new ChangeEventArgs { Value = "kept" }).ConfigureAwait(continueOnCapturedContext: true);
        string field = nested ? "settings.inner.count" : "settings.count";
        await component.Find($"[data-field='{field}'] input").InputAsync(new ChangeEventArgs { Value = "invalid" }).ConfigureAwait(continueOnCapturedContext: true);
        if (nested) await component.Find("[data-field='settings.count'] input").InputAsync(new ChangeEventArgs { Value = "also-invalid" }).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await Assert.That(form.HasInputErrors).IsTrue();
        string container = nested ? "settings.inner" : "settings";
        await BrowserFixture.OmitAsync(context, component, container).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find($"[data-field='{field}'] input").GetAttribute("value")).IsEqualTo("");
        await Assert.That(component.Find($"[data-field='{field}'] input").GetAttribute("aria-invalid")).IsEqualTo("false");
        if (nested)
        {
            await Assert.That(form.HasInputErrors).IsTrue();
            await component.Find("[data-field='settings.count'] input").InputAsync(new ChangeEventArgs { Value = "2" }).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(form.Snapshot().Values["settings"].GetProperty("name").GetString()).IsEqualTo("kept");
        }
        else await Assert.That(form.Snapshot().Values.ContainsKey("settings")).IsFalse();
        await Assert.That(form.HasInputErrors).IsFalse();
        await BrowserFixture.PrepareAsync(component, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-editor__artifact")).Count().IsEqualTo(1);
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='hostname'] input").GetAttribute("value")).IsEqualTo("retained.test");
    }

    [Test]
    public async Task EmptyStringRowAndContainerOmissionPreserveSiblingAnswers()
    {
        JsonNode document = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        BrowserFixture.WithField(document, name: "tags", schema: """
            {"type":"array","title":"Tags","items":{"type":"string","x-configurator":{"sensitivity":"public"}},
             "x-configurator":{"sensitivity":"public","detail":"standard"}}
            """, "schema.array");
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition,
            DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(document.ToJsonString()))));
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='tags'] [data-action='add-item']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await Assert.That(form.Snapshot().Values["tags"].GetRawText()).IsEqualTo("""[""]""");
        await component.Find("[data-field='tags.0'] input").InputAsync(new ChangeEventArgs { Value = "erase" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='tags.0'] input").InputAsync(new ChangeEventArgs { Value = "" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["tags"].GetRawText()).IsEqualTo("""[""]""");
        await BrowserFixture.OmitAsync(context, component, "tags").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values.ContainsKey("tags")).IsFalse();
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("example.test");
    }

    [Test]
    public async Task DuplicateRowDiagnosticConnectsOnlyAffectedRowAndCollectionControls()
    {
        JsonNode definition = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        BrowserFixture.WithField(definition, name: "tenants", schema: """
            {"type":"array","title":"Tenants","maxItems":3,"x-configurator":{"sensitivity":"public","detail":"standard","uniqueBy":"/name"},
             "items":{"type":"object","additionalProperties":false,"required":["name"],"x-configurator":{"sensitivity":"public"},"properties":{
              "name":{"type":"string","title":"Tenant name","x-configurator":{"sensitivity":"public","detail":"standard"}}}}}
            """, "schema.array", "schema.bounds", "schema.uniqueBy");
        definition["presentation"] = JsonNode.Parse("""
            {"defaultJourney":"setup","navigation":"sections",
             "sections":[{"id":"general","title":"General","pointers":["/mode","/replicas","/hostname","/credential"]},
               {"id":"rows","title":"Rows","pointers":["/tenants"]}],
             "journeys":[{"id":"setup","title":"Setup","sections":["general","rows"]}]}
            """);
        Definition admitted = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(definition.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, admitted));
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        string rowsSection = form.Sections.Single(section => section.Fields.Contains("tenants")).Id;
        string generalSection = form.Sections.Single(section => section.Fields.Contains("hostname")).Id;
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SectionNavigation(context, component).Find($"[data-section='{rowsSection}']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        string[] names = ["alpha", "beta", "alpha"];
        await component.Find("#configuration-detail").ChangeAsync(new ChangeEventArgs { Value = "guided" }).ConfigureAwait(continueOnCapturedContext: true);
        for (int index = 0; index < names.Length; index++)
        {
            await component.Find("[data-field='tenants'] > fieldset > button[data-action='add-item']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
            await component.Find($"[data-field='tenants.{index}.name'] input").InputAsync(new ChangeEventArgs { Value = names[index] }).ConfigureAwait(continueOnCapturedContext: true);
        }
        await BrowserFixture.PrepareAsync(component, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll(".configuration-output")).IsEmpty();
        await BrowserFixture.SelectPanelAsync(component, "configure").ConfigureAwait(continueOnCapturedContext: true);

        foreach (string selector in new[]
        {
            "[data-field='tenants'] > fieldset",
            "[data-field='tenants.2'] > fieldset",
            "[data-field='tenants.2.name'] input"
        })
        {
            var control = component.Find(selector);
            await Assert.That(control.GetAttribute("aria-invalid")).IsEqualTo("true");
            string errorId = control.GetAttribute("aria-describedby")!.Split(' ').Single(id => id.EndsWith("-error", StringComparison.Ordinal));
            await Assert.That(component.Find("#" + errorId).TextContent).Contains("value-duplicate");
        }
        for (int index = 0; index < 2; index++)
        {
            await Assert.That(component.Find($"[data-field='tenants.{index}'] > fieldset").GetAttribute("aria-invalid")).IsEqualTo("false");
            await Assert.That(component.Find($"[data-field='tenants.{index}.name'] input").GetAttribute("aria-invalid")).IsEqualTo("false");
        }
        await BrowserFixture.SectionNavigation(context, component).Find($"[data-section='{generalSection}']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll($"[data-section-panel='{rowsSection}']")).IsEmpty();
        await BrowserFixture.SelectPanelAsync(component, "review").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-correction='tenants']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll($"[data-section-panel='{rowsSection}']").Count).IsEqualTo(1);
        await Assert.That(component.Find("[data-field='tenants.2.name'] input").GetAttribute("value")).IsEqualTo("alpha");
    }

    [Test]
    public async Task TypedObjectRowsPreserveSurvivorIdentityAndRemovePrivateValues()
    {
        JsonNode definition = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        BrowserFixture.WithField(definition, name: "tenants", schema: """
            {"type":"array","title":"Tenants","maxItems":3,"x-configurator":{"sensitivity":"sensitive","detail":"standard","uniqueBy":"/name"},
             "items":{"type":"object","additionalProperties":false,"required":["name"],"x-configurator":{"sensitivity":"sensitive"},"properties":{
              "name":{"type":"string","title":"Tenant name","x-configurator":{"sensitivity":"sensitive","detail":"standard"}},
              "credential":{"type":"string","title":"Tenant secret","x-configurator":{"sensitivity":"secret","detail":"standard"}}}}}
            """, "schema.array", "schema.bounds", "schema.uniqueBy");
        Definition admitted = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(definition.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, admitted));
        for (int index = 0; index < 3; index++)
        {
            await component.Find("[data-field='tenants'] > fieldset > button[data-action='add-item']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
            await component.Find($"[data-field='tenants.{index}.name'] input").InputAsync(new ChangeEventArgs { Value = "tenant-" + index }).ConfigureAwait(continueOnCapturedContext: true);
        }
        string lastIdentity = component.Find("[data-field='tenants.2.name'] input").Id!;
        await Assert.That(component.Find("[data-field='tenants'] > fieldset > button[data-action='add-item']").HasAttribute("disabled")).IsTrue();
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='tenants.1.credential'] input").InputAsync(new ChangeEventArgs { Value = "removed-row-secret-canary" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.FindAll("[data-field='tenants'] > fieldset > .configuration-field__row > button")[1].ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='tenants.1.name'] input").Id).IsEqualTo(lastIdentity);
        await Assert.That(component.Find("[data-field='tenants.1.name'] input").GetAttribute("value")).IsEqualTo("tenant-2");
        await Assert.That(component.Markup).DoesNotContain("removed-row-secret-canary");
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        JsonElement rows = form.Snapshot().Values["tenants"];
        await Assert.That(rows.GetArrayLength()).IsEqualTo(2);
        await Assert.That(rows[1].GetProperty("name").GetString()).IsEqualTo("tenant-2");
        await Assert.That(rows.GetRawText()).DoesNotContain("removed-row-secret-canary");
    }

    [Test]
    public async Task SevenFieldTypesUseTypedControlsWithoutCompoundJsonTextareas()
    {
        JsonNode definition = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        BrowserFixture.WithField(definition, name: "count",
            schema: """{"type":"integer","title":"Count","x-configurator":{"sensitivity":"public","detail":"standard"}}""", "schema.integer");
        BrowserFixture.WithField(definition, name: "rate",
            schema: """{"type":"number","title":"Rate","x-configurator":{"sensitivity":"public","detail":"standard"}}""", "schema.number");
        BrowserFixture.WithField(definition, name: "tags", schema: """
            {"type":"array","title":"Tags","maxItems":3,"x-configurator":{"sensitivity":"public","detail":"standard"},
             "items":{"type":"string","x-configurator":{"sensitivity":"public"}}}
            """, "schema.array", "schema.bounds");
        BrowserFixture.WithField(definition, name: "settings", schema: """
            {"type":"object","title":"Settings","additionalProperties":false,"x-configurator":{"sensitivity":"sensitive","detail":"standard"},
             "properties":{"enabled":{"type":"boolean","title":"Enabled","x-configurator":{"sensitivity":"public","detail":"standard"}}}}
            """);
        Definition admitted = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(definition.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, admitted));
        await BrowserFixture.NotifyChoiceAsync(component, @field: "mode", value: "cluster").ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.NotifyChoiceAsync(component, @field: "replicas", value: "true").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='hostname'] input").InputAsync(new ChangeEventArgs { Value = "example.test" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='count'] input").InputAsync(new ChangeEventArgs { Value = "7" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='rate'] input").InputAsync(new ChangeEventArgs { Value = "1.25" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='count'] input").GetAttribute("type")).IsEqualTo("text");
        await Assert.That(component.Find("[data-field='count'] input").GetAttribute("inputmode")).IsEqualTo("numeric");
        await Assert.That(component.Find("[data-field='rate'] input").GetAttribute("type")).IsEqualTo("text");
        await Assert.That(component.Find("[data-field='rate'] input").GetAttribute("inputmode")).IsEqualTo("decimal");
        await component.Find("[data-field='tags'] > fieldset > button[data-action='add-item']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-field='tags.0'] input").InputAsync(new ChangeEventArgs { Value = "blue" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='tags.0'] input").GetAttribute("value")).IsEqualTo("blue");
        await Assert.That(component.Find("[data-field='settings.enabled'] input").GetAttribute("type")).IsEqualTo("password");
        await component.Find("[data-field='settings.enabled'] input").InputAsync(new ChangeEventArgs { Value = "false" }).ConfigureAwait(continueOnCapturedContext: true);
        var values = component.FindComponents<ConfigurationField>()[0].Instance.Form.Snapshot().Values;
        await Assert.That(values["count"].GetInt64()).IsEqualTo(7);
        await Assert.That(values["rate"].GetDecimal()).IsEqualTo(1.25m);
        await Assert.That(values["tags"][0].GetString()).IsEqualTo("blue");
        await Assert.That(values["settings"].GetProperty("enabled").GetBoolean()).IsFalse();
        await Assert.That(component.FindAll("textarea")).IsEmpty();
    }
}
