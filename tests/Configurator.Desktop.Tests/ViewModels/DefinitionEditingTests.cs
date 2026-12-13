namespace Configurator.Desktop.Tests.ViewModels;

using System.Text;
using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Presentation;

internal sealed class DefinitionEditingTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task FactoryAdmitsRootPlacementAndRetiresPreviousBindings(bool variant)
    {
        using var current = new DefinitionFormModel(Definition().Preparation);
        using var factory = new FormFieldFactory();
        StringFieldViewModel text = (StringFieldViewModel)factory.Create(current).Single(field => field.Id == "text");
        using JsonDocument original = JsonDocument.Parse(Definition().CanonicalBytes);
        string schema = variant ? original.RootElement.GetProperty("configuration").GetProperty("properties").GetProperty("provider").GetRawText()
            : """{"type":"object","additionalProperties":{"type":"integer"}}""";
        using var next = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes($$$$"""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"198d708d-caba-4e48-a00d-b06242151620","revision":1},
             "project":{"id":"root-admission","name":"Root admission"},"applicationVersions":["1"],
             "configuration":{{{{schema}}}},"outputs":{"config.json":{"id":"config","format":"json"}}}
            """)).Preparation);
        long revision = current.InputRevision;
        var root = (RootFieldViewModel)factory.Create(next).Single();
        await Assert.That(root.Editor is VariantFieldViewModel).IsEqualTo(variant);
        await Assert.That(root.Editor is MapFieldViewModel).IsEqualTo(!variant);
        text.Text = "retired-binding";
        await Assert.That(text.ClearCommand.CanExecute(null)).IsFalse();
        await Assert.That(current.InputRevision).IsEqualTo(revision);
        await Assert.That(next.Snapshot().Values.Count).IsEqualTo(0);
    }

    [Test]
    public async Task DocumentAdoptionRefreshesStableOrdinaryDesktopFields()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        using var factory = new FormFieldFactory();
        StringFieldViewModel text = (StringFieldViewModel)factory.Create(form).Single(field => field.Id == "text");
        using var document = form.OpenDocument();
        using var parsed = document.Parse(
            """{"answerContractVersion":"0.0.1","values":{"text":"document"},"omitted":[]}"""u8.ToArray());
        await Assert.That(parsed.Succeeded).IsTrue();
        await Assert.That(document.Apply(parsed.Candidate!).Succeeded).IsTrue();
        await Assert.That(text.Text).IsEqualTo("document");
        text.Text = "typed";
        await Assert.That(form.Snapshot().Values["text"].GetString()).IsEqualTo("typed");
    }

    [Test]
    public async Task WorkspaceLocalesRefreshActionsIndependentlyOfHostCulture()
    {
        using var english = new DefinitionFormModel(Definition().Preparation);
        using var arabic = new DefinitionFormModel(Definition().Preparation);
        using var englishFactory = new FormFieldFactory();
        using var arabicFactory = new FormFieldFactory();
        FieldViewModel first = englishFactory.Create(english)[0];
        FieldViewModel second = arabicFactory.Create(arabic)[0];
        var changes = new List<string?>();
        second.PropertyChanged += (_, change) => changes.Add(change.PropertyName);
        string original = first.ClearLabel;
        arabic.SelectLocale("ar");
        await Assert.That(first.ClearLabel).IsEqualTo(original);
        await Assert.That(second.ClearLabel.Any(character => character is >= '\u0600' and <= '\u06ff')).IsTrue();
        await Assert.That(changes.Contains(nameof(FieldViewModel.ClearLabel))).IsTrue();
        arabic.SelectLocale("en");
        await Assert.That(second.ClearLabel).IsEqualTo(original);
    }

    [Test]
    public async Task MixedMapKeepsDeclaredEditorsSeparateFromLiteralAdditionalEntries()
    {
        using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"380d5cdd-e1a1-4ddd-91c1-05f42486c0e8","revision":1},
             "project":{"id":"mixed-map","name":"Mixed map"},"applicationVersions":["1"],
             "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
               "mixed":{"type":"object","maxProperties":3,"required":["label","mode"],
                 "x-configurator":{"sensitivity":"public","detail":"basic"},
                 "properties":{
                   "label":{"type":"string","title":"Display label","minLength":1,"x-configurator":{"sensitivity":"public","detail":"basic"}},
                   "mode":{"type":"boolean","enum":[true,false],"x-configurator":{"sensitivity":"public","detail":"basic"}}},
                 "additionalProperties":{"type":"integer","minimum":1,"x-configurator":{"sensitivity":"public","detail":"basic"}}}}},
             "outputs":{"config.json":{"id":"config","format":"json"}}}
            """u8.ToArray()).Preparation);
        using var factory = new FormFieldFactory();
        var map = (MapFieldViewModel)factory.Create(form).Single();
        form.SetValue(["mixed"], JsonSerializer.SerializeToElement(new { label = "ready" }));
        await Assert.That(map.Entries.Count).IsEqualTo(0);
        var label = (StringFieldViewModel)map.Children.Single(child => child.Id == "label");
        var mode = (EnumFieldViewModel)map.Children.Single(child => child.Id == "mode");
        await Assert.That(label.Title).IsEqualTo("Display label");
        await Assert.That(label.Text).IsEqualTo("ready");
        await Assert.That(mode.IsRequired).IsTrue();
        await Assert.That(mode.HasError).IsTrue();
        int focus = mode.FocusRequestVersion;
        map.RequestFocus();
        await Assert.That(mode.FocusRequestVersion).IsEqualTo(focus + 1);
        await Assert.That(mode.RemoveCommand.CanExecute(null)).IsFalse();
        map.NewKey = "mode";
        await Assert.That(map.AddEntryCommand.CanExecute(null)).IsFalse();
        mode.SelectedIndex = 2;
        await Assert.That(form.Snapshot().Values["mixed"].GetProperty("mode").GetBoolean()).IsFalse();
        label.Text = "";
        await Assert.That(label.HasError).IsTrue();
        focus = label.FocusRequestVersion;
        map.RequestFocus();
        await Assert.That(label.FocusRequestVersion).IsEqualTo(focus + 1);
        label.Text = "corrected";
        map.NewKey = "Label";
        map.AddEntryCommand.Execute(null);
        var entry = (NumericFieldViewModel)map.Entries.Single();
        await Assert.That(entry.Id).IsEqualTo("Label");
        await Assert.That(entry.HasError).IsTrue();
        focus = entry.FocusRequestVersion;
        map.RequestFocus();
        await Assert.That(entry.FocusRequestVersion).IsEqualTo(focus + 1);
        entry.Text = "7";
        await Assert.That(form.Snapshot().Values["mixed"].GetProperty("Label").GetInt32()).IsEqualTo(7);
        await Assert.That(form.Validate().IsReady).IsTrue();
        map.NewKey = "literal/key";
        await Assert.That(map.AddEntryCommand.CanExecute(null)).IsFalse();
        map.RemoveEntryCommand.Execute(entry);
        await Assert.That(map.AddEntryCommand.CanExecute(null)).IsTrue();
        map.AddEntryCommand.Execute(null);
        FieldViewModel literal = map.Entries.Single();
        literal.Text = "8";
        label.ClearCommand.Execute(null);
        await Assert.That(label.HasError).IsTrue();
        await Assert.That(ReferenceEquals(objA: label, objB: map.Children.Single(child => child.Id == "label"))).IsTrue();
        label.Text = "restored";
        await Assert.That(ReferenceEquals(objA: mode, objB: map.Children.Single(child => child.Id == "mode"))).IsTrue();
        await Assert.That(ReferenceEquals(objA: literal, objB: map.Entries.Single())).IsTrue();
        await Assert.That(form.Snapshot().Values["mixed"].GetProperty("literal/key").GetInt32()).IsEqualTo(8);
        long revision = form.InputRevision;
        entry.Text = "99";
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        factory.Dispose();
        label.Text = "retired";
        mode.SelectedIndex = 1;
        literal.Text = "99";
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(map.AddEntryCommand.CanExecute(null)).IsFalse();
    }

    [Test]
    public async Task MapEntriesKeepLiteralIdentityAndSafeCorrectionFactsAcrossRemoval()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        using var factory = new FormFieldFactory();
        var map = (MapFieldViewModel)factory.Create(form).Single(field => field.Id == "named");
        map.NewKey = new string('x', 65_537);
        await Assert.That(map.AddEntryCommand.CanExecute(null)).IsFalse();
        map.NewKey = "literal/key";
        map.AddEntryCommand.Execute(null);
        FieldViewModel first = map.Entries.Single();
        await Assert.That(first.HasError).IsTrue();
        first.Text = "5";
        await Assert.That(first.HasError).IsFalse();
        map.NewKey = "LITERAL/key";
        map.AddEntryCommand.Execute(null);
        FieldViewModel removed = map.Entries.Single(entry => entry.Id == "LITERAL/key");
        map.RemoveEntryCommand.Execute(removed);
        long revision = form.InputRevision;
        removed.Text = "99";
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(ReferenceEquals(objA: first, objB: map.Entries.Single())).IsTrue();
        await Assert.That(form.Snapshot().Values["named"].GetProperty("literal/key").GetInt32()).IsEqualTo(5);
        map.NewKey = "private-draft";
        factory.Dispose();
        await Assert.That(map.NewKey).IsEqualTo("");
        await Assert.That(map.AddEntryCommand.CanExecute(null)).IsFalse();
    }

    [Test]
    public async Task ReselectingProviderKeepsValuesButSwitchingBranchRetiresOldEditors()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        using var factory = new FormFieldFactory();
        var provider = (VariantFieldViewModel)factory.Create(form).Single(field => field.Id == "provider");
        provider.SelectedChoice = provider.Choices[0];
        FieldViewModel count = provider.Children.Single(child => child.Id == "count");
        count.Text = "3";
        provider.SelectedChoice = provider.Choices[0];
        await Assert.That(form.Snapshot().Values["provider"].GetProperty("count").GetInt32()).IsEqualTo(3);
        provider.SelectedChoice = provider.Choices[1];
        long revision = form.InputRevision;
        count.Text = "9";
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values["provider"].GetRawText()).IsEqualTo("""{"kind":"second"}""");
    }

    [Test]
    public async Task NativeLabelsAndTypedValuesUseSharedLocaleAndRequiredFacts()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        using var factory = new FormFieldFactory();
        IReadOnlyList<FieldViewModel> fields = factory.Create(form);
        var choice = (EnumFieldViewModel)fields.Single(field => field.Id == "choice");
        var settings = (ObjectFieldViewModel)fields.Single(field => field.Id == "settings");
        FieldViewModel value = settings.Children.Single(child => child.Id == "value");
        await Assert.That(choice.Choices[1].Label).IsEqualTo(choice.Choices[2].Label);
        await Assert.That(choice.Choices[1].Index).IsNotEqualTo(choice.Choices[2].Index);
        await Assert.That(value.IsRequired).IsFalse();
        form.EditValue(["settings", "enabled"], "true");
        await Assert.That(value.IsRequired).IsTrue();
        await Assert.That(value.HasError).IsTrue();
        choice.SetNullCommand.Execute(null);
        await Assert.That(form.Snapshot().Values["choice"].ValueKind).IsEqualTo(JsonValueKind.Null);
        choice.ResetCommand.Execute(null);
        choice.ApplySuggestionCommand.Execute(null);
        await Assert.That(form.Snapshot().Values["choice"].GetInt32()).IsEqualTo(2);
        long before = form.InputRevision;
        form.SelectLocale("ar");
        await Assert.That(choice.Choices[1].Label).IsEqualTo("Translated equal");
        await Assert.That(form.InputRevision).IsEqualTo(before);
        await Assert.That(form.Snapshot().Values["choice"].GetInt32()).IsEqualTo(2);
    }

    [Test]
    public async Task RepeatedDeliberateScalarEditStillRetiresPriorOperationAuthority()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        using var factory = new FormFieldFactory();
        var text = (StringFieldViewModel)factory.Create(form).Single(field => field.Id == "text");
        text.Text = "same";
        long before = form.InputRevision;
        text.Text = "same";
        await Assert.That(form.InputRevision).IsEqualTo(before + 1);
        await Assert.That(form.Snapshot().Values["text"].GetString()).IsEqualTo("same");
    }

    [Test]
    public async Task RepeatedTypedChoiceIsIntentEvenWhenTheInitializedValueAlreadyMatches()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        using var factory = new FormFieldFactory();
        var choice = (EnumFieldViewModel)factory.Create(form).Single(field => field.Id == "choice");
        long before = form.InputRevision;
        choice.SelectedIndex = 1;
        await Assert.That(form.InputRevision).IsEqualTo(before + 1);
        await Assert.That(form.Snapshot().Values["choice"].GetInt32()).IsEqualTo(1);
    }

    internal static Definition Definition() => DefinitionSourceCodec.ParseJson("""
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"380d5cdd-e1a1-4ddd-91c1-05f42486c0e8","revision":1},
         "project":{"id":"desktop-typed","name":"Desktop typed"},"applicationVersions":["1"],
         "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
           "text":{"type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}},
           "settings":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public","detail":"basic","initialValue":{}},"properties":{
             "enabled":{"type":"boolean","x-configurator":{"sensitivity":"public","detail":"basic","initialValue":false}},
             "value":{"type":"integer","x-configurator":{"sensitivity":"public","detail":"basic"}}},
             "if":{"properties":{"enabled":{"const":true}},"required":["enabled"]},"then":{"required":["value"]}},
           "named":{"type":"object","x-configurator":{"sensitivity":"public","detail":"basic"},
             "additionalProperties":{"type":"integer","minimum":1,"x-configurator":{"sensitivity":"public","detail":"basic"}}},
           "provider":{"type":"object","x-configurator":{"sensitivity":"public","detail":"basic"},"oneOf":[
             {"type":"object","additionalProperties":false,"required":["kind"],"x-configurator":{"sensitivity":"public"},"properties":{
               "kind":{"type":"string","const":"first","x-configurator":{"sensitivity":"public","detail":"basic"}},"count":{"type":"integer","x-configurator":{"sensitivity":"public","detail":"basic"}}}},
             {"type":"object","additionalProperties":false,"required":["kind"],"x-configurator":{"sensitivity":"public"},"properties":{
               "kind":{"type":"string","const":"second","x-configurator":{"sensitivity":"public","detail":"basic"}},"other":{"type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}}}]},
           "choice":{"type":["integer","null"],"enum":[1,2,null],"x-configurator":{"sensitivity":"public","detail":"basic",
             "initialValue":1,"suggestedValue":2,"choices":[{"value":1,"label":"Equal"},{"value":2,"label":"Equal"},{"value":null,"label":"Null"}]}}
         }},
         "localization":{"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{
           "/configuration/properties/choice/x-configurator/choices/0/label":"Translated equal"}}}},
         "outputs":{"config.json":{"id":"config","format":"json"}}}
        """u8.ToArray());
}
