namespace Configurator.Terminal.Tests;

using System.Text;
using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal;

internal sealed partial class TerminalOfflineWorkflowTests
{
    [Test]
    public async Task GeneratedFieldIdentityDoesNotReplaceTheLiteralAnswerKey()
    {
        Definition definition = DefinitionSourceCodec.ParseJson("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"69cdb122-41d2-4fab-9b82-7929a889c726","revision":1},
             "project":{"id":"example","name":"Example"},"applicationVersions":["1"],
             "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
               "properties":{"expected/revision":{"type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}}},
             "outputs":{"config.json":{"format":"json"}}}
            """u8.ToArray());
        using var form = new DefinitionFormModel(definition.Preparation);
        TerminalFieldEditor.Slot slot = new TerminalFieldEditor(form).Slots.Single();
        await Assert.That(slot.Location.ToPointer()).IsEqualTo("/expected~1revision");
        await Assert.That(TerminalFieldEditor.Write(slot, "absent")).IsTrue();
        await Assert.That(form.Snapshot().Values.Keys).IsEquivalentTo(["expected/revision"]);
    }

    [Test]
    public async Task RootMapEditsLiteralCoordinatesWithoutPropertyProjection()
    {
        Definition definition = DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"e2871ba9-4ab8-43f6-b552-e1e6c4225bdd","revision":1},
             "project":{"id":"root-map","name":"Root map"},"applicationVersions":["1"],
             "configuration":{"type":"object","maxProperties":3,"x-configurator":{"sensitivity":"public"},
               "additionalProperties":{"type":["integer","null"],"x-configurator":{"sensitivity":"public"}}},
             "outputs":{"config.json":{"id":"config","format":"json"}}}
            """));
        using var form = new DefinitionFormModel(definition.Preparation);
        var editor = new TerminalFieldEditor(form);
        var root = editor.Slots.Single(slot => slot.Location.Segments.Count == 0);
        foreach ((string key, string text) in new[] { ("a/b", "7"), ("a~b", "30"), ("0", "0") })
        {
            await Assert.That(TerminalFieldEditor.AddMapEntry(root, key)).IsTrue();
            var leaf = editor.Slots.Single(slot => slot.Location.Segments.SequenceEqual([key]));
            await Assert.That(TerminalFieldEditor.Write(leaf, text)).IsTrue();
        }
        await Assert.That(TerminalFieldEditor.AddMapEntry(root, "a/b")).IsFalse();
        await Assert.That(TerminalFieldEditor.AddMapEntry(root, "extra")).IsFalse();
        string identity = form.GetEditorIdentity(DefinitionPath.FromSegments(["0"]));
        var slash = editor.Slots.Single(slot => slot.Location.Segments.SequenceEqual(["a/b"]));
        await Assert.That(TerminalFieldEditor.Clear(slash)).IsTrue();
        await Assert.That(form.GetEditorIdentity(DefinitionPath.FromSegments(["0"]))).IsEqualTo(identity);
        await Assert.That(form.Snapshot().Values.Keys).IsEquivalentTo(["0", "a~b"]);
        await Assert.That(form.Snapshot().Values["0"].GetInt32()).IsEqualTo(0);
        await Assert.That(form.Snapshot().Values["a~b"].GetInt32()).IsEqualTo(30);
        await Assert.That(form.Fields).IsEmpty();
    }

    [Test]
    public async Task RootContainerDescendantsKeepSurvivingRowIdentityAndLiteralMapKeys()
    {
        Definition definition = DefinitionSourceCodec.ParseJson("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"6b140cf6-bd9c-4fd8-9cee-fc00cc28d1fe","revision":1},
             "project":{"id":"root-container","name":"Root container"},"applicationVersions":["1"],
             "configuration":{"type":"object","x-configurator":{"sensitivity":"public"},
              "additionalProperties":{"type":"object","additionalProperties":false,"properties":{
               "rows":{"type":"array","maxItems":2,"items":{"type":"object","additionalProperties":false,
                "properties":{"options":{"type":"object","maxProperties":2,"additionalProperties":{"type":"integer"}}}}}}}},
             "outputs":{"config.json":{"id":"config","format":"json"}}}
            """u8.ToArray());
        using var form = new DefinitionFormModel(definition.Preparation);
        var editor = new TerminalFieldEditor(form);
        var root = editor.Slots.Single(slot => slot.Location.Segments.Count == 0);
        await Assert.That(TerminalFieldEditor.AddMapEntry(root, "0")).IsTrue();
        var rows = editor.Slots.Single(slot => slot.Location.Segments.SequenceEqual(["0", "rows"]));
        await Assert.That(TerminalFieldEditor.AddItem(rows)).IsTrue();
        await Assert.That(TerminalFieldEditor.AddItem(rows)).IsTrue();
        await Assert.That(TerminalFieldEditor.AddItem(rows)).IsFalse();
        var map = editor.Slots.Single(slot => slot.Location.Segments.SequenceEqual(["0", "rows", "1", "options"]));
        await Assert.That(TerminalFieldEditor.AddMapEntry(map, "a/b")).IsTrue();
        var leaf = editor.Slots.Single(slot => slot.Location.Segments.SequenceEqual(["0", "rows", "1", "options", "a/b"]));
        await Assert.That(TerminalFieldEditor.Write(leaf, "7")).IsTrue();
        string identity = leaf.Identity;
        TerminalFieldEditor.Remove(rows, 0);
        var survivor = editor.Slots.Single(slot => slot.Location.Segments.SequenceEqual(["0", "rows", "0", "options", "a/b"]));
        await Assert.That(leaf.Identity).IsEqualTo(identity);
        await Assert.That(survivor.Identity).IsEqualTo(identity);
        await Assert.That(TerminalFieldEditor.Value(survivor)!.Value.GetInt32()).IsEqualTo(7);
        await Assert.That(form.Snapshot().Values["0"].GetProperty("rows").GetArrayLength()).IsEqualTo(1);
    }

    [Test]
    public async Task RootVariantNestedMapEntriesUseSelectedBranchBounds()
    {
        Definition definition = DefinitionSourceCodec.ParseJson("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"0c9b57a1-aedd-40e8-94e9-058087d7a740","revision":1},
             "project":{"id":"root-variant-map","name":"Root variant map"},"applicationVersions":["1"],
             "configuration":{"type":"object","x-configurator":{"sensitivity":"public"},"oneOf":[
              {"type":"object","maxProperties":2,"required":["kind"],"x-configurator":{"sensitivity":"public"},
               "properties":{"kind":{"type":"string","const":"first","x-configurator":{"sensitivity":"public"}},
                "entries":{"type":"object","maxProperties":1,"additionalProperties":{"type":"integer"}}},
               "additionalProperties":false},
              {"type":"object","maxProperties":2,"required":["kind"],"x-configurator":{"sensitivity":"public"},
               "properties":{"kind":{"type":"string","const":"second","x-configurator":{"sensitivity":"public"}},
                "entries":{"type":"object","maxProperties":1,"additionalProperties":{"type":"integer"}}},
               "additionalProperties":false}]},
             "outputs":{"config.json":{"id":"config","format":"json"}}}
            """u8.ToArray());
        using var form = new DefinitionFormModel(definition.Preparation);
        var editor = new TerminalFieldEditor(form);
        await Assert.That(form.SelectVariant(DefinitionPath.FromSegments([]), 0)).IsTrue();
        var map = editor.Slots.Single(slot => slot.Location.Segments.SequenceEqual(["entries"]));
        await Assert.That(TerminalFieldEditor.AddMapEntry(map, "a/b")).IsTrue();
        var leaf = editor.Slots.Single(slot => slot.Location.Segments.SequenceEqual(["entries", "a/b"]));
        await Assert.That(TerminalFieldEditor.Write(leaf, "7")).IsTrue();
        await Assert.That(TerminalFieldEditor.AddMapEntry(map, "extra")).IsFalse();
        await Assert.That(form.Snapshot().Values["entries"].GetProperty("a/b").GetInt32()).IsEqualTo(7);
        await Assert.That(form.Validate().IsReady).IsTrue();
    }

    private static readonly string[] EqualChoiceLabels = ["Equal", "Equal"];
    private static readonly string[] TranslatedChoiceLabels = ["Translated", "Equal"];
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RootRendererAdmitsLiteralRootWithoutCollectingAnswers(bool variant)
    {
        using JsonDocument original = JsonDocument.Parse(TypedDefinition().CanonicalBytes);
        string schema = variant ? original.RootElement.GetProperty("configuration").GetProperty("properties").GetProperty("provider").GetRawText()
            : """{"type":"object","additionalProperties":{"type":"integer"}}""";
        Definition definition = DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes($$$$"""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"198d708d-caba-4e48-a00d-b06242151620","revision":1},
             "project":{"id":"root-admission","name":"Root admission"},"applicationVersions":["1"],
             "configuration":{{{{schema}}}},"outputs":{"config.json":{"id":"config","format":"json"}}}
            """));
        using var form = new DefinitionFormModel(definition.Preparation);
        var editor = new TerminalFieldEditor(form);
        await Assert.That(editor.Slots[0].Location.Segments).IsEmpty();
        await Assert.That(form.Fields).IsEmpty();
        await Assert.That(form.InputRevision).IsEqualTo(0);
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
    }

    [Test]
    public async Task DocumentAdoptionUpdatesExistingOrdinaryTerminalSlots()
    {
        using var form = new DefinitionFormModel(TypedDefinition().Preparation);
        var editor = new TerminalFieldEditor(form);
        TerminalFieldEditor.Slot slot = editor.Slots.Single(item => item.Location.Segments.SequenceEqual(["choice"]));
        using var document = form.OpenDocument();
        using var parsed = document.Parse(
            """{"answerContractVersion":"0.0.1","values":{"choice":2},"omitted":[]}"""u8.ToArray());
        await Assert.That(parsed.Succeeded).IsTrue();
        await Assert.That(document.Apply(parsed.Candidate!).Succeeded).IsTrue();
        await Assert.That(TerminalFieldEditor.Value(slot)!.Value.GetInt32()).IsEqualTo(2);
        await Assert.That(ReferenceEquals(objA: slot.Input, objB: form.Fields.Single(field => field.Definition.Name == "choice"))).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task NativeButtonsEditTypedMapNullAndBranchesWithoutLocaleAnswerChanges()
    {
        using var form = new DefinitionFormModel(TypedDefinition().Preparation);
        form.SetAllSectionsExpanded(expanded: true);
        using var harness = new ExperienceHarness(form, initialize: true);
        void Click(string key) => harness.Window.SubViews.OfType<global::Terminal.Gui.Views.Button>()
            .Single(button => button.Text == TerminalStrings.Get(key))
            .InvokeCommand(global::Terminal.Gui.Input.Command.Accept);
        Click("Choose");
        Click("Choose");
        await Assert.That(form.Snapshot().Values["choice"].GetInt32()).IsEqualTo(2);
        harness.Window.MoveField(1);
        await Assert.That(harness.Window.MaskedInput.TryReplaceSensitiveInput("literal/key")).IsTrue();
        Click("AddMapEntry");
        harness.Window.PublicInput.Text = "7";
        await Assert.That(harness.Window.CommitField()).IsTrue();
        await Assert.That(form.Snapshot().Values["map"].GetProperty("literal/key").GetInt32()).IsEqualTo(7);
        harness.Window.MoveField(1);
        Click("SetNull");
        await Assert.That(form.Snapshot().Values["nullable"].ValueKind).IsEqualTo(JsonValueKind.Null);
        Click("OmitValue");
        await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/nullable"), out _)).IsFalse();
        Click("ResetValue");
        await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/nullable"), out var reset)).IsTrue();
        await Assert.That(reset.GetInt32()).IsEqualTo(4);
        harness.Window.MoveField(1);
        Click("ChooseVariant");
        await Assert.That(form.Snapshot().Values["provider"].GetProperty("kind").GetString()).IsEqualTo("first");
        Click("ChooseVariant");
        await Assert.That(form.Snapshot().Values["provider"].GetProperty("kind").GetString()).IsEqualTo("second");
        long revision = form.InputRevision;
        harness.Window.SubViews.OfType<global::Terminal.Gui.Views.Button>()
            .Single(button => button.Text.StartsWith(TerminalStrings.Get("Locale") + ":", StringComparison.Ordinal))
            .InvokeCommand(global::Terminal.Gui.Input.Command.Accept);
        await Assert.That(form.Locale).IsEqualTo("ar");
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(harness.Window.StatusText).DoesNotContain("literal/key");
    }

    [Test]
    public async Task TypedMapAndEqualLabelChoicesKeepLiteralKeysAndExactValues()
    {
        using var form = new DefinitionFormModel(TypedDefinition().Preparation);
        form.SetAllSectionsExpanded(expanded: true);
        var editor = new TerminalFieldEditor(form);
        var choice = editor.Slots.Single(slot => slot.Input.Definition.Id == DefinitionFieldId.Parse("choice"));
        await Assert.That(TerminalFieldEditor.Choices(choice)).IsEquivalentTo(EqualChoiceLabels);
        await Assert.That(TerminalFieldEditor.SelectChoice(choice, choice: 1, index: 0)).IsTrue();
        await Assert.That(form.Snapshot().Values["choice"].GetInt32()).IsEqualTo(2);
        var map = editor.Slots.Single(slot => slot.Input.Definition.Id == DefinitionFieldId.Parse("map") && slot.Location.Segments is ["map"]);
        await Assert.That(TerminalFieldEditor.AddMapEntry(map, "literal/key")).IsTrue();
        await Assert.That(TerminalFieldEditor.AddMapEntry(map, "literal/key")).IsFalse();
        var entry = editor.Slots.Single(slot => slot.Location.Segments is ["map", "literal/key"]);
        await Assert.That(TerminalFieldEditor.Write(entry, "7")).IsTrue();
        await Assert.That(form.Snapshot().Values["map"].GetProperty("literal/key").GetInt32()).IsEqualTo(7);
        await Assert.That(TerminalFieldEditor.Write(entry, "-")).IsFalse();
        await Assert.That(form.HasInputErrors).IsTrue();
        await Assert.That(TerminalFieldEditor.Read(entry)).IsEqualTo("-");
        await Assert.That(TerminalFieldEditor.Write(entry, "8")).IsTrue();
        await Assert.That(form.HasInputErrors).IsFalse();
        await Assert.That(TerminalFieldEditor.AddMapEntry(map, "second")).IsTrue();
        await Assert.That(TerminalFieldEditor.AddMapEntry(map, "third")).IsFalse();
        long revision = form.InputRevision;
        form.SelectLocale("ar");
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(TerminalFieldEditor.Choices(choice)).IsEquivalentTo(TranslatedChoiceLabels);
        await Assert.That(TerminalFieldEditor.ChoiceIndex(choice, 0)).IsEqualTo(1);
        await Assert.That(form.Snapshot().Values["map"].GetProperty("literal/key").GetInt32()).IsEqualTo(8);
    }

    [Test]
    public async Task BranchNavigationUsesOnlySelectedChildrenAndNullRemainsPresent()
    {
        using var form = new DefinitionFormModel(TypedDefinition().Preparation);
        form.SetAllSectionsExpanded(expanded: true);
        var editor = new TerminalFieldEditor(form);
        form.SelectVariant(["provider"], 0);
        var count = editor.Slots.Single(slot => slot.Location.Segments is ["provider", "count"]);
        await Assert.That(TerminalFieldEditor.Write(count, "3")).IsTrue();
        form.SelectVariant(["provider"], 0);
        await Assert.That(form.Snapshot().Values["provider"].GetProperty("count").GetInt32()).IsEqualTo(3);
        form.SelectVariant(["provider"], 1);
        await Assert.That(TerminalFieldEditor.Write(count, "9")).IsFalse();
        await Assert.That(form.Snapshot().Values["provider"].TryGetProperty("count", out _)).IsFalse();
        await Assert.That(editor.Slots.Any(slot => slot.Location.Segments is ["provider", "count"])).IsFalse();
        await Assert.That(editor.Slots.Any(slot => slot.Location.Segments is ["provider", "other"])).IsTrue();
        form.SetNull(["nullable"]);
        var nullable = editor.Slots.Single(slot => slot.Input.Definition.Id == DefinitionFieldId.Parse("nullable"));
        await Assert.That(form.Snapshot().Values["nullable"].ValueKind).IsEqualTo(JsonValueKind.Null);
        TerminalFieldEditor.Clear(nullable);
        await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/nullable"), out _)).IsFalse();
        form.ResetValue(["nullable"]);
        await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/nullable"), out var initialized)).IsTrue();
        await Assert.That(initialized.GetInt32()).IsEqualTo(4);
    }

    private static Definition TypedDefinition() => DefinitionSourceCodec.ParseJson("""
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"69cdb122-41d2-4fab-9b82-7929a889c726","revision":2},
         "project":{"id":"typed-terminal","name":"Typed Terminal"},"applicationVersions":["1"],
         "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
           "choice":{"type":"integer","enum":[1,2],"x-configurator":{"sensitivity":"public","detail":"basic",
             "choices":[{"value":1,"label":"Equal"},{"value":2,"label":"Equal"}]}},
           "map":{"type":"object","maxProperties":2,"x-configurator":{"sensitivity":"public"},
             "additionalProperties":{"type":"integer","x-configurator":{"sensitivity":"public"}}},
           "nullable":{"type":["integer","null"],"x-configurator":{"sensitivity":"public","detail":"basic","initialValue":4}},
           "provider":{"type":"object","x-configurator":{"sensitivity":"public"},"oneOf":[
             {"type":"object","additionalProperties":false,"required":["kind"],"x-configurator":{"sensitivity":"public"},"properties":{
               "kind":{"type":"string","const":"first","x-configurator":{"sensitivity":"public"}},
               "count":{"type":"integer","x-configurator":{"sensitivity":"public"}}}},
             {"type":"object","additionalProperties":false,"required":["kind"],"x-configurator":{"sensitivity":"public"},"properties":{
               "kind":{"type":"string","const":"second","x-configurator":{"sensitivity":"public"}},
               "other":{"type":"string","x-configurator":{"sensitivity":"public"}}}}]}}},
         "localization":{"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{
           "/configuration/properties/choice/x-configurator/choices/0/label":"Translated"}}}},
         "outputs":{"config.json":{"format":"json"}}}
        """u8.ToArray());
}
