namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json;
using Bunit;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

internal sealed class BrowserOutputSelectionTests
{
    private static Definition NestedOutput() =>
        DefinitionSourceCodec.ParseJson("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"d66d02af-6a66-4396-9717-452e8eb9541b","revision":1},
             "project":{"id":"example.nested","name":"Nested output"},"applicationVersions":["1.0"],
             "configuration":{"type":"object","additionalProperties":false,"required":["delivery"],
               "x-configurator":{"sensitivity":"public"},"properties":{
                 "delivery":{"type":"object","additionalProperties":false,"required":["target"],
                   "x-configurator":{"sensitivity":"public"},"properties":{
                     "target":{"type":"string","enum":["a","b"],"x-configurator":{"sensitivity":"public","initialValue":"a"}},
                     "note":{"type":"string","x-configurator":{"sensitivity":"public"}}}},
                 "hostname":{"type":"string","x-configurator":{"sensitivity":"public"}}}},
             "presentation":{"defaultJourney":"setup",
               "sections":[{"id":"delivery","title":"Delivery","pointers":["/delivery/target","/delivery/note","/hostname"]}],
               "journeys":[{"id":"setup","title":"Setup","sections":["delivery"]}],
               "outputSelector":{"pointer":"/delivery/target","options":[
                 {"value":"a","title":"A","artifactIds":["out-a.json"]},{"value":"b","title":"B","artifactIds":["out-b.json"]}]}},
             "outputs":{
               "a.json":{"format":"json","when":{"op":"equals","reference":{"scope":"root","path":"/delivery/target"},"value":"a"}},
               "b.json":{"format":"json","when":{"op":"equals","reference":{"scope":"root","path":"/delivery/target"},"value":"b"}}}}
            """u8.ToArray());

    [Test]
    [Arguments(ConfigureLayoutMode.SectionBySection)]
    [Arguments(ConfigureLayoutMode.AllSections)]
    public async Task NestedOutputSelectorKeepsSiblingEditableAndReviewableInBothLayouts(ConfigureLayoutMode layout)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, NestedOutput()));
        var form = component.FindComponent<ConfigurationConfigurePanel>().Instance.Form;
        await component.InvokeAsync(() => form.SetConfigureLayoutMode(layout)).ConfigureAwait(continueOnCapturedContext: true);
        foreach (string path in new[] { "delivery", "delivery.note" })
        {
            var expand = component.FindAll($"[data-field='{path}'] > div > button[data-action='expand-field']").SingleOrDefault();
            if (expand is not null) await expand.ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        }

        await Assert.That(component.FindAll("#configuration-output").Count).IsEqualTo(1);
        await Assert.That(component.FindAll("[data-field='delivery.target']")).IsEmpty();
        await component.Find("[data-field='delivery.note'] input").InputAsync(new ChangeEventArgs { Value = "synthetic-note" }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["delivery"].GetProperty("note").GetString()).IsEqualTo("synthetic-note");
        await Assert.That(component.FindAll("[data-field='delivery.target']")).IsEmpty();
        long revision = form.InputRevision;

        await BrowserFixture.SelectPanelAsync(component, "review").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.FindAll("[data-review-path='delivery.note']").Count).IsEqualTo(1);
        await Assert.That(component.FindAll("[data-review-path='delivery.target']")).IsEmpty();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
    }

    [Test]
    [Arguments("target", true)]
    [Arguments("note", false)]
    [Arguments("", false)]
    public async Task OnlyTheExactNestedOutputCorrectionOpensTheOutputControl(string property, bool opensOutput)
    {
        Definition definition = NestedOutput();
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        var form = component.FindComponent<ConfigurationConfigurePanel>().Instance.Form;
        long revision = form.InputRevision;
        await BrowserFixture.SelectPanelAsync(component, "review").ConfigureAwait(continueOnCapturedContext: true);
        var correct = component.FindComponent<ConfigurationReviewPanel>().Instance.CorrectField;
        var location = new DefinitionCorrectionLocation(revision,
            property.Length == 0 ? [] : [DefinitionLocationSegment.Property(property)]);
        var diagnostic = new DefinitionDiagnostic(code: "value-required", fieldId: "delivery", location);

        await component.InvokeAsync(() => correct.InvokeAsync(diagnostic)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.Find("[data-workflow-step='configure']").GetAttribute("aria-current")).IsEqualTo("step");
        await Assert.That(component.Find("#workspace-advanced-options").HasAttribute("hidden")).IsEqualTo(!opensOutput);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
    }

    [Test]
    public async Task ReuseRejectsIneligibleFormatsAndPreservesCurrentFormatDuringOrdinaryEdits()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, Definition("file.kind")));
        var form = component.FindComponent<ConfigurationConfigurePanel>().Instance.Form;
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("#import-artifact").GetAttribute("value")).IsEqualTo("settings");
        await component.InvokeAsync(() => form.SelectOutput("identity")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("#import-artifact").GetAttribute("value")).IsEqualTo("identity");
        await component.Find("#import-artifact").ChangeAsync(new ChangeEventArgs { Value = "settings" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => form.EditValue(["hostname"], "synthetic.test")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("#import-artifact").GetAttribute("value")).IsEqualTo("identity");
        await Assert.That(component.FindAll("#import-artifact option[value='settings']")).IsEmpty();
        await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "compare" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => component.Instance.DiscardAsync()).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => component.Instance.BeginAsync()).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("#import-purpose").GetAttribute("value")).IsEqualTo("fill");
        await Assert.That(component.Find("#import-artifact").GetAttribute("value")).IsEqualTo("settings");
    }

    [Test]
    [Arguments("deployment/target")]
    [Arguments("file.kind")]
    public async Task ImplicitEntryPreservesCoreInitializationWithoutSupplyingAnAnswer(string fieldName)
    {
        Definition definition = Definition(fieldName);
        var context = BrowserFixture.Context(new BrowserDefinitionRegistry([definition]));
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo($"/launch/{definition.FamilyId:D}");
        var component = context.Render<App>();
        var form = component.FindComponent<ConfigurationConfigurePanel>().Instance.Form;
        await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.FromSegments([fieldName]), out JsonElement value)).IsTrue();
        await Assert.That(value.GetString()).IsEqualTo("settings");
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
        await Assert.That(form.InputRevision).IsEqualTo(0L);
    }

    [Test]
    [Arguments("deployment/target")]
    [Arguments("file.kind")]
    public async Task ExplicitEntrySuppliesItsBoundValueOnceAndNeverOverridesLaterEdits(string fieldName)
    {
        Definition definition = Definition(fieldName);
        var context = BrowserFixture.Context(new BrowserDefinitionRegistry([definition]));
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo($"/launch/{definition.FamilyId:D}?entry=identity");
        var component = context.Render<App>();
        var editor = component.FindComponent<ConfigurationEditor>();
        var form = component.FindComponent<ConfigurationConfigurePanel>().Instance.Form;
        await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.FromSegments([fieldName]), out JsonElement value)).IsTrue();
        await Assert.That(value.GetString()).IsEqualTo("identity");
        await Assert.That(form.Snapshot().Values[fieldName].GetString()).IsEqualTo("identity");
        await Assert.That(form.InputRevision).IsEqualTo(1L);
        await component.InvokeAsync(() => form.SelectOutput("settings")).ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        await component.InvokeAsync(() => form.SelectOutput("unknown")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        editor.Render(parameters => parameters.Add(item => item.Definition, definition));
        await Assert.That(form.Snapshot().Values[fieldName].GetString()).IsEqualTo("settings");
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(component.FindComponent<ConfigurationConfigurePanel>().Instance.Form).IsSameReferenceAs(form);
    }

    [Test]
    public async Task EventStartsAtEnvironmentAndBasicsWithoutSelectingAnOutput()
    {
        BrowserDefinitionRegistry registry = BrowserDefinitionRegistry.LoadBundled();
        Definition definition = registry.Current.Resolve(Guid.Parse("f79259e8-af23-49b0-8d8d-6e371cc96080"));
        var context = BrowserFixture.Context(registry);
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo($"/launch/{definition.FamilyId:D}");
        var component = context.Render<App>();
        var form = component.FindComponent<ConfigurationConfigurePanel>().Instance.Form;
        await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/operation"), out JsonElement value)).IsTrue();
        await Assert.That(value.GetString()).IsEqualTo("environment");
        await Assert.That(form.InputRevision).IsEqualTo(0L);
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
        await Assert.That(component.Find("[data-section-panel]").GetAttribute("data-section-panel")).IsEqualTo("basics");
        await Assert.That(component.Find("#configuration-recipe").GetAttribute("value")).IsEqualTo("standalone");
        await Assert.That(component.Find("#configuration-scope").GetAttribute("value")).IsEqualTo("all");
        await Assert.That(form.ConfigurationContext!.EligibleArtifactIds).IsEquivalentTo(["environment-standalone"]);
        await Assert.That(component.FindAll("[data-field='apiEndpoint']")).IsEmpty();
        await Assert.That(component.FindAll("[data-field='deployment.recipe'], [data-field='deployment.scope']")).IsEmpty();
    }

    private static Definition Definition(string fieldName)
    {
        string pointer = DefinitionPath.FromSegments([fieldName]).ToPointer();
        return DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"d66d02af-6a66-4396-9717-452e8eb9541b","revision":1},
             "project":{"id":"example.output","name":"Output selection"},"applicationVersions":["1.0"],
             "entryPoints":["identity","settings"],
             "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
              "properties":{
               "OUTPUT_FIELD":{"type":"string","enum":["identity","settings"],
                 "x-configurator":{"sensitivity":"public","initialValue":"settings"}},
               "hostname":{"type":"string","x-configurator":{"sensitivity":"public"}}}},
             "presentation":{"defaultJourney":"configure",
              "sections":[{"id":"configure","title":"Configure","pointers":["OUTPUT_PATH","/hostname"]}],
              "journeys":[{"id":"configure","title":"Configure","sections":["configure"]}],
              "outputSelector":{"pointer":"OUTPUT_PATH","options":[
               {"value":"settings","title":"Settings file","artifactIds":["settings"]},
               {"value":"identity","title":"Identity file","artifactIds":["identity"]}]}},
             "outputs":{
              "settings.json":{"id":"settings","format":"json","projection":{"op":"object","members":{
                "hostname":{"op":"copy","reference":{"scope":"root","path":"/hostname"}}},
                "when":{"op":"equals","reference":{"scope":"root","path":"OUTPUT_PATH"},"value":"settings"}}},
              "identity.json":{"id":"identity","format":"json","projection":{"op":"object","members":{
                "hostname":{"op":"copy","reference":{"scope":"root","path":"/hostname"}}},
                "when":{"op":"equals","reference":{"scope":"root","path":"OUTPUT_PATH"},"value":"identity"}}}}}
            """.Replace(oldValue: "OUTPUT_FIELD", newValue: fieldName, StringComparison.Ordinal)
            .Replace(oldValue: "OUTPUT_PATH", newValue: pointer, StringComparison.Ordinal)));
    }
}
