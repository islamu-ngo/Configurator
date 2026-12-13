namespace Configurator.Desktop.Tests;

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Configurator.Core.Definitions;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Shell;

internal sealed partial class DesktopApplicationTests
{
    [Test]
    [NotInParallel]
    public async Task ShippedTypedMapsVariantsNullActionsAndLocaleKeepTheirBindings()
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(ViewModels.DefinitionEditingTests.Definition().CanonicalBytes.ToArray()).ConfigureAwait(continueOnCapturedContext: true);
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var form = shell.Workspace.Form!;
            var choice = (EnumFieldViewModel)shell.Workspace.Fields.Single(field => field.Id == "choice");
            long beforeLocale = form.InputRevision;
            shell.Workspace.SelectedLocale = "ar";
            Dispatcher.UIThread.RunJobs();
            bool localeIsViewOnly = form.InputRevision == beforeLocale && form.Snapshot().Values.Count == 0 &&
                choice.SelectedIndex == 1 && choice.Choices[1].Label == "Translated equal";
            var map = (MapFieldViewModel)shell.Workspace.Fields.Single(field => field.Id == "named");
            TextBox key = window.GetLogicalDescendants().OfType<TextBox>().Single(control =>
                ReferenceEquals(objA: control.DataContext, objB: map) && AutomationProperties.GetName(control) == map.NewKeyLabel);
            key.Text = "literal/key";
            Dispatcher.UIThread.RunJobs();
            Click(window.GetLogicalDescendants().OfType<Button>().Single(button => ReferenceEquals(objA: button.Command, objB: map.AddEntryCommand)));
            Dispatcher.UIThread.RunJobs();
            FieldViewModel entry = map.Entries.Single();
            window.GetLogicalDescendants().OfType<TextBox>().Single(control => ReferenceEquals(objA: control.DataContext, objB: entry)).Text = "7";
            Dispatcher.UIThread.RunJobs();
            var provider = (VariantFieldViewModel)shell.Workspace.Fields.Single(field => field.Id == "provider");
            window.GetLogicalDescendants().OfType<ComboBox>().Single(control => ReferenceEquals(objA: control.DataContext, objB: provider)).SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            ClickFieldAction(window, choice.SetNullCommand);
            Dispatcher.UIThread.RunJobs();
            return (localeIsViewOnly, mapValue: form.Snapshot().Values["named"].GetProperty("literal/key").GetInt32(),
                provider: form.Snapshot().Values["provider"].GetProperty("kind").GetString(),
                nullSupplied: form.Snapshot().Values["choice"].ValueKind == JsonValueKind.Null);
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.localeIsViewOnly).IsTrue();
        await Assert.That(result.mapValue).IsEqualTo(7);
        await Assert.That(result.provider).IsEqualTo("second");
        await Assert.That(result.nullSupplied).IsTrue();
    }

    [Test]
    [NotInParallel]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task ShippedContainerActionsSupplyAndClearEmptyValuesWithoutBrowsingEdits(string culture)
    {
        var result = await InWindowAsync(async window =>
        {
            CultureInfo previous = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            try
            {
                var source = JsonNode.Parse(Definition())!.AsObject();
                source["configuration"] = JsonNode.Parse("""
                    {"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
                      "empty.object":{"title":"Empty object","type":"object","additionalProperties":false,"properties":{},
                        "x-configurator":{"sensitivity":"public","detail":"basic"}},
                      "empty.list":{"title":"Empty list","type":"array","maxItems":0,
                        "items":{"type":"string","x-configurator":{"sensitivity":"public"}},
                        "x-configurator":{"sensitivity":"public","detail":"basic"}}}}
                    """);
                source["requiredCapabilities"] = JsonNode.Parse("""
                    ["projection.literal","schema.array","schema.bounds","schema.object","schema.string"]
                    """);
                source["artifacts"] = JsonNode.Parse("""
                    [{"id":"config","format":"json","fileName":"config.json","targetUpdateMode":"create","restartRequirement":"process",
                      "projection":{"op":"literal","value":{}}}]
                    """);
                var shell = (DesktopShellViewModel)window.DataContext!;
                source["revision"] = 2;
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes(source.ToJsonString())).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("Container fixture admission failed.");
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var form = shell.Workspace.Form!;
                long before = form.InputRevision;
                shell.Workspace.OptionalEditorsExpanded = true;
                shell.Workspace.OptionalEditorsExpanded = false;
                Dispatcher.UIThread.RunJobs();
                bool untouched = before == form.InputRevision && form.Snapshot().Values.Count == 0;
                bool shippedCopy = true;
                bool present = true;
                bool cleared = true;
                bool focused = true;
                foreach (var field in shell.Workspace.Fields)
                {
                    var buttons = window.GetLogicalDescendants().OfType<Button>()
                        .Where(button => ReferenceEquals(objA: button.DataContext, objB: field)).ToArray();
                    var supply = buttons.Single(button => ReferenceEquals(objA: button.Command, objB: field.SupplyCommand));
                    MenuItem header = window.GetLogicalDescendants().OfType<MenuItem>().Single(item =>
                        ReferenceEquals(objA: item.DataContext, objB: field) && item.Items.OfType<MenuItem>()
                            .Any(action => ReferenceEquals(objA: action.Command, objB: field.ClearCommand)));
                    header.IsSubMenuOpen = true;
                    Dispatcher.UIThread.RunJobs();
                    var clear = header.Items.OfType<MenuItem>().Single(item => ReferenceEquals(objA: item.Command, objB: field.ClearCommand));
                    shippedCopy &= Equals(objA: supply.Content, objB: shell.Workspace.Strings.SupplyLabel) &&
                        AutomationProperties.GetName(supply) == shell.Workspace.Strings.SupplyName(field.Title) &&
                        AutomationProperties.GetHelpText(supply) == shell.Workspace.Strings.SupplyHelp &&
                        Equals(objA: clear.Header, objB: shell.Workspace.Strings.ClearLabel) &&
                        AutomationProperties.GetName(clear) == shell.Workspace.Strings.ClearName(field.Title) &&
                        AutomationProperties.GetHelpText(clear) == shell.Workspace.Strings.ClearHelp;
                    Click(supply);
                    Dispatcher.UIThread.RunJobs();
                    focused &= supply.IsFocused;
                    present &= form.Snapshot().Values[field.Id].GetRawText() ==
                        (field is ObjectFieldViewModel ? "{}" : "[]");
                    long suppliedRevision = form.InputRevision;
                    Click(supply);
                    Dispatcher.UIThread.RunJobs();
                    present &= form.InputRevision == suppliedRevision;
                    ClickFieldAction(window, field.ClearCommand);
                    Dispatcher.UIThread.RunJobs();
                    cleared &= !form.Snapshot().Values.ContainsKey(field.Id);
                    focused &= supply.IsFocused;
                }
                return (untouched, shippedCopy, present, cleared, focused);
            }
            finally { CultureInfo.CurrentUICulture = previous; }
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.untouched).IsTrue();
        await Assert.That(result.shippedCopy).IsTrue();
        await Assert.That(result.present).IsTrue();
        await Assert.That(result.cleared).IsTrue();
        await Assert.That(result.focused).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task SharedEditsAndDisclosureRetainTheFocusedSurvivingRowControl()
    {
        var result = await InWindowAsync(async window =>
        {
            var source = JsonNode.Parse(Definition())!.AsObject();
            source["configuration"] = JsonNode.Parse("""
                {"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
                  "rows.part":{"title":"Rows","type":"array",
                    "x-configurator":{"sensitivity":"public","detail":"basic",
                      "initialValue":[{"count.part":1,"note.part":"first"},{"count.part":2,"note.part":"second"}]},
                    "items":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
                      "count.part":{"title":"Count","type":"integer","x-configurator":{"sensitivity":"public","detail":"basic"}},
                      "note.part":{"title":"Note","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}}}}}}
                """);
            source["requiredCapabilities"] = JsonNode.Parse("""
                ["projection.literal","schema.array","schema.integer","schema.object","schema.string","values.initial"]
                """);
            source["artifacts"] = JsonNode.Parse("""
                [{"id":"config","format":"json","fileName":"config.json","targetUpdateMode":"create","restartRequirement":"process",
                  "projection":{"op":"literal","value":{}}}]
                """);
            var shell = (DesktopShellViewModel)window.DataContext!;
            source["revision"] = 2;
            if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes(source.ToJsonString())).ConfigureAwait(continueOnCapturedContext: true))
                throw new InvalidOperationException("Collection fixture admission failed.");
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var list = (ListFieldViewModel)shell.Workspace.Fields.Single();
            var survivor = (ObjectFieldViewModel)list.Items[1];
            window.GetLogicalDescendants().OfType<Expander>()
                .Single(control => ReferenceEquals(objA: control.DataContext, objB: survivor)).IsExpanded = true;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            TextBox count = window.GetLogicalDescendants().OfType<TextBox>()
                .Single(control => ReferenceEquals(objA: control.DataContext, objB: survivor.Children[0]));
            count.Focus();
            count.Text = "unfinished-number";
            Dispatcher.UIThread.RunJobs();
            bool held = count.IsFocused;
            shell.Workspace.Form!.RemoveListItem(["rows.part"], 0);
            shell.Workspace.OptionalEditorsExpanded = true;
            shell.Workspace.OptionalEditorsExpanded = false;
            Dispatcher.UIThread.RunJobs();
            var current = window.GetLogicalDescendants().OfType<TextBox>()
                .Single(control => ReferenceEquals(objA: control.DataContext, objB: survivor.Children[0]));
            bool sameControl = ReferenceEquals(objA: count, objB: current);
            bool retainedFocus = current.IsFocused;
            bool retainedDraft = current.Text == "unfinished-number";
            bool errors = survivor.Children[0].HasError && !survivor.Children[1].HasError;
            current.Text = "4";
            Dispatcher.UIThread.RunJobs();
            return (held, sameControl, retainedFocus, retainedDraft, errors, ready: shell.Workspace.Validate(),
                answer: shell.Workspace.Form.Snapshot().Values["rows.part"].GetRawText());
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.held).IsTrue();
        await Assert.That(result.sameControl).IsTrue();
        await Assert.That(result.retainedFocus).IsTrue();
        await Assert.That(result.retainedDraft).IsTrue();
        await Assert.That(result.errors).IsTrue();
        await Assert.That(result.ready).IsTrue();
        await Assert.That(result.answer).IsEqualTo("""[{"count.part":4,"note.part":"second"}]""");
    }

    [Test]
    [NotInParallel]
    public async Task ArtifactAndFilenameControlsRemainSeparateAtMinimumWindowWidth()
    {
        var result = await InWindow(window =>
        {
            EnterReview(window, import: true);
            window.Width = window.MinWidth;
            Dispatcher.UIThread.RunJobs();
            var artifact = window.GetNamedControl<ComboBox>("Artifact");
            var filename = window.GetNamedControl<TextBox>("FileName");
            Point left = artifact.TranslatePoint(default, window)!.Value;
            Point right = filename.TranslatePoint(default, window)!.Value;
            return (artifact.Bounds.Width, filename.Bounds.Width,
                separate: left.Y >= right.Y + filename.Bounds.Height || right.Y >= left.Y + artifact.Bounds.Height ||
                    left.X + artifact.Bounds.Width <= right.X || right.X + filename.Bounds.Width <= left.X,
                selected: artifact.SelectedItem is ArtifactDefinition,
                experienceSelected: ReferenceEquals(objA: window.GetNamedControl<ComboBox>("Experience").SelectedItem,
                    objB: ((DesktopShellViewModel)window.DataContext!).Workspace.SelectedExperience));
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Item1 > 0).IsTrue();
        await Assert.That(result.Item2 > 0).IsTrue();
        await Assert.That(result.separate).IsTrue();
        await Assert.That(result.selected).IsTrue();
        await Assert.That(result.experienceSelected).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task RealControlsEditNestedFieldsAndListsThenInvalidatePreparedOutput()
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            TextBox name = Input<TextBox>(window, "Service name");
            name.Text = "Desktop service";
            Input<ComboBox>(window, "Mode").SelectedIndex = 2;
            Input<ComboBox>(window, "Enabled").SelectedIndex = 2;
            Input<TextBox>(window, "Port").Text = "8443";
            Input<TextBox>(window, "Ratio").Text = "1.25";
            Input<TextBox>(window, "Owner name").Text = "Private owner";
            Click(window.GetLogicalDescendants().OfType<Button>().Single(button =>
                AutomationProperties.GetName(button) == "Add item to Hosts"));
            Dispatcher.UIThread.RunJobs();
            Input<TextBox>(window, "Hosts item").Text = "alpha.example";
            Dispatcher.UIThread.RunJobs();
            Click(window.GetNamedControl<Button>("Validate"));
            EnterReview(window);
            Click(window.GetNamedControl<Button>("PrepareSelection"));
            await CompletePreparationAsync(shell).ConfigureAwait(continueOnCapturedContext: true);
            Dispatcher.UIThread.RunJobs();
            bool prepared = shell.Publisher.CanSave;
            string preparationStatus = shell.Status;
            using var snapshot = JsonDocument.Parse(JsonSerializer.Serialize(shell.Workspace.Form!.Snapshot().Values));
            bool values = snapshot.RootElement.GetProperty("enabled").GetBoolean() == false &&
                snapshot.RootElement.GetProperty("port").GetInt64() == 8443 &&
                snapshot.RootElement.GetProperty("ratio").GetDecimal() == 1.25m &&
                snapshot.RootElement.GetProperty("owner").GetProperty("name").GetString() == "Private owner" &&
                snapshot.RootElement.GetProperty("hosts")[0].GetString() == "alpha.example";
            bool masked = Input<TextBox>(window, "Owner name").PasswordChar != '\0';
            window.GetNamedControl<SukiUI.Controls.SukiSideMenu>("StageRail").SelectedItem =
                    window.GetNamedControl<SukiUI.Controls.SukiSideMenuItem>("ConfigureStage");
            name.Text = "Changed service";
            Dispatcher.UIThread.RunJobs();
            return (prepared, preparationStatus, values, masked, invalidated: !shell.Publisher.CanSave);
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.preparationStatus).StartsWith("artifact-ready:");
        await Assert.That(result.prepared).IsTrue();
        await Assert.That(result.values).IsTrue();
        await Assert.That(result.masked).IsTrue();
        await Assert.That(result.invalidated).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task ObjectListControlsPreserveDeclaredPropertiesAndRemoveExactlyOneRow()
    {
        var result = await InWindowAsync(async window =>
        {
            using JsonDocument schema = JsonDocument.Parse("""
            {"title":"Rows","type":"array","maxItems":2,"x-configurator":{"sensitivity":"public","detail":"standard"},
             "items":{"type":"object","additionalProperties":false,"required":["name","aliases","localizations","settings"],
               "x-configurator":{"sensitivity":"public"},"properties":{
                 "name":{"title":"Row name","type":"string","x-configurator":{"sensitivity":"public","detail":"standard"}},
                 "password":{"title":"Row password","type":"string","x-configurator":{"sensitivity":"secret","detail":"standard"}},
                 "aliases":{"title":"Aliases","type":"array","items":{"type":"string","x-configurator":{"sensitivity":"public"}},
                   "x-configurator":{"sensitivity":"public","detail":"standard"}},
                 "localizations":{"title":"Localizations","type":"array","x-configurator":{"sensitivity":"public","detail":"standard"},
                   "items":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
                     "locale":{"title":"Locale","type":"string","x-configurator":{"sensitivity":"public","detail":"standard"}}}}},
                 "settings":{"title":"Settings","type":"object","additionalProperties":false,"properties":{},
                   "x-configurator":{"sensitivity":"public","detail":"standard"}}}}}
            """);
            JsonObject source = JsonNode.Parse(Definition())!.AsObject();
            source["configuration"] = JsonNode.Parse("""
                {"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{}}
                """);
            source["configuration"]!["properties"]!["rows"] = JsonNode.Parse(schema.RootElement.GetRawText());
            source["requiredCapabilities"] = JsonNode.Parse("""
                ["projection.copy","projection.object","schema.array","schema.bounds","schema.object","schema.string"]
                """);
            source["artifacts"] = JsonNode.Parse("""
            [{"id":"config","format":"json","fileName":"config.json","targetUpdateMode":"create","restartRequirement":"process",
              "projection":{"op":"object","members":{"rows":{"op":"copy","reference":{"scope":"root","path":"/rows"}}}}}]
            """);
            var shell = (DesktopShellViewModel)window.DataContext!;
            source["revision"] = 2;
            if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes(source.ToJsonString())).ConfigureAwait(continueOnCapturedContext: true))
                throw new InvalidOperationException("Object list fixture admission failed.");
            var editor = window.GetNamedControl<ItemsControl>("Fields");
            window.UpdateLayout();
            Click(editor.GetLogicalDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Add item to Rows"));
            Dispatcher.UIThread.RunJobs();
            TextBox name = editor.GetLogicalDescendants().OfType<TextBox>().Single(input => AutomationProperties.GetName(input) == "Row name");
            TextBox password = editor.GetLogicalDescendants().OfType<TextBox>().Single(input => AutomationProperties.GetName(input) == "Row password");
            name.Text = "first";
            password.Text = "synthetic-secret";
            // Required containers remain absent until explicitly supplied in v2.
            var row = (ObjectFieldViewModel)((ListFieldViewModel)shell.Workspace.Fields.Single()).Items.Single();
            var settings = row.Children.Single(field => field.Id == "settings");
            Click(editor.GetLogicalDescendants().OfType<Button>()
                .Single(button => ReferenceEquals(objA: button.Command, objB: settings.SupplyCommand)));
            Click(editor.GetLogicalDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Add item to Aliases"));
            Dispatcher.UIThread.RunJobs();
            editor.GetLogicalDescendants().OfType<TextBox>().Single(input => AutomationProperties.GetName(input) == "Aliases item").Text = "alias";
            Click(editor.GetLogicalDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Add item to Localizations"));
            Dispatcher.UIThread.RunJobs();
            editor.GetLogicalDescendants().OfType<TextBox>().Single(input => AutomationProperties.GetName(input) == "Locale").Text = "en";
            Dispatcher.UIThread.RunJobs();
            using JsonDocument before = JsonDocument.Parse(shell.Workspace.Form!.Fields.Single().Text);
            bool typed = before.RootElement[0].GetProperty("name").GetString() == "first" &&
                before.RootElement[0].GetProperty("settings").ValueKind == JsonValueKind.Object &&
                before.RootElement[0].GetProperty("aliases")[0].GetString() == "alias" &&
                before.RootElement[0].GetProperty("localizations")[0].GetProperty("locale").GetString() == "en";
            ClickFieldAction(window, ((ListFieldViewModel)row.Children.Single(field => field.Id == "aliases")).Items.Single().RemoveCommand);
            Dispatcher.UIThread.RunJobs();
            using JsonDocument nestedRemoval = JsonDocument.Parse(shell.Workspace.Form!.Fields.Single().Text);
            typed &= nestedRemoval.RootElement[0].GetProperty("aliases").GetArrayLength() == 0 &&
                nestedRemoval.RootElement[0].GetProperty("name").GetString() == "first";
            bool masked = password.PasswordChar != '\0';
            ClickFieldAction(window, row.RemoveCommand);
            Dispatcher.UIThread.RunJobs();
            return (typed, masked, answer: shell.Workspace.Form!.Fields.Single().Text);
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.typed).IsTrue();
        await Assert.That(result.masked).IsTrue();
        await Assert.That(result.answer).IsEqualTo("[]");
    }
}
