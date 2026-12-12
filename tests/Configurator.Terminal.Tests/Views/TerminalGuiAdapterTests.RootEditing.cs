namespace Configurator.Terminal.Tests;

using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal;
using global::Terminal.Gui.Input;
using global::Terminal.Gui.Views;

internal sealed partial class TerminalGuiAdapterTests
{
    [Test]
    [NotInParallel]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task RootSecretGenerationUsesLiteralDynamicKeyAndStaysMasked(string locale)
    {
        var source = EditingSource("");
        source.Remove("presentation");
        source["configuration"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"type":"object","x-configurator":{"sensitivity":"public"},"additionalProperties":{
             "type":"string","x-configurator":{"sensitivity":"secret","secret":{
              "kind":"password","acquisition":"local","generation":{"length":32}}}}}
            """);
        source["localization"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}}
            """);
        using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(
            System.Text.Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        form.SelectLocale(locale);
        using var harness = new Harness(initialize: true, manualDispatch: true, form: form);
        await Assert.That(harness.Window.MaskedInput.TryReplaceSensitiveInput("literal/key")).IsTrue();
        harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get(key: "AddMapEntry", locale: locale))
            .InvokeCommand(Command.Accept);
        harness.DrainCallbacks();
        Button generate = harness.Window.SubViews.OfType<Button>()
            .Single(button => button.Text == TerminalStrings.Get(key: "GenerateSecret", locale: locale));
        await Assert.That(generate.Enabled).IsTrue();
        generate.InvokeCommand(Command.Accept);
        await harness.Window.SecretCompletion.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        harness.DrainCallbacks();
        string generated = form.Snapshot().Values["literal/key"].GetString()!;
        await Assert.That(generated.Length).IsEqualTo(32);
        await Assert.That(harness.Window.MaskedInput.Visible).IsTrue();
        await Assert.That(harness.Window.PublicInput.Text.Contains(generated, StringComparison.Ordinal)).IsFalse();
        await Assert.That(harness.Window.StatusText.Contains(generated, StringComparison.Ordinal)).IsFalse();
        await Assert.That(form.Fields).IsEmpty();
    }

    [Test]
    [NotInParallel]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task RootRecursiveActionsPreserveNullOmissionResetAndSuggestion(string locale)
    {
        var source = EditingSource("");
        source["configuration"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"type":"object","x-configurator":{"sensitivity":"public"},"oneOf":[
             {"type":"object","additionalProperties":false,"required":["mode"],"x-configurator":{"sensitivity":"public"},
              "properties":{"mode":{"type":"string","const":"disk","x-configurator":{"sensitivity":"public"}},
               "batch":{"type":["integer","null"],"x-configurator":{"sensitivity":"public","initialValue":2,"suggestedValue":3}}}},
             {"type":"object","additionalProperties":false,"required":["mode"],"x-configurator":{"sensitivity":"public"},
              "properties":{"mode":{"type":"string","const":"queue","x-configurator":{"sensitivity":"public"}}}}]}
            """);
        source.Remove("presentation");
        source["localization"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}}
            """);
        using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(
            System.Text.Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        form.SelectLocale(locale);
        form.SetAllSectionsExpanded(expanded: true);
        using var harness = new Harness(initialize: true, form: form);
        void Click(string key) => harness.Window.SubViews.OfType<Button>()
            .Single(button => button.Text == TerminalStrings.Get(key: key, locale: locale)).InvokeCommand(Command.Accept);
        Click("ChooseVariant");
        for (int step = 0; step < 3 && !(harness.Window.PublicInput.Visible && harness.Window.PublicInput.Text == "2"); step++)
            harness.Window.MoveField(1);
        await Assert.That(harness.Window.PublicInput.Text).IsEqualTo("2");
        Click("ApplySuggestion");
        await Assert.That(form.Snapshot().Values["batch"].GetInt32()).IsEqualTo(3);
        Click("SetNull");
        await Assert.That(form.Snapshot().Values["batch"].ValueKind).IsEqualTo(System.Text.Json.JsonValueKind.Null);
        Click("OmitValue");
        await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/batch"), out _)).IsFalse();
        Click("ResetValue");
        await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/batch"), out var initialized)).IsTrue();
        await Assert.That(initialized.GetInt32()).IsEqualTo(2);
        await Assert.That(harness.Window.PublicInput.Visible).IsTrue();
    }

    [Test]
    [NotInParallel]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task RootProtectedContainersMaskOrdinaryChildrenAndKeepKeyboardNavigationOutOfBuffers(string locale)
    {
        var source = EditingSource("");
        source.Remove("presentation");
        source["configuration"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"type":"object","x-configurator":{"sensitivity":"public"},"additionalProperties":{
             "type":"object","x-configurator":{"sensitivity":"secret"},"additionalProperties":false,
             "properties":{"child":{"type":"string","x-configurator":{"sensitivity":"public"}}}}}
            """);
        source["localization"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}}
            """);
        using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(
            System.Text.Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        form.SelectLocale(locale);
        form.SetAllSectionsExpanded(expanded: true);
        using var harness = new Harness(initialize: true, form: form);
        await Assert.That(harness.Window.MaskedInput.TryReplaceSensitiveInput("private/key")).IsTrue();
        harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get(key: "AddMapEntry", locale: locale))
            .InvokeCommand(Command.Accept);
        harness.Window.MoveField(1);
        await Assert.That(harness.Window.MaskedInput.Visible).IsTrue();
        await Assert.That(harness.Window.PublicInput.Visible).IsFalse();
        await Assert.That(harness.Window.MaskedInput.TryReplaceSensitiveInput("synthetic-protected-child")).IsTrue();
        await Assert.That(harness.Window.CommitField()).IsTrue();
        await Assert.That(form.Snapshot().Values["private/key"].GetProperty("child").GetString()).IsEqualTo("synthetic-protected-child");
        harness.Window.MaskedInput.NewKeyDownEvent(Key.Tab);
        await Assert.That(harness.Window.CommitField()).IsTrue();
        await Assert.That(form.Snapshot().Values["private/key"].GetProperty("child").GetString()).IsEqualTo("synthetic-protected-child");
        await Assert.That(harness.Window.StatusText).DoesNotContain("synthetic-protected-child");
        await Assert.That(harness.Window.SubViews.OfType<Label>().Any(label =>
            label.Text.Contains("private/key", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    [NotInParallel]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task RootVariantSwitchRetiresOldBranchAndReachesCorrection(string locale)
    {
        var source = EditingSource("");
        source["configuration"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"type":"object","x-configurator":{"sensitivity":"public"},"oneOf":[
             {"type":"object","additionalProperties":false,"required":["mode","directory"],"x-configurator":{"sensitivity":"public"},
              "properties":{"mode":{"type":"string","const":"disk","x-configurator":{"sensitivity":"public"}},
               "directory":{"type":"string","minLength":1,"x-configurator":{"sensitivity":"public"}}}},
             {"type":"object","additionalProperties":false,"required":["mode","endpoint","token"],"x-configurator":{"sensitivity":"public"},
              "properties":{"mode":{"type":"string","const":"queue","x-configurator":{"sensitivity":"public"}},
               "endpoint":{"title":"Endpoint","type":"string","minLength":1,"x-configurator":{"sensitivity":"public"}},
               "token":{"title":"Token","type":"string","minLength":1,"writeOnly":true,"x-configurator":{"sensitivity":"secret"}}}}]}
            """);
        source.Remove("presentation");
        source["localization"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}}
            """);
        using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(
            System.Text.Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        form.SelectLocale(locale);
        form.SetAllSectionsExpanded(expanded: true);
        using var harness = new Harness(initialize: true, form: form);
        void ChooseBranch() => harness.Window.SubViews.OfType<Button>()
            .Single(button => button.Text == TerminalStrings.Get(key: "ChooseVariant", locale: locale))
            .InvokeCommand(Command.Accept);
        ChooseBranch();
        harness.Window.FocusNextCorrection();
        await Assert.That(harness.Window.PublicInput.Visible).IsTrue();
        await Assert.That(harness.Window.MaskedInput.Visible).IsFalse();
        harness.Window.PublicInput.Text = "spool";
        await Assert.That(harness.Window.CommitField()).IsTrue();
        await Assert.That(form.Snapshot().Values["directory"].GetString()).IsEqualTo("spool");
        bool AtBranch() => harness.Window.SubViews.OfType<Button>().Any(button =>
            button.Visible && button.Text == TerminalStrings.Get(key: "ChooseVariant", locale: locale));
        for (int step = 0; step < 4 && !AtBranch(); step++) harness.Window.MoveField(1);
        await Assert.That(AtBranch()).IsTrue();
        ChooseBranch();
        await Assert.That(form.Snapshot().Values.ContainsKey("directory")).IsFalse();
        bool FocusCorrection(string title)
        {
            for (int step = 0; step < 2; step++)
            {
                harness.Window.FocusNextCorrection();
                if (harness.Window.SubViews.OfType<Label>().Any(label =>
                    label.Text.Contains($" {title} (", StringComparison.Ordinal))) return true;
            }
            return false;
        }
        await Assert.That(FocusCorrection("Endpoint")).IsTrue();
        await Assert.That(harness.Window.PublicInput.Visible).IsTrue();
        await Assert.That(harness.Window.MaskedInput.Visible).IsFalse();
        harness.Window.PublicInput.Text = "queue.example.invalid";
        await Assert.That(harness.Window.CommitField()).IsTrue();
        await Assert.That(FocusCorrection("Token")).IsTrue();
        await Assert.That(harness.Window.MaskedInput.Visible).IsTrue();
        await Assert.That(harness.Window.MaskedInput.TryReplaceSensitiveInput("synthetic-root-token")).IsTrue();
        await Assert.That(harness.Window.CommitField()).IsTrue();
        await Assert.That(form.Snapshot().Values["token"].GetString()).IsEqualTo("synthetic-root-token");
        await Assert.That(form.Snapshot().Values["mode"].GetString()).IsEqualTo("queue");
        await Assert.That(form.Validate().IsReady).IsTrue();
        await Assert.That(harness.Window.PublicInput.Text).DoesNotContain("synthetic-root-token");
        await Assert.That(harness.Window.StatusText).DoesNotContain("synthetic-root-token");
        await Assert.That(harness.Window.SubViews.OfType<Label>().Any(label =>
            label.Text.Contains("synthetic-root-token", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task ReadonlyNullableFieldHidesSharedNullResetAndSuggestionActions()
    {
        using var harness = new Harness(initialize: true, form: new DefinitionFormModel(EditingDefinition("""
            "value":{"title":"Fixed","type":["integer","null"],"readOnly":true,
              "x-configurator":{"sensitivity":"public","detail":"basic","initialValue":4,"suggestedValue":7}}
            """).Preparation));
        foreach (string key in new[] { "SetNull", "ResetValue", "ApplySuggestion" })
            await Assert.That(harness.Window.SubViews.OfType<Button>()
                .Single(button => button.Text == TerminalStrings.Get(key)).Visible).IsFalse();
    }

    [Test]
    public async Task ObjectListAdapterExpandsTypedLeavesAndRemovesWholeRows()
    {
        using var form = new DefinitionFormModel(ObjectListDefinition().Preparation);
        var editor = new TerminalFieldEditor(form);
        var collection = editor.Slots.Single(slot => slot.IsObjectList);
        await Assert.That(TerminalFieldEditor.AddItem(collection)).IsTrue();
        var name = editor.Slots.Single(slot => slot.Title == "Row name");
        var password = editor.Slots.Single(slot => slot.Title == "Row password");
        await Assert.That(TerminalFieldEditor.Write(name, "first")).IsTrue();
        await Assert.That(TerminalFieldEditor.Write(password, "synthetic-secret")).IsTrue();
        await Assert.That(password.RequiresMasking).IsTrue();
        await Assert.That(TerminalFieldEditor.AddItem(collection)).IsTrue();
        var secondName = editor.Slots.Single(slot => slot.Title == "Row name" && slot.Location.Segments is ["rows", "1", "name"]);
        await Assert.That(TerminalFieldEditor.Write(secondName, "second")).IsTrue();
        await Assert.That(TerminalFieldEditor.AddItem(collection)).IsFalse();
        var aliases = editor.Slots.Single(slot => slot.Title == "Aliases" && slot.Location.Segments is ["rows", "0", "aliases"]);
        await Assert.That(TerminalFieldEditor.Write(aliases, "alpha", 0)).IsTrue();
        await Assert.That(TerminalFieldEditor.Write(aliases, "beta", 1)).IsTrue();
        TerminalFieldEditor.Remove(aliases, 0);
        await Assert.That(TerminalFieldEditor.Read(aliases)).IsEqualTo("beta");
        var localizations = editor.Slots.Single(slot => slot.Title == "Localizations" && slot.Location.Segments is ["rows", "0", "localizations"]);
        await Assert.That(TerminalFieldEditor.AddItem(localizations)).IsTrue();
        var locale = editor.Slots.Single(slot => slot.Title == "Locale");
        await Assert.That(TerminalFieldEditor.Write(locale, "en")).IsTrue();
        await Assert.That(TerminalFieldEditor.AddItem(localizations)).IsTrue();
        var secondLocale = editor.Slots.Single(slot => slot.Title == "Locale" &&
            slot.Location.Segments is ["rows", "0", "localizations", "1", "locale"]);
        await Assert.That(TerminalFieldEditor.Write(secondLocale, "ar")).IsTrue();
        TerminalFieldEditor.Remove(localizations, 0);
        await Assert.That(form.Snapshot().Values["rows"][0].GetProperty("localizations")[0].GetProperty("locale").GetString()).IsEqualTo("ar");
        await Assert.That(form.Snapshot().Values["rows"][0].GetProperty("name").GetString()).IsEqualTo("first");
        await Assert.That(form.Snapshot().Values["rows"][1].GetProperty("name").GetString()).IsEqualTo("second");
        TerminalFieldEditor.Remove(collection, 0);
        var rows = form.Snapshot().Values["rows"];
        await Assert.That(rows.GetArrayLength()).IsEqualTo(1);
        await Assert.That(rows[0].GetProperty("name").GetString()).IsEqualTo("second");
        await Assert.That(rows[0].TryGetProperty("settings", out _)).IsFalse();
        // Appending each scalar alias supplies a row and then records its edit.
        await Assert.That(form.InputRevision).IsEqualTo(16);
    }

    [Test]
    [NotInParallel]
    public async Task NativeObjectRowButtonsAddFocusEditAndRemoveUsingTheSharedForm()
    {
        using var harness = new Harness(initialize: true, form: new DefinitionFormModel(ObjectListDefinition().Preparation));
        var add = harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get("AddItem"));
        var remove = harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get("RemoveItem"));
        await Assert.That(add.Visible).IsTrue();
        await Assert.That(harness.Window.PublicInput.Visible).IsFalse();
        await Assert.That(add.InvokeCommand(Command.Accept)).IsTrue();
        // Exact property names are visited in canonical order: aliases, localizations, name, password, settings.
        harness.Window.MoveField(2);
        await Assert.That(harness.Window.MaskedInput.Visible).IsTrue();
        await Assert.That(harness.Window.MaskedInput.HasFocus).IsTrue();
        await Assert.That(harness.Window.MaskedInput.TryReplaceSensitiveInput("first")).IsTrue();
        await Assert.That(harness.Window.CommitField()).IsTrue();
        harness.Window.MoveField(-4);
        await Assert.That(add.InvokeCommand(Command.Accept)).IsTrue();
        harness.Window.MoveField(2);
        await Assert.That(harness.Window.MaskedInput.TryReplaceSensitiveInput("second")).IsTrue();
        await Assert.That(harness.Window.CommitField()).IsTrue();
        // Pass the second row's password and settings to return to the outer collection.
        for (int navigation = 0; navigation < 3; navigation++) harness.Window.MoveField(1);
        await Assert.That(add.Visible).IsTrue();
        await Assert.That(remove.InvokeCommand(Command.Accept)).IsTrue();
        await Assert.That(harness.Form.Snapshot().Values["rows"].GetArrayLength()).IsEqualTo(2);
        await Assert.That(harness.Window.StatusText).DoesNotContain("first");
        await Assert.That(remove.InvokeCommand(Command.Accept)).IsTrue();
        await Assert.That(add.HasFocus).IsTrue();
        var rows = harness.Form.Snapshot().Values["rows"];
        await Assert.That(rows.GetArrayLength()).IsEqualTo(1);
        await Assert.That(rows[0].GetProperty("name").GetString()).IsEqualTo("second");
        await Assert.That(harness.Secret.Count).IsEqualTo(0);
    }

    private static Definition ObjectListDefinition()
    {
        var source = EditingSource("""
            "rows":{"title":"Rows","type":"array","maxItems":2,
              "x-configurator":{"sensitivity":"public","detail":"basic"},
              "items":{"type":"object","additionalProperties":false,"required":["name","settings","aliases","localizations"],
                "x-configurator":{"sensitivity":"sensitive"},"properties":{
                  "name":{"title":"Row name","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}},
                  "password":{"title":"Row password","type":"string","x-configurator":{"sensitivity":"secret","detail":"basic"}},
                  "settings":{"title":"Settings","type":"object","additionalProperties":false,"properties":{},
                    "x-configurator":{"sensitivity":"public","detail":"basic"}},
                  "aliases":{"title":"Aliases","type":"array","items":{"type":"string","x-configurator":{"sensitivity":"public"}},
                    "x-configurator":{"sensitivity":"public","detail":"basic"}},
                  "localizations":{"title":"Localizations","type":"array","x-configurator":{"sensitivity":"public","detail":"basic"},
                    "items":{"type":"object","additionalProperties":false,"required":["locale"],"x-configurator":{"sensitivity":"public"},"properties":{
                      "locale":{"title":"Locale","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}}}}}}}
            """);
        source["outputs"]!["config.json"]!["projection"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"op":"object","members":{"rows":{"op":"copy","reference":{"scope":"root","path":"/rows"}}}}
            """);
        return DefinitionSourceCodec.ParseJson(System.Text.Encoding.UTF8.GetBytes(source.ToJsonString()));
    }
}
