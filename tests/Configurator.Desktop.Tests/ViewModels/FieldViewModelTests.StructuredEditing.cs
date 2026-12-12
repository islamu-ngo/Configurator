namespace Configurator.Desktop.Tests.ViewModels;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Presentation;

internal sealed partial class FieldViewModelTests
{
    [Test]
    public async Task ImportedSiblingsAndRetainedDraftSurviveAnUnrelatedImportAndPathEdit()
    {
        var source = JsonNode.Parse(DesktopApplicationTests.Definition())!.AsObject();
        source.Remove("presentation");
        source["configuration"] = JsonNode.Parse("""
            {"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
              "settings.part":{"title":"Settings","type":"object","additionalProperties":false,
                "x-configurator":{"sensitivity":"public","detail":"basic"},"properties":{
                  "count.part":{"title":"Count","type":"integer","x-configurator":{"sensitivity":"public","detail":"basic"}},
                  "note.part":{"title":"Note","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}}},
              "other.part":{"title":"Other","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}}}
            """);
        source["requiredCapabilities"] = JsonNode.Parse("""
            ["projection.copy","projection.object","schema.integer","schema.object","schema.string"]
            """);
        source["artifacts"] = JsonNode.Parse("""
            [{"id":"config","format":"json","fileName":"config.json","targetUpdateMode":"create","restartRequirement":"process",
              "projection":{"op":"object","members":{
                "settings":{"op":"copy","reference":{"scope":"root","path":"/settings.part"}},
                "other":{"op":"copy","reference":{"scope":"root","path":"/other.part"}}}}}]
            """);
        using var form = new DefinitionFormModel(DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        var settings = (ObjectFieldViewModel)fields.Single(field => field.Id == "settings.part");
        var count = settings.Children[0];
        var note = settings.Children[1];
        var imported = await form.ImportAsync("config", _ => Task.FromResult<ReadOnlyMemory<byte>>(
            """{"settings":{"count.part":2,"note.part":"imported"}}"""u8.ToArray())).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(imported.Succeeded).IsTrue();
        count.Text = "unfinished-number";
        imported = await form.ImportAsync("config", _ => Task.FromResult<ReadOnlyMemory<byte>>(
            """{"other":"unrelated"}"""u8.ToArray())).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(imported.Succeeded).IsTrue();
        await Assert.That(ReferenceEquals(objA: settings.Children[0], objB: count)).IsTrue();
        await Assert.That(count.Text).IsEqualTo("unfinished-number");
        note.Text = "changed";
        await Assert.That(form.ReadDraftText(["settings.part", "count.part"])).IsEqualTo("unfinished-number");
        await Assert.That(form.AnswerOrigin(["settings.part", "count.part"])).IsEqualTo(DefinitionAnswerOrigin.Imported);
        await Assert.That(form.AnswerOrigin(["settings.part", "note.part"])).IsEqualTo(DefinitionAnswerOrigin.Explicit);
        await Assert.That(form.AnswerOrigin(["other.part"])).IsEqualTo(DefinitionAnswerOrigin.Imported);
        await Assert.That(form.Snapshot().Values["settings.part"].GetRawText())
            .IsEqualTo("""{"count.part":2,"note.part":"changed"}""");
    }

    [Test]
    public async Task InvalidNestedDraftDoesNotPoisonHealthySiblingOrAcceptedSnapshot()
    {
        using var form = Form("""
            {"settings.part":{"title":"Settings","type":"object","additionalProperties":false,
             "x-configurator":{"sensitivity":"public","detail":"basic","initialValue":{"count.part":2,"note.part":"healthy"}},
             "properties":{
               "count.part":{"title":"Count","type":"integer","x-configurator":{"sensitivity":"public","detail":"basic"}},
               "note.part":{"title":"Note","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}}}}
            """, ["projection.literal", "schema.integer", "schema.object", "schema.string", "values.initial"]);
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            var settings = (ObjectFieldViewModel)fields.Single();
            var count = settings.Children[0];
            var note = settings.Children[1];
            count.Text = "unfinished-number";
            await Assert.That(count.HasError).IsTrue();
            await Assert.That(note.HasError).IsFalse();
            await Assert.That(form.ReadDraftText(["settings.part", "count.part"])).IsEqualTo("unfinished-number");
            await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/settings.part"), out var initialized)).IsTrue();
            await Assert.That(initialized.GetRawText())
                .IsEqualTo("""{"count.part":2,"note.part":"healthy"}""");
            await Assert.That(form.Snapshot().Values.ContainsKey("settings.part")).IsFalse();
            note.Text = "changed";
            await Assert.That(count.Text).IsEqualTo("unfinished-number");
            await Assert.That(form.HasInputErrors).IsTrue();
            await Assert.That(form.Snapshot().Values["settings.part"].GetRawText())
                .IsEqualTo("""{"count.part":2,"note.part":"changed"}""");
            await Assert.That(form.AnswerOrigin(["settings.part", "count.part"])).IsEqualTo(DefinitionAnswerOrigin.Defaulted);
            await Assert.That(form.AnswerOrigin(["settings.part", "note.part"])).IsEqualTo(DefinitionAnswerOrigin.Explicit);
            count.Text = "3";
            await Assert.That(form.HasInputErrors).IsFalse();
            await Assert.That(note.HasError).IsFalse();
        }
        finally { Dispose(fields); }
    }

    [Test]
    public async Task SharedRowRemovalKeepsSurvivorEditorDraftIdentityAndOrigins()
    {
        using var form = Form("""
            {"rows.part":{"title":"Rows","type":"array",
             "x-configurator":{"sensitivity":"public","detail":"basic",
               "initialValue":[{"count.part":1,"note.part":"first"},{"count.part":2,"note.part":"second"}]},
             "items":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
               "count.part":{"title":"Count","type":"integer","x-configurator":{"sensitivity":"public","detail":"basic"}},
               "note.part":{"title":"Note","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}}}}}
            """, ["projection.literal", "schema.array", "schema.integer", "schema.object", "schema.string", "values.initial"]);
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            var list = (ListFieldViewModel)fields.Single();
            var survivor = (ObjectFieldViewModel)list.Items[1];
            var count = survivor.Children[0];
            string identity = form.GetEditorIdentity(["rows.part", "1"]);
            count.Text = "unfinished-number";
            await Assert.That(form.RemoveListItem(["rows.part"], 0)).IsTrue();
            await Assert.That(ReferenceEquals(objA: list.Items.Single(), objB: survivor)).IsTrue();
            await Assert.That(form.GetEditorIdentity(["rows.part", "0"])).IsEqualTo(identity);
            await Assert.That(count.Text).IsEqualTo("unfinished-number");
            survivor.Children[1].Text = "changed";
            await Assert.That(form.ReadDraftText(["rows.part", "0", "count.part"])).IsEqualTo("unfinished-number");
            await Assert.That(form.AnswerOrigin(["rows.part", "0", "count.part"])).IsEqualTo(DefinitionAnswerOrigin.Defaulted);
            await Assert.That(form.AnswerOrigin(["rows.part", "0", "note.part"])).IsEqualTo(DefinitionAnswerOrigin.Explicit);
            await Assert.That(form.Snapshot().Values["rows.part"].GetRawText())
                .IsEqualTo("""[{"count.part":2,"note.part":"changed"}]""");
        }
        finally { Dispose(fields); }
    }

    [Test]
    public async Task SharedContainerPresenceRefreshDoesNotSupplyUntouchedSiblings()
    {
        using var form = Form("""
            {"settings":{"title":"Settings","type":"object","additionalProperties":false,
             "x-configurator":{"sensitivity":"public","detail":"basic"},"properties":{
               "empty.object":{"title":"Empty object","type":"object","additionalProperties":false,"properties":{},
                 "x-configurator":{"sensitivity":"public","detail":"basic"}},
               "empty.list":{"title":"Empty list","type":"array","items":{"type":"string","x-configurator":{"sensitivity":"public"}},
                 "maxItems":0,"x-configurator":{"sensitivity":"public","detail":"basic"}}}}}
            """, ["projection.literal", "schema.array", "schema.bounds", "schema.object", "schema.string"]);
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            var settings = (ObjectFieldViewModel)fields.Single();
            long revision = form.InputRevision;
            form.SetAllSectionsExpanded(expanded: true);
            // Reset is a deliberate intent, but does not materialize an untouched container.
            settings.Children[0].ResetCommand.Execute(null);
            await Assert.That(form.InputRevision).IsEqualTo(revision + 1);
            await Assert.That(form.Snapshot().Values.ContainsKey("settings")).IsFalse();
            await Assert.That(form.SupplyObject(["settings", "empty.object"])).IsTrue();
            await Assert.That(form.Snapshot().Values["settings"].GetRawText()).IsEqualTo("""{"empty.object":{}}""");
            await Assert.That(form.SupplyList(["settings", "empty.list"])).IsTrue();
            await Assert.That(JsonElement.DeepEquals(element1: form.Snapshot().Values["settings"],
                element2: JsonSerializer.Deserialize<JsonElement>("""{"empty.object":{},"empty.list":[]}"""))).IsTrue();
            settings.Children.Single(child => child.Id == "empty.object").ClearCommand.Execute(null);
            await Assert.That(form.Snapshot().Values["settings"].GetRawText()).IsEqualTo("""{"empty.list":[]}""");
            settings.ClearCommand.Execute(null);
            await Assert.That(form.Snapshot().Values.ContainsKey("settings")).IsFalse();
        }
        finally { Dispose(fields); }
    }

    [Test]
    public async Task LiteralNestedPathsFollowSurvivingListMembershipForCorrections()
    {
        using var form = Form("""
            {"rows.list":{"title":"Rows","type":"array","x-configurator":{"sensitivity":"public","detail":"basic"},
             "items":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
               "value.part":{"title":"Value","type":"string","maxLength":2,
                 "x-configurator":{"sensitivity":"secret","detail":"advanced"}}}}}}
            """, ["projection.literal", "schema.array", "schema.bounds", "schema.object", "schema.string"]);
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            var list = (ListFieldViewModel)fields.Single();
            list.Text = """[{"value.part":"ok"},{"value.part":"ok"}]""";
            var first = (ObjectFieldViewModel)list.Items[0];
            var second = (ObjectFieldViewModel)list.Items[1];
            var firstValue = first.Children.Single();
            var secondValue = second.Children.Single();
            await Assert.That(firstValue.IsVisible).IsFalse();
            await Assert.That(secondValue.IsVisible).IsFalse();
            secondValue.Text = "invalid";
            await Assert.That(firstValue.IsVisible).IsFalse();
            await Assert.That(secondValue.IsVisible).IsTrue();
            list.RemoveItemCommand.Execute(first);
            await Assert.That(ReferenceEquals(objA: list.Items.Single(), objB: second)).IsTrue();
            await Assert.That(secondValue.IsVisible).IsTrue();
            await Assert.That(form.Snapshot().Values["rows.list"].GetArrayLength()).IsEqualTo(1);
            secondValue.Text = "ok";
            // Shared correction promotion stays reachable until deliberate collapse.
            await Assert.That(secondValue.IsVisible).IsTrue();
            long revision = form.InputRevision;
            form.SetAllSectionsExpanded(expanded: true);
            await Assert.That(secondValue.IsVisible).IsTrue();
            form.SetAllSectionsExpanded(expanded: false);
            await Assert.That(secondValue.IsVisible).IsFalse();
            await Assert.That(form.InputRevision).IsEqualTo(revision);
            await Assert.That(ReferenceEquals(objA: second.Children.Single(), objB: secondValue)).IsTrue();
        }
        finally { Dispose(fields); }
    }

    [Test]
    public async Task SensitivityIsInheritedThroughObjectListRows()
    {
        using var form = Form("""
            {"rows":{"title":"Rows","type":"array","x-configurator":{"sensitivity":"secret","detail":"standard"},
             "items":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
               "count":{"title":"Count","type":"integer","x-configurator":{"sensitivity":"public","detail":"standard"}}}}}}
            """, ["projection.literal", "schema.array", "schema.integer", "schema.object"]);
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            var list = (ListFieldViewModel)fields.Single();
            list.AddItemCommand.Execute(null);
            var count = ((ObjectFieldViewModel)list.Items.Single()).Children.Single();
            await Assert.That(count.PasswordChar).IsEqualTo('●');
            count.Text = "42";
            await Assert.That(form.Fields.Single().Text).IsEqualTo("""[{"count":42}]""");
        }
        finally { Dispose(fields); }
    }

    [Test]
    public async Task PublicSiblingsInsideMixedContainerRemainUnmaskedWhileDeclaredSensitiveAncestorMasksDescendants()
    {
        using var form = Form("""
            {"owner":{"title":"Owner","type":"object","additionalProperties":false,
             "x-configurator":{"sensitivity":"public","detail":"standard"},"properties":{
               "name":{"title":"Name","type":"string","x-configurator":{"sensitivity":"sensitive","detail":"standard"}},
               "age":{"title":"Age","type":"integer","x-configurator":{"suggestedValue":7,"sensitivity":"public","detail":"standard"}},
               "mode":{"title":"Mode","type":"string","enum":["first","second"],
                 "x-configurator":{"sensitivity":"public","detail":"standard"}},
               "enabled":{"title":"Enabled","type":"boolean","x-configurator":{"sensitivity":"public","detail":"standard"}},
               "lockedGroup":{"title":"Locked","type":"object","additionalProperties":false,
                 "x-configurator":{"sensitivity":"sensitive","detail":"standard"},"properties":{
                   "publicMode":{"title":"LockedMode","type":"string","enum":["one","two"],
                     "x-configurator":{"sensitivity":"public","detail":"standard"}},
                   "publicFlag":{"title":"LockedFlag","type":"boolean",
                     "x-configurator":{"sensitivity":"public","detail":"standard"}}}}}},
             "variantGroup":{"title":"VariantGroup","type":"object",
               "x-configurator":{"sensitivity":"public","detail":"standard"},"oneOf":[
                 {"title":"PublicBranch","type":"object","additionalProperties":false,"required":["kind"],
                  "x-configurator":{"sensitivity":"public","detail":"standard"},"properties":{
                    "kind":{"type":"string","const":"pub","x-configurator":{"sensitivity":"public","detail":"standard"}},
                    "choice":{"title":"Choice","type":"string","enum":["a","b"],
                      "x-configurator":{"sensitivity":"public","detail":"standard"}}}},
                 {"title":"MixedBranch","type":"object","additionalProperties":false,"required":["kind"],
                  "x-configurator":{"sensitivity":"public","detail":"standard"},"properties":{
                    "kind":{"type":"string","const":"priv","x-configurator":{"sensitivity":"public","detail":"standard"}},
                    "pubNote":{"title":"Note","type":"string","enum":["n1","n2"],
                      "x-configurator":{"sensitivity":"public","detail":"standard"}},
                    "lockedBranch":{"title":"LockedBranch","type":"object","additionalProperties":false,
                      "x-configurator":{"sensitivity":"sensitive","detail":"standard"},"properties":{
                        "choice":{"title":"Choice","type":"string","enum":["x","y"],
                          "x-configurator":{"sensitivity":"public","detail":"standard"}}}}}}]}}
            """, ["projection.literal", "schema.boolean", "schema.const", "schema.enum", "schema.integer", "schema.object", "schema.string", "schema.variant", "values.suggested"]);
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            var owner = (ObjectFieldViewModel)fields.Single(field => field.Id == "owner");
            await Assert.That(owner.RequiresMasking).IsTrue();
            var name = owner.Children.Single(field => field.Id == "name");
            await Assert.That(name.RequiresMasking).IsTrue();
            await Assert.That(name.PasswordChar).IsEqualTo('●');

            var age = owner.Children.Single(field => field.Id == "age");
            await Assert.That(age.RequiresMasking).IsFalse();
            await Assert.That(age.PasswordChar).IsEqualTo('\0');
            await Assert.That(age.ApplySuggestionCommand.CanExecute(null)).IsTrue();

            var mode = (EnumFieldViewModel)owner.Children.Single(field => field.Id == "mode");
            await Assert.That(mode.RequiresMasking).IsFalse();
            await Assert.That(mode.IsPublic).IsTrue();
            await Assert.That(mode.Choices.Count).IsEqualTo(3);
            mode.SelectedIndex = 1;
            await Assert.That(form.Snapshot().Values["owner"].GetProperty("mode").GetString()).IsEqualTo("first");

            var enabled = (BooleanFieldViewModel)owner.Children.Single(field => field.Id == "enabled");
            await Assert.That(enabled.RequiresMasking).IsFalse();
            await Assert.That(enabled.Choices.Count).IsEqualTo(3);

            var locked = (ObjectFieldViewModel)owner.Children.Single(field => field.Id == "lockedGroup");
            await Assert.That(locked.RequiresMasking).IsTrue();
            var lockedMode = (EnumFieldViewModel)locked.Children.Single(field => field.Id == "publicMode");
            await Assert.That(lockedMode.RequiresMasking).IsTrue();
            await Assert.That(lockedMode.IsPublic).IsFalse();
            await Assert.That(lockedMode.Choices.Count).IsEqualTo(0);
            var lockedFlag = (BooleanFieldViewModel)locked.Children.Single(field => field.Id == "publicFlag");
            await Assert.That(lockedFlag.RequiresMasking).IsTrue();
            await Assert.That(lockedFlag.Choices.Count).IsEqualTo(0);

            var variantGroup = (VariantFieldViewModel)fields.Single(field => field.Id == "variantGroup");
            await Assert.That(form.SelectVariant(["variantGroup"], 0)).IsTrue();
            var publicBranchChoice = (EnumFieldViewModel)variantGroup.Children.Single(field => field.Id == "choice");
            await Assert.That(publicBranchChoice.RequiresMasking).IsFalse();
            await Assert.That(publicBranchChoice.Choices.Count).IsEqualTo(3);

            await Assert.That(form.SelectVariant(["variantGroup"], 1)).IsTrue();
            var branchPubNote = (EnumFieldViewModel)variantGroup.Children.Single(field => field.Id == "pubNote");
            await Assert.That(branchPubNote.RequiresMasking).IsFalse();
            await Assert.That(branchPubNote.Choices.Count).IsEqualTo(3);
            var lockedBranch = (ObjectFieldViewModel)variantGroup.Children.Single(field => field.Id == "lockedBranch");
            var sensitiveBranchChoice = (EnumFieldViewModel)lockedBranch.Children.Single(field => field.Id == "choice");
            await Assert.That(sensitiveBranchChoice.RequiresMasking).IsTrue();
            await Assert.That(sensitiveBranchChoice.Choices.Count).IsEqualTo(0);
        }
        finally { Dispose(fields); }
    }

    [Test]
    public async Task StructuredEditingPreservesTypedValuesDefaultsAndOptionalOmission()
    {
        using var form = Form("""
            {"settings":{"title":"Settings","type":"object","additionalProperties":false,"required":["nested"],
             "x-configurator":{"sensitivity":"public","detail":"standard"},"properties":{
               "count":{"title":"Count","type":"integer","x-configurator":{"initialValue":2,"sensitivity":"public","detail":"standard"}},
               "mode":{"title":"Mode","type":"string","enum":["one","two"],"x-configurator":{"sensitivity":"public","detail":"standard"}},
               "note":{"title":"Note","type":"string","x-configurator":{"sensitivity":"public","detail":"standard"}},
               "nested":{"title":"Nested","type":"object","additionalProperties":false,"properties":{},
                 "x-configurator":{"sensitivity":"public","detail":"standard"}}}}}
            """, ["projection.literal", "schema.enum", "schema.integer", "schema.object", "schema.string", "values.initial"]);
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            var obj = (ObjectFieldViewModel)fields.Single();
            await Assert.That(form.Fields.Single().Text).IsEmpty();
            obj.SupplyCommand.Execute(null);
            // Requiredness does not initialize an absent container.
            obj.Children.Single(field => field.Id == "nested").SupplyCommand.Execute(null);
            obj.Children.Single(field => field.Id == "mode").Text = "two";
            using var json = JsonDocument.Parse(form.Fields.Single().Text);
            await Assert.That(json.RootElement.GetProperty("count").GetInt32()).IsEqualTo(2);
            await Assert.That(json.RootElement.GetProperty("mode").GetString()).IsEqualTo("two");
            await Assert.That(json.RootElement.TryGetProperty("note", out _)).IsFalse();
            await Assert.That(json.RootElement.GetProperty("nested").ValueKind).IsEqualTo(JsonValueKind.Object);
            form.Fields.Single().Text = """{"count":8,"note":"imported","nested":{}}""";
            await Assert.That(obj.Children.Single(field => field.Id == "count").Text).IsEqualTo("8");
            await Assert.That(obj.Children.Single(field => field.Id == "note").Text).IsEqualTo("imported");
            obj.Children.Single(field => field.Id == "count").Text = "invalid-number";
            await Assert.That(form.HasInputErrors).IsTrue();
            obj.ClearCommand.Execute(null);
            await Assert.That(form.Fields.Single().Text).IsEmpty();
            await Assert.That(obj.Children.Single(field => field.Id == "note").Text).IsEmpty();
        }
        finally { Dispose(fields); }
    }

    [Test]
    public async Task BoundedRowsPreserveDefaultsAndEmptyJsonValuesOnRemoval()
    {
        using var form = Form("""
            {"rows":{"title":"Rows","type":"array","maxItems":2,"x-configurator":{"sensitivity":"public","detail":"standard"},
             "items":{"type":"object","additionalProperties":false,"required":["aliases"],
               "x-configurator":{"sensitivity":"public"},"properties":{
                 "enabled":{"title":"Enabled","type":"boolean","x-configurator":{"sensitivity":"public","detail":"standard","initialValue":false}},
                 "aliases":{"title":"Aliases","type":"array","items":{"type":"string","x-configurator":{"sensitivity":"public","initialValue":""}},
                   "x-configurator":{"sensitivity":"public","detail":"standard","initialValue":[]}}}}}}
            """, ["projection.literal", "schema.array", "schema.boolean", "schema.bounds", "schema.object", "schema.string", "values.initial"]);
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            var list = (ListFieldViewModel)fields.Single();
            list.AddItemCommand.Execute(null);
            var first = list.Items.Single();
            var aliases = (ListFieldViewModel)((ObjectFieldViewModel)first).Children.Single(field => field.Id == "aliases");
            aliases.AddItemCommand.Execute(null);
            await Assert.That(first.IsListItem).IsTrue();
            await Assert.That(aliases.IsListItem).IsFalse();
            await Assert.That(aliases.IsRequired).IsTrue();
            await Assert.That(aliases.Items.Single().IsListItem).IsTrue();
            await Assert.That(form.Fields.Single().Text).IsEqualTo("""[{"aliases":[""],"enabled":false}]""");
            list.AddItemCommand.Execute(null);
            await Assert.That(list.AddItemCommand.CanExecute(null)).IsFalse();
            list.AddItemCommand.Execute(null);
            await Assert.That(list.Items.Count).IsEqualTo(2);
            int focusBeforeRemoval = list.FocusRequestVersion;
            list.RemoveItemCommand.Execute(first);
            await Assert.That(list.FocusRequestVersion > focusBeforeRemoval).IsTrue();
            first.Text = "ignored";
            await Assert.That(form.Fields.Single().Text).IsEqualTo("""[{"aliases":[],"enabled":false}]""");
            list.RemoveItemCommand.Execute(list.Items.Single());
            await Assert.That(form.Fields.Single().Text).IsEqualTo("[]");
            list.ClearCommand.Execute(null);
            await Assert.That(form.Fields.Single().Text).IsEmpty();
        }
        finally { Dispose(fields); }
    }

    [Test]
    public async Task ListRemovalRespectsDeclaredMinimumAndRejectsForeignRows()
    {
        using var form = Form("""
            {"rows":{"title":"Rows","type":"array","items":{"type":"integer","x-configurator":{"sensitivity":"public","initialValue":0}},
             "minItems":1,"maxItems":2,"x-configurator":{"sensitivity":"public","detail":"standard"}}}
            """, ["projection.literal", "schema.array", "schema.bounds", "schema.integer", "schema.object", "values.initial"]);
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            var list = (ListFieldViewModel)fields.Single();
            list.AddItemCommand.Execute(null);
            var first = list.Items.Single();
            await Assert.That(list.RemoveItemCommand.CanExecute(first)).IsFalse();
            list.RemoveItemCommand.Execute(first);
            await Assert.That(form.Fields.Single().Text).IsEqualTo("[0]");
            list.AddItemCommand.Execute(null);
            await Assert.That(list.RemoveItemCommand.CanExecute(first)).IsTrue();
            list.RemoveItemCommand.Execute(first);
            await Assert.That(list.RemoveItemCommand.CanExecute(first)).IsFalse();
            await Assert.That(list.Items.Count).IsEqualTo(1);
            list.ClearCommand.Execute(null);
            await Assert.That(form.Fields.Single().Text).IsEmpty();
        }
        finally { Dispose(fields); }
    }
}
