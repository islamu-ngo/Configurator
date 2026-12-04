namespace Configurator.Browser.Tests;

using System.Text.Json;
using Bunit;
using Configurator.Browser.Components.Configuration;
using Configurator.Browser.Layout;
using Configurator.Browser.Services;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

public sealed class BrowserEditingTests
{
    private static readonly string?[] ChoiceOrdinals = ["", "0", "1", "2"];
    [Test]
    [Arguments("en", "Enabled setting")]
    [Arguments("ar", "Localized enabled setting")]
    public async Task DeclaredObjectChildrenUseLocalizedPresentationLabels(string locale, string expected)
    {
        var packed = Packed();
        using var form = new DefinitionFormModel(packed.Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        form.SelectLocale(locale);
        long revision = form.InputRevision;
        await using var context = BrowserFixture.Context(new BrowserDefinitionRegistry([packed]));
        var fields = context.Render<ConfigurationSectionFields>(parameters => parameters
            .Add(component => component.Form, form)
            .Add(component => component.Fields, form.Validate().Fields.Where(item => item.Id == "settings").ToArray()));
        var group = fields.Find("[data-field='settings.enabled'] [role='radiogroup']");
        string labelId = group.GetAttribute("aria-labelledby")!;
        await Assert.That(fields.Find($"[id='{labelId}']").TextContent).Contains(expected);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values.ContainsKey("settings")).IsFalse();
    }

    [Test]
    [Arguments("""
        "required":["value"],"properties":{"value":{"type":"string","x-configurator":{"sensitivity":"public"}}}
        """, false)]
    [Arguments("""
        "required":["Name"],"properties":{"Name":{"type":"string","x-configurator":{"sensitivity":"public"}},
        "name":{"type":"string","x-configurator":{"sensitivity":"public"}}}
        """, true)]
    [Arguments("""
        "properties":{"value":{"type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}}
        """, false)]
    [Arguments("""
        "required":["child"],"properties":{"child":{"type":"object","additionalProperties":false,
        "x-configurator":{"sensitivity":"public"},"properties":{"value":{"type":"string",
        "x-configurator":{"sensitivity":"public"}}}}}
        """, true)]
    public async Task OptionalDisclosurePreservesOrdinalRequiredNamesBasicDetailAndNestedProperties(
        string shape, bool expected)
    {
        var packed = DefinitionSourceCodec.ParseJson(System.Text.Encoding.UTF8.GetBytes($$$$"""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"84267bf1-d9a7-4a34-a709-f75be02ecd89","revision":1},
             "project":{"id":"optional-disclosure","name":"Optional disclosure"},"applicationVersions":["1"],
             "configuration":{"type":"object","additionalProperties":false,"required":["settings"],
              "x-configurator":{"sensitivity":"public"},"properties":{"settings":{"type":"object",
               "additionalProperties":false,"x-configurator":{"sensitivity":"public"},{{{{shape}}}}}}},
             "outputs":{"config.json":{"id":"config","format":"json"}}}
            """));
        using var form = new DefinitionFormModel(packed.Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        await using var context = BrowserFixture.Context(new BrowserDefinitionRegistry([packed]));
        var field = context.Render<ConfigurationSectionFields>(parameters => parameters
            .Add(component => component.Form, form)
            .Add(component => component.Fields, form.Validate().Fields.Where(item => item.Id == "settings").ToArray()));
        const string disclosure = "[data-field='settings'] > fieldset > [data-action='expand-optional']";
        long revision = form.InputRevision;
        await Assert.That(field.FindAll(disclosure).Count).IsEqualTo(expected ? 1 : 0);
        if (expected)
        {
            await field.Find(disclosure).ClickAsync(new MouseEventArgs());
            await Assert.That(form.IsEditorExpanded(["settings"])).IsTrue();
        }
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
    }

    [Test]
    public async Task ConditionalRequiredLabelsFollowCoreFactsRatherThanStaticSchemaHints()
    {
        var packed = Packed();
        using var form = new DefinitionFormModel(packed.Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        await using var context = BrowserFixture.Context(new BrowserDefinitionRegistry([packed]));
        var field = context.Render<ConfigurationSectionFields>(parameters => parameters
            .Add(component => component.Form, form)
            .Add(component => component.Fields, form.Validate().Fields.Where(item => item.Id == "settings").ToArray()));
        await Assert.That(field.FindAll("[data-field='settings.value'] .configuration-field__requirement")).IsEmpty();
        form.SetValue(["settings", "enabled"], JsonSerializer.SerializeToElement(true));
        field.Render();
        await Assert.That(field.Find("[data-field='settings.value'] .configuration-field__requirement").TextContent).IsEqualTo("Required");
        form.SetValue(["settings", "enabled"], JsonSerializer.SerializeToElement(false));
        field.Render();
        await Assert.That(field.FindAll("[data-field='settings.value'] .configuration-field__requirement")).IsEmpty();
    }
    [Test]
    public async Task LocalFilePickerUsesDeclaredDefaultLocaleBeforeAnswerCollection()
    {
        var seed = Packed();
        await using var context = BrowserFixture.Context(new BrowserDefinitionRegistry([]));
        await using var policy = new BrowserOfflinePolicy(context.JSInterop.JSRuntime);
        context.Services.AddSingleton(policy);
        var page = context.Render<Configurator.Browser.Pages.Open>();
        var input = page.FindComponent<InputFile>();
        await page.InvokeAsync(() => input.UploadFiles(
            InputFileContent.CreateFromBinary(seed.CanonicalBytes.ToArray(), "synthetic-local.json")));
        await page.Find("[data-action='open-workspace']").ClickAsync(new MouseEventArgs());
        await Assert.That(page.Find(".configuration-editor").GetAttribute("lang")).IsEqualTo("en");
        await Assert.That(context.Services.GetRequiredService<BrowserNavigationState>().Culture.Locale).IsEqualTo("en");
    }

    [Test]
    public async Task LaunchAndWorkspaceUseDeclaredDefaultLocaleWithoutEditingAnswers()
    {
        var seed = Packed();
        var registry = new BrowserDefinitionRegistry([seed]);
        BrowserLaunchSelection selected = BrowserLaunchSelection.Resolve(registry.Current, seed.FamilyId.ToString("D"), "");
        await Assert.That(selected.Locale).IsEqualTo("en");
        await using var context = BrowserFixture.Context(registry);
        var editor = context.Render<MainLayout>(parameters => parameters.Add(item => item.Body, builder =>
        {
            builder.OpenComponent<ConfigurationEditor>(0);
            builder.AddAttribute(1, nameof(ConfigurationEditor.Definition), seed);
            builder.AddAttribute(2, nameof(ConfigurationEditor.InitialLocale), "ar");
            builder.CloseComponent();
        }));
        var form = editor.FindComponents<ConfigurationField>()[0].Instance.Form;
        long revision = form.InputRevision;
        await Assert.That(editor.Find(".configuration-editor").GetAttribute("lang")).IsEqualTo("ar");
        await Assert.That(editor.Find(".configuration-editor").GetAttribute("dir")).IsEqualTo("rtl");
        await Assert.That(editor.Find("[data-field='choice'] label[for]").TextContent).Contains("Translated choice");
        await BrowserFixture.SwitchLocaleAsync(context, editor, "en");
        await Assert.That(editor.Find(".configuration-editor").GetAttribute("dir")).IsEqualTo("ltr");
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
    }

    [Test]
    public async Task TypedChoicesRetainDistinctOrdinalsAndNullOmissionResetAreSeparateActions()
    {
        var packed = Packed();
        using var form = new DefinitionFormModel(packed.Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        await using var context = BrowserFixture.Context(new BrowserDefinitionRegistry([packed]));
        var field = context.Render<ConfigurationSectionFields>(parameters => parameters
            .Add(component => component.Form, form)
            .Add(component => component.Fields, form.Validate().Fields.Where(item => item.Id == "choice").ToArray()));
        await Assert.That(field.FindComponents<MudSelectItem<string>>().Select(item => item.Instance.Value))
            .IsEquivalentTo(ChoiceOrdinals);
        var staleReset = field.FindComponent<ConfigurationFieldActions>().Instance.OnReset;
        await field.InvokeAsync(() => field.FindComponent<ConfigurationFieldActions>().Instance.OnSuggest.InvokeAsync());
        await Assert.That(form.Snapshot().Values["choice"].GetInt32()).IsEqualTo(2);
        await field.InvokeAsync(() => staleReset.InvokeAsync());
        await Assert.That(form.Snapshot().Values["choice"].GetInt32()).IsEqualTo(2);
        field.Render();
        await field.InvokeAsync(() => field.FindComponent<ConfigurationFieldActions>().Instance.OnNull.InvokeAsync());
        await Assert.That(form.Snapshot().Values["choice"].ValueKind).IsEqualTo(JsonValueKind.Null);
        field.Render();
        await field.InvokeAsync(() => field.FindComponent<ConfigurationFieldActions>().Instance.OnOmit.InvokeAsync());
        await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/choice"), out _)).IsFalse();
        field.Render();
        long before = form.InputRevision;
        await field.InvokeAsync(() => field.FindComponent<ConfigurationFieldActions>().Instance.OnReset.InvokeAsync());
        await Assert.That(form.InputRevision).IsEqualTo(before + 1);
        await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/choice"), out JsonElement initialized)).IsTrue();
        await Assert.That(initialized.GetInt32()).IsEqualTo(1);
    }

    [Test]
    public async Task RetiredVariantCallbackCannotEditAfterViewOnlyUnmountAndRemount()
    {
        var packed = Packed();
        using var form = new DefinitionFormModel(packed.Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        await using var context = BrowserFixture.Context(new BrowserDefinitionRegistry([packed]));
        form.SetEditorExpanded(["provider"], true);
        var field = context.Render<ConfigurationSectionFields>(parameters => parameters
            .Add(component => component.Form, form)
            .Add(component => component.Fields, form.Validate().Fields.Where(item => item.Id == "provider").ToArray()));
        var stale = field.FindComponent<MudSelect<string>>().Instance.ValueChanged;
        form.SetEditorExpanded(["provider"], false);
        field.Render();
        form.SetEditorExpanded(["provider"], true);
        field.Render();
        await field.InvokeAsync(() => stale.InvokeAsync("1"));
        await Assert.That(form.Snapshot().Values.ContainsKey("provider")).IsFalse();
        await field.InvokeAsync(() => field.FindComponent<MudSelect<string>>().Instance.ValueChanged.InvokeAsync("1"));
        await Assert.That(form.Snapshot().Values["provider"].GetProperty("kind").GetString()).IsEqualTo("second");
    }

    [Test]
    public async Task TypedMapEntriesRenderTheirDeclaredScalarEditors()
    {
        var packed = Packed();
        using var form = new DefinitionFormModel(packed.Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        await using var context = BrowserFixture.Context(new BrowserDefinitionRegistry([packed]));
        form.SetValue(["map"], JsonSerializer.SerializeToElement(new Dictionary<string, int> { ["literal/key"] = 4 }));
        var field = context.Render<ConfigurationSectionFields>(parameters => parameters
            .Add(component => component.Form, form)
            .Add(component => component.Fields, form.Validate().Fields.Where(item => item.Id == "map").ToArray()));
        await Assert.That(field.FindAll("[data-field='map.literal/key'] input").Count).IsEqualTo(1);
        await Assert.That(field.Markup).DoesNotContain("<textarea");
    }

    [Test]
    public async Task ArabicMapRejectsDuplicateAndMaximumPropertyEditsWithoutChangingAcceptedAnswers()
    {
        var packed = Packed();
        using var form = new DefinitionFormModel(packed.Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        form.SelectLocale("ar");
        form.SetValue(["map"], JsonSerializer.SerializeToElement(new Dictionary<string, int> { ["existing"] = 4 }));
        await using var context = BrowserFixture.Context(new BrowserDefinitionRegistry([packed]));
        var field = context.Render<ConfigurationSectionFields>(parameters => parameters
            .Add(component => component.Form, form)
            .Add(component => component.Fields, form.Validate().Fields.Where(item => item.Id == "map").ToArray()));
        long revision = form.InputRevision;
        foreach (string key in new[] { "existing", "extra" })
        {
            await field.InvokeAsync(() => field.FindComponents<MudTextField<string>>()
                .Single(item => item.Instance.InputId?.EndsWith("-new-key", StringComparison.Ordinal) == true)
                .Instance.ValueChanged.InvokeAsync(key));
            await field.Find("[data-action='add-map-entry']").ClickAsync(new MouseEventArgs());
            await Assert.That(form.InputRevision).IsEqualTo(revision);
            await Assert.That(form.Snapshot().Values["map"].EnumerateObject().Count()).IsEqualTo(1);
            await Assert.That(form.Snapshot().Values["map"].GetProperty("existing").GetInt32()).IsEqualTo(4);
            await Assert.That(field.FindComponents<MudTextField<string>>()
                .Single(item => item.Instance.InputId?.EndsWith("-new-key", StringComparison.Ordinal) == true).Instance.Error).IsTrue();
        }
    }

    [Test]
    public async Task ProviderBranchSelectionRendersOnlyTheSelectedDeclaredChildren()
    {
        var packed = Packed();
        using var form = new DefinitionFormModel(packed.Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        await using var context = BrowserFixture.Context(new BrowserDefinitionRegistry([packed]));
        form.SetValue(["provider"], JsonSerializer.SerializeToElement(new { kind = "first", count = 2 }));
        var field = context.Render<ConfigurationSectionFields>(parameters => parameters
            .Add(component => component.Form, form)
            .Add(component => component.Fields, form.Validate().Fields.Where(item => item.Id == "provider").ToArray()));
        await Assert.That(field.FindComponents<MudSelect<string>>().Count).IsGreaterThanOrEqualTo(1);
        await Assert.That(field.FindAll("[data-field='provider.count']").Count).IsEqualTo(1);
        await Assert.That(field.FindAll("[data-field='provider.other']").Count).IsEqualTo(0);
    }

    private static Definition Packed() => DefinitionSourceCodec.ParseJson("""
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"104f9cb6-a3bd-498f-a0c0-10d57a7d4732","revision":1},
         "project":{"id":"browser-typed","name":"Browser typed"},"applicationVersions":["1"],
         "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
           "settings":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public","initialValue":{}},
             "properties":{"enabled":{"type":"boolean","title":"Enabled setting","x-configurator":{"sensitivity":"public","initialValue":false}},
               "value":{"type":"integer","x-configurator":{"sensitivity":"public","detail":"basic"}}},
             "if":{"properties":{"enabled":{"const":true}},"required":["enabled"]},"then":{"required":["value"]}},
           "map":{"type":"object","maxProperties":1,"x-configurator":{"sensitivity":"public"},"additionalProperties":{"type":"integer","x-configurator":{"sensitivity":"public"}}},
           "choice":{"type":["integer","null"],"enum":[1,2,null],"title":"Choice","x-configurator":{"sensitivity":"public","detail":"basic",
             "initialValue":1,"suggestedValue":2,"choices":[{"value":1,"label":"Equal"},{"value":2,"label":"Equal"},{"value":null,"label":"Null"}]}},
           "provider":{"type":"object","x-configurator":{"sensitivity":"public"},"oneOf":[
             {"type":"object","additionalProperties":false,"required":["kind"],"x-configurator":{"sensitivity":"public"},"properties":{
               "kind":{"type":"string","const":"first","x-configurator":{"sensitivity":"public"}},"count":{"type":"integer","x-configurator":{"sensitivity":"public"}}}},
             {"type":"object","additionalProperties":false,"required":["kind"],"x-configurator":{"sensitivity":"public"},"properties":{
               "kind":{"type":"string","const":"second","x-configurator":{"sensitivity":"public"}},"other":{"type":"string","x-configurator":{"sensitivity":"public"}}}}]}}},
         "localization":{"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{
           "/configuration/properties/choice/title":"Translated choice",
           "/configuration/properties/settings/properties/enabled/title":"Localized enabled setting"}}}},
         "outputs":{"config.json":{"id":"config","format":"json"}}}
        """u8.ToArray());
}
