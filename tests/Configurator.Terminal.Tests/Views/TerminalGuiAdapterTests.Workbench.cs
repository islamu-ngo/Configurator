namespace Configurator.Terminal.Tests;

using System.Drawing;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal;
using global::Terminal.Gui.Input;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

internal sealed partial class TerminalGuiAdapterTests
{
    [Test]
    public async Task ItemTitlePreservesAnEmptyPropertySegment()
    {
        Definition definition = EditingDefinition("""
            "rows":{"type":"array","x-configurator":{"sensitivity":"public","itemTitlePointer":"//label"},
              "items":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
                "label":{"type":"string","x-configurator":{"sensitivity":"public"}},
                "":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
                  "label":{"type":"string","x-configurator":{"sensitivity":"public"}}}}}}}
            """);
        using var form = new DefinitionFormModel(definition.Preparation);
        using var value = System.Text.Json.JsonDocument.Parse("""[{"label":"sibling","":{"label":"intended"}}]""");
        form.SetValue(["rows"], value.RootElement);

        var row = new TerminalFieldEditor(form).Slots.Single(slot => slot.Location == DefinitionPath.Parse("/rows/0"));
        await Assert.That(row.Title).IsEqualTo("intended");
    }

    [Test]
    [NotInParallel]
    public async Task SectionWithInactiveChildFallsBackToLiteralContainerName()
    {
        var source = EditingSource("""
            "enabled":{"type":"boolean","x-configurator":{"sensitivity":"public"}},
            "delivery/options":{"title":"Delivery options","type":"object","additionalProperties":false,
              "x-configurator":{"sensitivity":"public"},"properties":{
                "target":{"type":"string","x-configurator":{"sensitivity":"public",
                  "applicableWhen":{"op":"equals","reference":{"scope":"root","path":"/enabled"},"value":true}}}}}
            """);
        source["presentation"]!["sections"]![0]!["pointers"] =
            new System.Text.Json.Nodes.JsonArray("/delivery~1options/target");
        using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(
            System.Text.Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        form.SetValue(["enabled"], System.Text.Json.JsonSerializer.SerializeToElement(value: false));
        await Assert.That(form.SupplyObject(DefinitionPath.Parse("/delivery~1options"))).IsTrue();
        using var harness = new Harness(initialize: true, form: form);
        harness.Window.FocusSlotPath(DefinitionPath.Parse("/enabled"));

        harness.Window.JumpToSection("settings");

        await Assert.That(harness.Window.FieldText).Contains("Delivery options");
    }

    [Test]
    [NotInParallel]
    public async Task WorkbenchRendersRichFieldMetadataUnitsDefaultDeprecationAndSupportsCtrlZUndo()
    {
        var source = EditingSource("""
            "timeout":{"title":"Request timeout","description":"HTTP client request deadline","type":"integer","deprecated":true,
              "x-configurator":{"sensitivity":"public","detail":"basic","units":"seconds","defaultText":"30 seconds","deprecationMessage":"Use timeoutV2"}},
            "secretKey":{"title":"Signing key","type":"string","x-configurator":{"sensitivity":"secret","detail":"basic"}}
            """);
        using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(
            System.Text.Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        using var harness = new Harness(initialize: true, form: form);

        string metadata = harness.Window.HelpText;
        await Assert.That(metadata).Contains("HTTP client request deadline");
        await Assert.That(metadata).Contains("seconds");
        await Assert.That(metadata).Contains("30 seconds");
        await Assert.That(metadata).Contains("Use timeoutV2");

        harness.Window.PublicInput.Text = "45";
        await Assert.That(harness.Window.CommitField()).IsTrue();
        await Assert.That(harness.Form.Snapshot().Values["timeout"].GetInt32()).IsEqualTo(45);

        await Assert.That(harness.Window.NewKeyDownEvent(Key.Z.WithCtrl)).IsTrue();
        await Assert.That(harness.Form.Snapshot().Values.ContainsKey("timeout")).IsFalse();
        await Assert.That(harness.Window.PublicInput.Text).IsEqualTo(string.Empty);

        // Clearing private state after an undoable secret edit must clear secret undo leaves too.
        harness.Window.MoveField(1);
        await Assert.That(harness.Window.MaskedInput.TryReplaceSensitiveInput("top-secret-value")).IsTrue();
        await Assert.That(harness.Window.CommitField()).IsTrue();
        harness.Window.ClearPrivateState();
        harness.Window.NewKeyDownEvent(Key.Z.WithCtrl);
        await Assert.That(harness.Form.Snapshot().Values.ContainsKey("secretKey")).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task WorkbenchPublicMapAndObjectListTitlesUseLiteralTrimmedKeysAndItemTitlePointerWhileMaskingPrivateKeys()
    {
        var source = EditingSource("""
            "publicMap":{"title":"Public labels","type":"object","additionalProperties":{"type":"string","x-configurator":{"sensitivity":"public"}},
              "x-configurator":{"sensitivity":"public","detail":"basic"}},
            "routes":{"title":"Routes","type":"array",
              "x-configurator":{"sensitivity":"public","detail":"basic","itemTitlePointer":"/host"},
              "items":{"type":"object","additionalProperties":false,"required":["host"],
                "x-configurator":{"sensitivity":"public"},"properties":{
                  "host":{"title":"Host","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}}}},
            "secretMap":{"title":"Private headers","type":"object","additionalProperties":{"type":"string","x-configurator":{"sensitivity":"secret"}},
              "x-configurator":{"sensitivity":"secret","detail":"basic"}}
            """);
        using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(
            System.Text.Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        form.SetValue(["publicMap"], System.Text.Json.JsonSerializer.SerializeToElement(
            new Dictionary<string, string> { ["  region  "] = "eu-central" }));
        form.SetValue(["routes"], System.Text.Json.JsonSerializer.SerializeToElement(
            new[] { new { host = "api.example.org" } }));
        form.SetValue(["secretMap"], System.Text.Json.JsonSerializer.SerializeToElement(
            new Dictionary<string, string> { ["private-header-key"] = "super-secret" }));

        using var harness = new Harness(initialize: true, form: form);
        string[] publicSlots = Enumerable.Range(start: 0, count: 12)
            .Select(index =>
            {
                string title = harness.Window.FieldText;
                harness.Window.MoveField(1);
                return title;
            }).ToArray();

        await Assert.That(publicSlots.Any(title => title.Contains("region", StringComparison.Ordinal))).IsTrue();
        await Assert.That(publicSlots.Any(title => title.Contains("api.example.org", StringComparison.Ordinal))).IsTrue();
        await Assert.That(publicSlots.Any(title => title.Contains("private-header-key", StringComparison.Ordinal))).IsFalse();
        await Assert.That(publicSlots.Any(title => title.Contains("super-secret", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task WorkbenchRespectsHumanizedAndTechnicalNamingToggle()
    {
        var source = EditingSource("""
            "smtp_host":{"type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}
            """);
        using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(
            System.Text.Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        using var harness = new Harness(initialize: true, form: form);

        await Assert.That(harness.Window.FieldText).Contains("SMTP Host");
        Button naming = harness.Window.SubViews.OfType<Button>()
            .Single(button => button.Text == TerminalStrings.Get("NamingTechnical"));
        await Assert.That(naming.InvokeCommand(Command.Accept)).IsTrue();
        await Assert.That(harness.Form.WorkspaceNamingMode).IsEqualTo(WorkspaceNamingMode.Technical);
        await Assert.That(harness.Window.FieldText).Contains("smtp_host");
    }

    [Test]
    [NotInParallel]
    public async Task WorkbenchUsesMasterDetailAt88ColsFiveShortcutStatusBarAndScrollableTextViewHelp()
    {
        var source = EditingSource("""
            "host":{"title":"Host name","description":"Primary API host address with multi-line guidance that should scroll cleanly without [Help 1/3] button pagination.",
              "type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}},
            "port":{"title":"Port","type":"integer","x-configurator":{"sensitivity":"public","detail":"basic"}}
            """);
        using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(
            System.Text.Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        using var harness = new Harness(initialize: true, form: form);

        await Assert.That(typeof(TerminalWindow).Assembly.GetTypes().Any(t => t.Name == "TerminalShortcutsDialog")).IsTrue();
        await Assert.That(typeof(TerminalWindow).Assembly.GetTypes().Any(t => t.Name is "TerminalCompactTableView" or "TerminalConfigureMode")).IsFalse();

        StatusBar? statusBar = harness.Window.SubViews.OfType<StatusBar>().SingleOrDefault();
        await Assert.That(statusBar).IsNotNull();
        Shortcut[] shortcuts = statusBar!.SubViews.OfType<Shortcut>().ToArray();
        await Assert.That(shortcuts.Length).IsGreaterThanOrEqualTo(4);
        await Assert.That(shortcuts.Length).IsLessThanOrEqualTo(5);
        await Assert.That(shortcuts.All(shortcut => shortcut.BindKeyToApplication && !string.IsNullOrWhiteSpace(shortcut.Title))).IsTrue();

        await Assert.That(harness.Window.SubViews.OfType<Button>()
            .Any(button => button.Text.StartsWith(TerminalStrings.Get("Help"), StringComparison.Ordinal))).IsFalse();

        View? helpPane = harness.Window.SubViews.FirstOrDefault(view =>
            view.ViewportSettings.HasFlag(ViewportSettingsFlags.HasVerticalScrollBar)
            && view.SubViews.OfType<Label>().Any(label => label.Text == harness.Window.HelpText));
        await Assert.That(helpPane).IsNotNull();
        await Assert.That(harness.Window.HelpText).Contains("multi-line guidance");

        harness.Window.Frame = new Rectangle(x: 0, y: 0, width: 88, height: 24);
        harness.Window.ApplyViewportPolicy(new Size(width: 88, height: 24));
        await Assert.That(harness.Window.SectionNavigator.Visible).IsTrue();
        await Assert.That(harness.Window.SectionNavigator.Frame.Width).IsEqualTo(32);

        harness.Window.Frame = new Rectangle(x: 0, y: 0, width: 80, height: 24);
        harness.Window.ApplyViewportPolicy(new Size(width: 80, height: 24));
        await Assert.That(harness.Window.SectionNavigator.Visible).IsFalse();
        await Assert.That(statusBar.Visible).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task ReviewAndImportUsesRelativeStackingWithoutOverlapsAt80x24()
    {
        var source = EditingSource("""
            "host":{"title":"Host","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}
            """);
        using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(
            System.Text.Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        using var harness = new Harness(initialize: true, form: form);

        harness.Window.Frame = new Rectangle(x: 0, y: 0, width: 76, height: 24);
        harness.Window.ApplyViewportPolicy(new Size(width: 76, height: 24));
        harness.Window.SetStage(TerminalWorkbenchStage.ReviewAndImport);
        harness.Window.Layout();

        View[] visible = harness.Window.SubViews.Where(view => view.Visible).ToArray();
        for (int first = 0; first < visible.Length; first++)
        {
            for (int second = first + 1; second < visible.Length; second++)
            {
                Rectangle intersection = Rectangle.Intersect(a: visible[first].Frame, b: visible[second].Frame);
                bool overlaps = intersection.Width > 0 && intersection.Height > 0;
                await Assert.That(overlaps).IsFalse();
            }
        }

        TextField importPath = harness.Window.SubViews.OfType<TextField>()
            .Single(field => field.Visible && !field.ReadOnly && !ReferenceEquals(objA: field, objB: harness.Window.PublicInput));
        Button importButton = harness.Window.SubViews.OfType<Button>()
            .Single(button => button.Text == TerminalStrings.Get("ImportSelected"));
        await Assert.That(importPath.Frame.Bottom).IsLessThanOrEqualTo(importButton.Frame.Top);
        await Assert.That(importButton.Frame.Bottom).IsLessThanOrEqualTo(23);
    }

    [Test]
    [NotInParallel]
    public async Task VimAndShortcutKeysNeverInterceptTypingInTextInputAndNavigateOutOfTextInput()
    {
        var source = EditingSource("""
            "host":{"title":"Host","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}},
            "secretToken":{"title":"Secret token","type":"string","x-configurator":{"sensitivity":"secret","detail":"basic"}}
            """);
        source["presentation"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"defaultJourney":"guided","navigation":"sections",
             "sections":[
              {"id":"one","title":"One","pointers":["/host"]},
              {"id":"two","title":"Two","pointers":["/secretToken"]}
             ],
             "journeys":[{"id":"guided","title":"Guided","sections":["one","two"]}]}
            """);
        using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(
            System.Text.Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        using var harness = new Harness(initialize: true, form: form);

        harness.Window.PublicInput.SetFocus();
        await Assert.That(harness.Window.PublicInput.HasFocus).IsTrue();

        foreach (Key typed in new[] { new Key('j'), new Key('k'), new Key('/'), new Key('?'), new Key('m') })
            harness.Window.NewKeyDownEvent(typed);

        await Assert.That(harness.Window.FieldText).Contains("Host");
        await Assert.That(harness.Window.SectionNavigator.Sections.Single(s => s.SectionId == "one").Coverage)
            .IsNotEqualTo(SectionReviewCoverage.Reviewed);

        harness.Window.PublicInput.Text = "jk/?";
        await Assert.That(harness.Window.PublicInput.Text).IsEqualTo("jk/?");

        harness.Window.SectionNavigator.SetFocus();
        await Assert.That(harness.Window.PublicInput.HasFocus).IsFalse();
        harness.Window.NewKeyDownEvent(new Key('j'));
        await Assert.That(harness.Window.FieldText).Contains("Secret token");

        harness.Window.SectionNavigator.SetFocus();
        harness.Window.NewKeyDownEvent(new Key('k'));
        await Assert.That(harness.Window.FieldText).Contains("Host");

        harness.Window.SectionNavigator.SetFocus();
        harness.Window.NewKeyDownEvent(new Key('m'));
        await Assert.That(harness.Window.SectionNavigator.Sections.Single(s => s.SectionId == "one").Coverage)
            .IsEqualTo(SectionReviewCoverage.Reviewed);
    }

    [Test]
    [NotInParallel]
    public async Task SelectingSectionRecordsOpenedStateAndF7F8F9RouteActionableTargets()
    {
        var source = EditingSource("""
            "alpha":{"title":"Alpha","type":"string","minLength":4,"x-configurator":{"sensitivity":"public","detail":"basic"}},
            "beta":{"title":"Beta","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}},
            "gamma":{"title":"Gamma","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}
            """);
        source["configuration"]!["required"] = System.Text.Json.Nodes.JsonNode.Parse("""["alpha","beta","gamma"]""");
        source["presentation"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"defaultJourney":"guided","navigation":"sections",
             "sections":[
              {"id":"one","title":"One","pointers":["/alpha"]},
              {"id":"two","title":"Two","pointers":["/beta"]},
              {"id":"three","title":"Three","pointers":["/gamma"]}
             ],
             "journeys":[{"id":"guided","title":"Guided","sections":["one","two","three"]}]}
            """);
        using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(
            System.Text.Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        form.EditValue(["alpha"], "bad");
        using var harness = new Harness(initialize: true, form: form);

        await Assert.That(harness.Window.SectionNavigator.ActivateIndex(1)).IsTrue();
        await Assert.That(harness.Window.SectionNavigator.Sections.Single(s => s.SectionId == "two").Coverage)
            .IsEqualTo(SectionReviewCoverage.Opened);
        await Assert.That(harness.Window.SectionNavigator.ActivateIndex(0)).IsTrue();

        harness.Window.NewKeyDownEvent(Key.F8);
        await Assert.That(harness.Window.FieldText).Contains("Beta");
        harness.Window.NewKeyDownEvent(Key.F7);
        await Assert.That(harness.Window.FieldText).Contains("Alpha");
        harness.Window.NewKeyDownEvent(Key.F9);
        await Assert.That(harness.Window.FieldText).Contains("Gamma");
    }
}
