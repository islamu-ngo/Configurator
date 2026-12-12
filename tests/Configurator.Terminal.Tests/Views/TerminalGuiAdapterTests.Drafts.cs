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
    public async Task InlineEditsRefreshPresenceWithoutReplacingTheEditor()
    {
        using var harness = new Harness(initialize: true, form: new DefinitionFormModel(EditingDefinition("""
            "value":{"title":"Value","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}
            """).Preparation));
        Label label = harness.Window.SubViews.OfType<Label>()
            .Single(item => item.Text.StartsWith("1/1 Value ", StringComparison.Ordinal));
        var editor = harness.Window.PublicInput;
        await Assert.That(label.Text).Contains(" | " + TerminalStrings.Get("Omitted"));
        editor.Text = "supplied";
        await Assert.That(harness.Form.Snapshot().Values["value"].GetString()).IsEqualTo("supplied");
        await Assert.That(label.Text).DoesNotContain(" | " + TerminalStrings.Get("Omitted"));
        await Assert.That(ReferenceEquals(objA: editor, objB: harness.Window.PublicInput)).IsTrue();
    }

    [Test]
    public async Task ExplicitEmptyEnumChoiceIsNotOmission()
    {
        using var form = new DefinitionFormModel(EditingDefinition("""
            "choice":{"title":"Choice","type":"string","enum":["","other"],"x-configurator":{"sensitivity":"public","detail":"basic"}}
            """).Preparation);
        var slot = new TerminalFieldEditor(form).Slots.Single();
        await Assert.That(TerminalFieldEditor.Write(slot, "")).IsTrue();
        await Assert.That(form.Snapshot().Values["choice"].GetRawText()).IsEqualTo("\"\"");
        await Assert.That(TerminalFieldEditor.Clear(slot)).IsTrue();
        await Assert.That(form.Snapshot().Values.ContainsKey("choice")).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task JumpToScalarListItemFocusesTheRequestedRowWithoutEditingItsSibling()
    {
        using var form = new DefinitionFormModel(EditingDefinition("""
            "items":{"type":"array","items":{"type":"string","x-configurator":{"sensitivity":"public"}},"x-configurator":{"sensitivity":"public","detail":"basic"}},
            "after":{"type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}
            """).Preparation);
        using var items = System.Text.Json.JsonDocument.Parse("""["first","second"]""");
        form.SetValue(["items"], items.RootElement);
        using var harness = new Harness(initialize: true, form: form);
        long before = form.InputRevision;
        harness.Window.FocusSlotPath(DefinitionPath.FromSegments(["after"]));
        harness.Window.FocusSlotPath(DefinitionPath.FromSegments(["items", "1"]));

        await Assert.That(harness.Window.PublicInput.HasFocus).IsTrue();
        await Assert.That(harness.Window.PublicInput.Text).IsEqualTo("second");
        await Assert.That(form.InputRevision).IsEqualTo(before);
        harness.Window.PublicInput.Text = "updated";
        await Assert.That(harness.Window.CommitField()).IsTrue();
        await Assert.That(form.Snapshot().Values["items"].GetRawText()).IsEqualTo("""["first","updated"]""");
    }

    [Test]
    [NotInParallel]
    public async Task DeliberateEmptyRowAndErasedRowAgreeWhileNavigationDoesNotRevise()
    {
        using var harness = new Harness(initialize: true, form: new DefinitionFormModel(EditingDefinition("""
            "items":{"title":"Items","type":"array","items":{"type":"string","x-configurator":{"sensitivity":"public"}},"x-configurator":{"sensitivity":"public","detail":"basic"}},
            "after":{"title":"After","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}
            """).Preparation));
        Button add = harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get("AddItem"));
        add.InvokeCommand(Command.Accept);
        await Assert.That(harness.Form.Snapshot().Values["items"].GetRawText()).IsEqualTo("""[""]""");
        harness.Window.PublicInput.Text = "erase";
        harness.Window.PublicInput.Text = "";
        await Assert.That(harness.Window.CommitField()).IsTrue();
        await Assert.That(harness.Form.Snapshot().Values["items"].GetRawText()).IsEqualTo("""[""]""");
        long before = harness.Form.InputRevision;
        harness.Window.MoveField(1);
        harness.Window.MoveField(-1);
        await Assert.That(harness.Form.InputRevision).IsEqualTo(before);
    }

    [Test]
    [Arguments("boolean")]
    [Arguments("integer")]
    [Arguments("number")]
    public async Task UntouchedTypedAppendCanBeAbandoned(string type)
    {
        using var form = new DefinitionFormModel(EditingDefinition($$$$"""
            "items":{"title":"Items","type":"array","items":{"type":"{{{{type}}}}","x-configurator":{"sensitivity":"public"}},"x-configurator":{"sensitivity":"public","detail":"basic"}}
            """).Preparation);
        var slot = new TerminalFieldEditor(form).Slots.Single();
        await Assert.That(TerminalFieldEditor.Write(slot, string.Empty)).IsTrue();
        await Assert.That(form.Snapshot().Values.ContainsKey("items")).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(0);
    }

    [Test]
    [NotInParallel]
    public async Task ChoiceCyclingStartsFromVisibleDraftAndRetainsRejectedInput()
    {
        using var harness = new Harness(initialize: true, form: new DefinitionFormModel(EditingDefinition("""
            "choice":{"title":"Choice","type":"string","enum":["one","two","three"],"x-configurator":{"sensitivity":"public","detail":"basic"}}
            """).Preparation));
        Button choice = harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get("Choose"));
        harness.Window.PublicInput.Text = "two";
        choice.InvokeCommand(Command.Accept);
        await Assert.That(harness.Window.PublicInput.Text).IsEqualTo("three");
        harness.Window.PublicInput.Text = "invalid-visible-draft";
        choice.InvokeCommand(Command.Accept);
        await Assert.That(harness.Window.PublicInput.Text).IsEqualTo("invalid-visible-draft");
        // V2 retains typed but constraint-invalid values for correction; cycling
        // must not silently replace that explicit input with a declared choice.
        await Assert.That(harness.Form.Snapshot().Values["choice"].GetString()).IsEqualTo("invalid-visible-draft");
        await Assert.That(harness.Form.Validate().IsReady).IsFalse();
    }

    [Test]
    [NotInParallel]
    [Arguments("scalar", false)]
    [Arguments("nested", false)]
    [Arguments("list", false)]
    [Arguments("scalar", true)]
    [Arguments("nested", true)]
    [Arguments("list", true)]
    public async Task DisclosureChangesRestoreExactRejectedDraftWithoutChangingAnswers(string shape, bool masked)
    {
        string accepted = shape switch
        {
            "nested" => """{"leaf":7,"sibling":"kept"}""",
            "list" => "[7,9]",
            _ => "7"
        };
        using var form = new DefinitionFormModel(CorrectionDefinition(shape, masked).Preparation);
        if (masked)
        {
            using var value = System.Text.Json.JsonDocument.Parse(accepted);
            form.SetValue(["value"], value.RootElement);
        }
        DefinitionAnswerOrigin origin = masked ? DefinitionAnswerOrigin.Explicit : DefinitionAnswerOrigin.Defaulted;
        using var harness = new Harness(initialize: true, form: form, manualDispatch: true);
        string[] path = shape switch
        {
            "nested" => ["value", "leaf"],
            "list" => ["value", "1"],
            _ => ["value"]
        };
        if (shape == "nested") harness.Window.MoveField(1);
        if (shape == "list")
            harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get("NextItem"))
                .InvokeCommand(Command.Accept);
        string identity = form.GetEditorIdentity(path);
        string draft = masked ? shape == "list" ? "9x" : "7x" : "  not-an-integer  ";
        if (masked)
        {
            harness.Window.MaskedInput.SetFocus();
            await Assert.That(harness.Window.MaskedInput.NewKeyDownEvent(new Key('x'))).IsTrue();
        }
        else harness.Window.PublicInput.Text = draft;
        await Assert.That(harness.Window.CommitField()).IsFalse();
        long revision = form.InputRevision;
        DefinitionAnswerOrigin rejectedOrigin = form.AnswerOrigin(path);

        foreach (Action change in new Action[]
            { harness.Window.ToggleOptionalEditors, harness.Window.ToggleOptionalEditors, harness.Window.CycleExperience })
        {
            await harness.ChangeView(change).ConfigureAwait(continueOnCapturedContext: true);
            byte[] bytes = masked ? harness.Secret.CopyUtf8Bytes() : [];
            try
            {
                await Assert.That(masked ? System.Text.Encoding.UTF8.GetString(bytes) : harness.Window.PublicInput.Text)
                    .IsEqualTo(draft);
            }
            finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
            if (masked)
            {
                await Assert.That(harness.Window.MaskedInput.Text).DoesNotContain(draft);
                await Assert.That(harness.Window.PublicInput.Text).IsEmpty();
            }
            await Assert.That(harness.Window.CommitField()).IsFalse();
            await Assert.That(form.ReadDraftText(path)).IsEqualTo(draft);
            await Assert.That(form.Snapshot().Values.ContainsKey("value")).IsEqualTo(masked);
            await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/value"), out var effectiveValue)).IsTrue();
            await Assert.That(effectiveValue.GetRawText()).IsEqualTo(accepted);
            await Assert.That(form.Snapshot().Values.ContainsKey("after")).IsFalse();
            await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/after"), out var effectiveAfter)).IsTrue();
            await Assert.That(effectiveAfter.GetString()).IsEqualTo("untouched");
            await Assert.That(form.AnswerOrigin(path)).IsEqualTo(rejectedOrigin);
            await Assert.That(form.AnswerOrigin(["after"])).IsEqualTo(DefinitionAnswerOrigin.Defaulted);
            await Assert.That(form.GetEditorIdentity(path)).IsEqualTo(identity);
            await Assert.That(form.InputRevision).IsEqualTo(revision);
        }

        if (masked) harness.Window.MaskedInput.TryReplaceSensitiveInput("11");
        else harness.Window.PublicInput.Text = "11";
        await Assert.That(harness.Window.CommitField()).IsTrue();
        await Assert.That(form.ReadDraftText(path)).IsNull();
        await Assert.That(form.AnswerOrigin(path)).IsEqualTo(DefinitionAnswerOrigin.Explicit);
        await Assert.That(form.AnswerOrigin(["after"])).IsEqualTo(DefinitionAnswerOrigin.Defaulted);
        await Assert.That(form.GetEditorIdentity(path)).IsEqualTo(identity);
        if (shape == "list")
        {
            await Assert.That(form.Snapshot().Values["value"].GetRawText()).IsEqualTo("[7,11]");
            await Assert.That(form.AnswerOrigin(["value", "0"])).IsEqualTo(origin);
        }
        if (shape == "nested")
        {
            await Assert.That(form.Snapshot().Values["value"].GetRawText()).IsEqualTo("""{"leaf":11,"sibling":"kept"}""");
            await Assert.That(form.AnswerOrigin(["value", "sibling"])).IsEqualTo(origin);
        }
    }

    [Test]
    [NotInParallel]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DisclosureChangesLeaveUntouchedAppendSlotsAbsent(bool existingItem)
    {
        using var form = new DefinitionFormModel(EditingDefinition("""
            "items":{"title":"Items","type":"array","items":{"type":"integer","x-configurator":{"sensitivity":"public"}},"x-configurator":{"sensitivity":"public","detail":"basic"}}
            """).Preparation);
        if (existingItem)
        {
            using var items = System.Text.Json.JsonDocument.Parse("[7]");
            form.SetValue(["items"], items.RootElement);
        }
        using var harness = new Harness(initialize: true, form: form, manualDispatch: true);
        if (existingItem)
            harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get("NextItem"))
                .InvokeCommand(Command.Accept);
        long revision = form.InputRevision;
        await harness.ChangeView(harness.Window.ToggleOptionalEditors).ConfigureAwait(continueOnCapturedContext: true);
        await harness.ChangeView(harness.Window.ToggleOptionalEditors).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(harness.Window.PublicInput.Text).IsEmpty();
        await Assert.That(harness.Window.CommitField()).IsTrue();
        await Assert.That(form.Snapshot().Values.ContainsKey("items")).IsEqualTo(existingItem);
        if (existingItem) await Assert.That(form.Snapshot().Values["items"].GetRawText()).IsEqualTo("[7]");
        await Assert.That(form.ReadDraftText(["items", existingItem ? "1" : "0"])).IsNull();
        await Assert.That(form.EditValue(["items", "40"], "invalid")).IsFalse();
        await Assert.That(form.ReadDraftText(["items", "40"])).IsNull();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
    }

    [Test]
    [NotInParallel]
    public async Task DisclosureChangesCannotRestoreSecretListDraftAfterCustodyRevocation()
    {
        using var form = new DefinitionFormModel(CorrectionDefinition("list", masked: true).Preparation,
            DefinitionSessionPrivacy.BrowserSecretsEnabled);
        using var items = System.Text.Json.JsonDocument.Parse("[7,9]");
        form.SetValue(["value"], items.RootElement);
        using var harness = new Harness(initialize: true, form: form, manualDispatch: true);
        harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get("NextItem"))
            .InvokeCommand(Command.Accept);
        await Assert.That(harness.Window.MaskedInput.TryReplaceSensitiveInput("synthetic-invalid")).IsTrue();
        await Assert.That(harness.Window.CommitField()).IsFalse();
        await Assert.That(form.ReadDraftText(["value", "1"])).IsEqualTo("synthetic-invalid");
        form.SetSecretEntryEnabled(enabled: false);
        await harness.ChangeView(harness.Window.ToggleOptionalEditors).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(harness.Secret.Count).IsEqualTo(0);
        await Assert.That(harness.Window.MaskedInput.Text).IsEmpty();
        await Assert.That(harness.Window.PublicInput.Text).IsEmpty();
        await Assert.That(form.ReadDraftText(["value", "1"])).IsNull();
        await Assert.That(form.Snapshot().Values.ContainsKey("value")).IsFalse();
        form.SetSecretEntryEnabled(enabled: true);
        await harness.ChangeView(harness.Window.CycleExperience).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(harness.Secret.Count).IsEqualTo(0);
        await Assert.That(form.ReadDraftText(["value", "1"])).IsNull();
        await Assert.That(form.Snapshot().Values.ContainsKey("value")).IsFalse();
    }

    private static Definition CorrectionDefinition(string shape, bool masked)
    {
        string field = shape switch
        {
            "nested" => """
                "type":"object","additionalProperties":false,"properties":{
                  "leaf":{"title":"Leaf","type":"integer","x-configurator":{"sensitivity":"public","detail":"basic"}},
                  "sibling":{"title":"Sibling","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}}
                """,
            "list" => "\"type\":\"array\",\"items\":{\"type\":\"integer\",\"x-configurator\":{\"sensitivity\":\"public\"}}",
            _ => "\"type\":\"integer\""
        };
        string initialValue = shape switch
        {
            "nested" => """{"leaf":7,"sibling":"kept"}""",
            "list" => "[7,9]",
            _ => "7"
        };
        var source = EditingSource($$$$"""
            "value":{"title":"Value","x-configurator":{"sensitivity":"{{{{(masked ? "secret" : "public")}}}}","detail":"basic"{{{{(masked ? "" : ",\"initialValue\":" + initialValue)}}}}},{{{{field}}}}},
            "after":{"title":"After","type":"string","x-configurator":{"initialValue":"untouched","sensitivity":"public","detail":"basic"}}
            """);
        source["presentation"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"defaultJourney":"guided","navigation":"sections",
             "sections":[{"id":"settings","title":"Settings","pointers":["/value","/after"]}],
             "journeys":[
              {"id":"guided","title":"Guided","sections":["settings"]},
              {"id":"complete","title":"Complete","sections":["settings"]}]}
            """);
        return DefinitionSourceCodec.ParseJson(System.Text.Encoding.UTF8.GetBytes(source.ToJsonString()));
    }

    [Test]
    [NotInParallel]
    [Arguments(0)]
    [Arguments(1)]
    public async Task FullListNavigationNeverEntersAnUncommittableAppend(int maximum)
    {
        using var form = new DefinitionFormModel(EditingDefinition($$$$"""
            "items":{"title":"Items","type":"array","items":{"type":"integer","x-configurator":{"sensitivity":"public"}},"maxItems":{{{{maximum}}}},"x-configurator":{"sensitivity":"public","detail":"basic"}},
            "after":{"title":"After","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}
            """).Preparation);
        using var items = System.Text.Json.JsonDocument.Parse(maximum == 0 ? "[]" : "[7]");
        form.SetValue(["items"], items.RootElement);
        using var harness = new Harness(initialize: true, form: form);
        Button nextItem = harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get("NextItem"));
        nextItem.InvokeCommand(Command.Accept);
        harness.Window.MoveField(1);
        harness.Window.PublicInput.Text = "reachable";
        await Assert.That(harness.Window.CommitField()).IsTrue();
        await Assert.That(form.Snapshot().Values["after"].GetString()).IsEqualTo("reachable");
    }

    [Test]
    [NotInParallel]
    public async Task ContainerControlsSupplyAndClearEmptyValuesWithoutImplicitPresence()
    {
        using var harness = new Harness(initialize: true, form: new DefinitionFormModel(EditingDefinition(properties: """
            "object":{"title":"Object","type":"object","additionalProperties":false,"properties":{},"x-configurator":{"sensitivity":"public","detail":"basic"}},
            "list":{"title":"List","type":"array","items":{"type":"integer","x-configurator":{"sensitivity":"public"}},"maxItems":0,"x-configurator":{"sensitivity":"public","detail":"basic"}}
            """, @required: """["object","list"]""").Preparation));
        Button supply = harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get("SupplyContainer"));
        Button clear = harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get("OmitValue"));
        await Assert.That(harness.Window.PublicInput.Visible).IsFalse();
        await Assert.That(supply.Visible).IsTrue();
        supply.InvokeCommand(Command.Accept);
        await Assert.That(harness.Form.Snapshot().Values["object"].GetRawText()).IsEqualTo("{}");
        clear.InvokeCommand(Command.Accept);
        await Assert.That(harness.Form.Snapshot().Values.ContainsKey("object")).IsFalse();
        harness.Window.MoveField(1);
        await Assert.That(harness.Window.PublicInput.Visible).IsFalse();
        supply.InvokeCommand(Command.Accept);
        await Assert.That(harness.Form.Snapshot().Values["list"].GetRawText()).IsEqualTo("[]");
        clear.InvokeCommand(Command.Accept);
        await Assert.That(harness.Form.Snapshot().Values.ContainsKey("list")).IsFalse();
    }

    [Test]
    public async Task BrowsingBlankObjectChildPreservesAbsenceAndRevision()
    {
        using var harness = new Harness(form: new DefinitionFormModel(EditingDefinition("""
            "object":{"title":"Object","type":"object","additionalProperties":false,"required":["child"],
              "x-configurator":{"sensitivity":"public","detail":"basic"},"properties":{
                "child":{"title":"Child","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}}},
            "after":{"title":"After","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}
            """).Preparation));
        harness.Window.MoveField(1);
        harness.Window.MoveField(1);
        await Assert.That(harness.Form.Snapshot().Values.ContainsKey("object")).IsFalse();
        await Assert.That(harness.Form.InputRevision).IsEqualTo(0);
    }

    [Test]
    [NotInParallel]
    public async Task SupplyListPreservesRejectedDraftAndCommitsValidVisibleDraft()
    {
        using var form = new DefinitionFormModel(EditingDefinition("""
            "items":{"title":"Items","type":"array","items":{"type":"integer","x-configurator":{"sensitivity":"public"}},"x-configurator":{"sensitivity":"public","detail":"basic"}}
            """).Preparation);
        using var items = System.Text.Json.JsonDocument.Parse("[7]");
        form.SetValue(["items"], items.RootElement);
        using var harness = new Harness(initialize: true, form: form);
        Button supply = harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get("SupplyContainer"));
        harness.Window.PublicInput.Text = "invalid";
        supply.InvokeCommand(Command.Accept);
        await Assert.That(harness.Window.PublicInput.Text).IsEqualTo("invalid");
        await Assert.That(form.Snapshot().Values["items"].GetRawText()).IsEqualTo("[7]");
        harness.Window.PublicInput.Text = "8";
        supply.InvokeCommand(Command.Accept);
        await Assert.That(form.Snapshot().Values["items"].GetRawText()).IsEqualTo("[8]");
        Button remove = harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get("RemoveItem"));
        Button artifact = harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get("Artifact"));
        remove.InvokeCommand(Command.Accept);
        artifact.InvokeCommand(Command.Accept);
        remove.InvokeCommand(Command.Accept);
        await Assert.That(form.Snapshot().Values["items"].GetRawText()).IsEqualTo("[8]");
        remove.InvokeCommand(Command.Accept);
        await Assert.That(form.Snapshot().Values["items"].GetRawText()).IsEqualTo("[]");
    }
}
