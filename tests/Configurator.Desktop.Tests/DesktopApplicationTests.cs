namespace Configurator.Desktop.Tests;

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Desktop.Resources;
using Configurator.Desktop.ViewModels;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.Views;

public sealed class DesktopApplicationTests
{
    [Test]
    [NotInParallel]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task DeploymentPickerAcceptsOneCompatiblePairAndRemovesOrdinarySelectorEditors(string locale)
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopDeploymentContextTests.Definition().CanonicalBytes);
            shell.Workspace.SelectedLocale = locale;
            window.UpdateLayout();
            var selector = window.GetNamedControl<ComboBox>("ConfigurationContext");
            long revision = shell.Workspace.Form!.InputRevision;
            selector.SelectedItem = shell.Workspace.ConfigurationChoices.Single(choice => choice.ScopeId == "dashboard");
            Dispatcher.UIThread.RunJobs();
            bool focused = selector.Focus();
            return (revision: shell.Workspace.Form.InputRevision - revision,
                scope: shell.Workspace.Form.ConfigurationContext?.ScopeId,
                selected: shell.Workspace.SelectedConfigurationContext?.ScopeId,
                focused, named: !string.IsNullOrWhiteSpace(AutomationProperties.GetName(selector)),
                duplicateSelectors: shell.Workspace.Fields.Any(field => field.IsVisible && (field.Id is "recipe" or "scope")));
        });
        await Assert.That(result.revision).IsEqualTo(1);
        await Assert.That(result.scope).IsEqualTo("dashboard");
        await Assert.That(result.selected).IsEqualTo("dashboard");
        await Assert.That(result.focused).IsTrue();
        await Assert.That(result.named).IsTrue();
        await Assert.That(result.duplicateSelectors).IsFalse();
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<Configurator.Desktop.App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true, OverlayPopups = false });

    [Test]
    [NotInParallel]
    public async Task ShippedTypedMapsVariantsNullActionsAndLocaleKeepTheirBindings()
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(ViewModels.DefinitionEditingTests.Definition().CanonicalBytes.ToArray());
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
                ReferenceEquals(control.DataContext, map) && AutomationProperties.GetName(control) == map.NewKeyLabel);
            key.Text = "literal/key";
            Dispatcher.UIThread.RunJobs();
            Click(window.GetLogicalDescendants().OfType<Button>().Single(button => ReferenceEquals(button.Command, map.AddEntryCommand)));
            Dispatcher.UIThread.RunJobs();
            FieldViewModel entry = map.Entries.Single();
            window.GetLogicalDescendants().OfType<TextBox>().Single(control => ReferenceEquals(control.DataContext, entry)).Text = "7";
            Dispatcher.UIThread.RunJobs();
            var provider = (VariantFieldViewModel)shell.Workspace.Fields.Single(field => field.Id == "provider");
            window.GetLogicalDescendants().OfType<ComboBox>().Single(control => ReferenceEquals(control.DataContext, provider)).SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            ClickFieldAction(window, choice.SetNullCommand);
            Dispatcher.UIThread.RunJobs();
            return (localeIsViewOnly, mapValue: form.Snapshot().Values["named"].GetProperty("literal/key").GetInt32(),
                provider: form.Snapshot().Values["provider"].GetProperty("kind").GetString(),
                nullSupplied: form.Snapshot().Values["choice"].ValueKind == JsonValueKind.Null);
        });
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
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes(source.ToJsonString())))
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
                        .Where(button => ReferenceEquals(button.DataContext, field)).ToArray();
                    var supply = buttons.Single(button => ReferenceEquals(button.Command, field.SupplyCommand));
                    MenuItem header = window.GetLogicalDescendants().OfType<MenuItem>().Single(item =>
                        ReferenceEquals(item.DataContext, field) && item.Items.OfType<MenuItem>()
                            .Any(action => ReferenceEquals(action.Command, field.ClearCommand)));
                    header.IsSubMenuOpen = true;
                    Dispatcher.UIThread.RunJobs();
                    var clear = header.Items.OfType<MenuItem>().Single(item => ReferenceEquals(item.Command, field.ClearCommand));
                    shippedCopy &= Equals(supply.Content, shell.Workspace.Strings.SupplyLabel) &&
                        AutomationProperties.GetName(supply) == shell.Workspace.Strings.SupplyName(field.Title) &&
                        AutomationProperties.GetHelpText(supply) == shell.Workspace.Strings.SupplyHelp &&
                        Equals(clear.Header, shell.Workspace.Strings.ClearLabel) &&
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
        });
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
            if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes(source.ToJsonString())))
                throw new InvalidOperationException("Collection fixture admission failed.");
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var list = (ListFieldViewModel)shell.Workspace.Fields.Single();
            var survivor = (ObjectFieldViewModel)list.Items[1];
            window.GetLogicalDescendants().OfType<Expander>()
                .Single(control => ReferenceEquals(control.DataContext, survivor)).IsExpanded = true;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            TextBox count = window.GetLogicalDescendants().OfType<TextBox>()
                .Single(control => ReferenceEquals(control.DataContext, survivor.Children[0]));
            count.Focus();
            count.Text = "unfinished-number";
            Dispatcher.UIThread.RunJobs();
            bool held = count.IsFocused;
            shell.Workspace.Form!.RemoveListItem(["rows.part"], 0);
            shell.Workspace.OptionalEditorsExpanded = true;
            shell.Workspace.OptionalEditorsExpanded = false;
            Dispatcher.UIThread.RunJobs();
            var current = window.GetLogicalDescendants().OfType<TextBox>()
                .Single(control => ReferenceEquals(control.DataContext, survivor.Children[0]));
            bool sameControl = ReferenceEquals(count, current);
            bool retainedFocus = current.IsFocused;
            bool retainedDraft = current.Text == "unfinished-number";
            bool errors = survivor.Children[0].HasError && !survivor.Children[1].HasError;
            current.Text = "4";
            Dispatcher.UIThread.RunJobs();
            return (held, sameControl, retainedFocus, retainedDraft, errors, ready: shell.Workspace.Validate(),
                answer: shell.Workspace.Form.Snapshot().Values["rows.part"].GetRawText());
        });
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
                experienceSelected: ReferenceEquals(window.GetNamedControl<ComboBox>("Experience").SelectedItem,
                    ((DesktopShellViewModel)window.DataContext!).Workspace.SelectedExperience));
        });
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
            await CompletePreparationAsync(shell);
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
        });
        await Assert.That(result.preparationStatus).StartsWith("artifact-ready:");
        await Assert.That(result.prepared).IsTrue();
        await Assert.That(result.values).IsTrue();
        await Assert.That(result.masked).IsTrue();
        await Assert.That(result.invalidated).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task KeyboardTabAndValidationMoveActualFocusToNamedControls()
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            window.GetNamedControl<SukiUI.Controls.SukiSideMenu>("StageRail").SelectedItem =
                    window.GetNamedControl<SukiUI.Controls.SukiSideMenuItem>("OpenStage");
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var path = window.GetNamedControl<TextBox>("DefinitionPath");
            bool pathFocused = path.Focus();
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            window.KeyRelease(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            bool tabMoved = window.GetNamedControl<Button>("SelectDefinition").IsFocused;
            string tabTarget = (window.FocusManager?.GetFocusedElement() as Control)?.Name ?? "unnamed";
            window.GetNamedControl<SukiUI.Controls.SukiSideMenu>("StageRail").SelectedItem =
                    window.GetNamedControl<SukiUI.Controls.SukiSideMenuItem>("ConfigureStage");
            Input<TextBox>(window, "Service name").Text = " ";
            Dispatcher.UIThread.RunJobs();
            Click(window.GetNamedControl<Button>("Validate"));
            bool errorFocused = Input<TextBox>(window, "Service name").IsFocused;
            Input<TextBox>(window, "Service name").Text = "Keyboard service";
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await shell.ReviewAndPrepareCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(10));
            bool prepared = ((DesktopShellViewModel)window.DataContext!).Publisher.CanSave;
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            return (pathFocused, tabTarget, tabMoved, errorFocused, prepared,
                discarded: !((DesktopShellViewModel)window.DataContext!).Publisher.CanSave);
        });
        await Assert.That(result.pathFocused).IsTrue();
        await Assert.That(result.tabMoved).IsTrue().Because("Actual Tab target: " + result.tabTarget);
        await Assert.That(result.errorFocused).IsTrue();
        await Assert.That(result.prepared).IsTrue();
        await Assert.That(result.discarded).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task CollapsingAnOptionalGroupPreservesItsAnswerUntilExplicitClear()
    {
        const string answer = "synthetic-group-owner";
        var result = await InWindow(window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            var owner = shell.Workspace.Fields.OfType<ObjectFieldViewModel>().Single(field => field.Id == "owner");
            var group = window.GetVisualDescendants().OfType<Expander>().Single(control =>
                control.IsEffectivelyVisible && ReferenceEquals(control.DataContext, owner));
            var form = shell.Workspace.Form!;
            Input<TextBox>(window, "Owner name").Text = answer;
            long revision = form.InputRevision;

            void SetExpanded(bool value)
            {
                group.IsExpanded = value;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }

            SetExpanded(false);
            bool collapsed = !owner.IsExpanded && !RenderedField(window, "Owner name") &&
                RenderedField(window, "Owner");
            bool unchanged = form.InputRevision == revision &&
                form.Snapshot().Values["owner"].GetProperty("name").GetString() == answer;
            SetExpanded(true);
            var editor = Input<TextBox>(window, "Owner name");
            bool restored = owner.IsExpanded && editor.Text == answer && editor.PasswordChar != '\0';
            owner.ClearCommand.Execute(null);
            return (collapsed, unchanged, restored, cleared: !form.Snapshot().Values.ContainsKey("owner"));
        });

        await Assert.That(result.collapsed).IsTrue();
        await Assert.That(result.unchanged).IsTrue();
        await Assert.That(result.restored).IsTrue();
        await Assert.That(result.cleared).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task OptionalEditorControlRestoresDefaultsWithoutHidingActiveCorrections()
    {
        var result = await InWindow(window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            bool authoredDefaults = !RenderedField(window, "Advanced note") &&
                RenderedField(window, "Owner") && RenderedField(window, "Mode");
            var optional = window.GetNamedControl<CheckBox>("OptionalEditors");
            optional.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            bool shown = RenderedField(window, "Advanced note");
            Input<TextBox>(window, "Advanced note").Text = new string('a', 9);
            Dispatcher.UIThread.RunJobs();
            optional.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            bool invalidShown = RenderedField(window, "Advanced note");
            bool ready = shell.Workspace.Validate();
            shell.Workspace.Fields.Single(field => field.Id == "note").ClearCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            bool correctedShown = RenderedField(window, "Advanced note");
            bool omitted = !shell.Workspace.Form!.Snapshot().Values.ContainsKey("note");
            bool correctedReady = shell.Workspace.Validate();
            optional.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            optional.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            return (authoredDefaults, shown, invalidShown, ready, correctedShown, omitted, correctedReady,
                restored: !RenderedField(window, "Advanced note"));
        });
        await Assert.That(result.authoredDefaults).IsTrue();
        await Assert.That(result.shown).IsTrue();
        await Assert.That(result.invalidShown).IsTrue();
        await Assert.That(result.ready).IsFalse();
        await Assert.That(result.correctedShown).IsTrue();
        await Assert.That(result.omitted).IsTrue();
        await Assert.That(result.correctedReady).IsTrue();
        await Assert.That(result.restored).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task AuthoredExperienceControlPreservesEditorsAnswersAndPreparedOutput()
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DefinitionWithExperiences());
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var experience = window.GetNamedControl<ComboBox>("Experience");
            var optional = window.GetNamedControl<CheckBox>("OptionalEditors");
            var note = shell.Workspace.Fields.Single(field => field.Id == "note");
            TextBox editor = Input<TextBox>(window, "Service name");
            EnterReview(window);
            Click(window.GetNamedControl<Button>("PrepareSelection"));
            await CompletePreparationAsync(shell);
            Dispatcher.UIThread.RunJobs();
            var preparation = shell.Publisher.Preparation;
            long revision = shell.Workspace.Form!.InputRevision;
            string status = shell.Status;
            window.GetNamedControl<SukiUI.Controls.SukiSideMenu>("StageRail").SelectedItem =
                    window.GetNamedControl<SukiUI.Controls.SukiSideMenuItem>("ConfigureStage");
            bool initiallyHidden = !note.IsVisible;
            experience.SelectedItem = shell.Workspace.Experiences.Single(item => item.Id == "inspection");
            // Journeys select layout in v2; optional detail is a deliberate view action.
            optional.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            bool selected = shell.Workspace.Form.SelectedExperienceId == "inspection" && note.IsVisible;
            experience.SelectedItem = shell.Workspace.Experiences.Single(item => item.Id == "deployment");
            Dispatcher.UIThread.RunJobs();
            bool defaultsRestored = !note.IsVisible;
            optional.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            bool expanded = note.IsVisible;
            optional.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            return (initiallyHidden, selected, defaultsRestored, expanded,
                restored: !note.IsVisible,
                sameEditor: ReferenceEquals(editor, Input<TextBox>(window, "Service name")) &&
                    ReferenceEquals(note, shell.Workspace.Fields.Single(field => field.Id == "note")),
                revisionPreserved: revision == shell.Workspace.Form.InputRevision,
                preparationPreserved: preparation is not null && ReferenceEquals(preparation, shell.Publisher.Preparation),
                statusPreserved: status == shell.Status,
                titles: experience.GetVisualDescendants().OfType<TextBlock>()
                    .Any(text => text.Text == "Prepare deployment" && text.IsEffectivelyVisible && text.Bounds.Width > 0));
        });
        await Assert.That(result.initiallyHidden).IsTrue();
        await Assert.That(result.selected).IsTrue();
        await Assert.That(result.defaultsRestored).IsTrue();
        await Assert.That(result.expanded).IsTrue();
        await Assert.That(result.restored).IsTrue();
        await Assert.That(result.sameEditor).IsTrue();
        await Assert.That(result.revisionPreserved).IsTrue();
        await Assert.That(result.preparationPreserved).IsTrue();
        await Assert.That(result.statusPreserved).IsTrue();
        await Assert.That(result.titles).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task InactiveInvalidControlStaysHiddenEvenWhenOptionalEditorsExpand()
    {
        var result = await InWindow(window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            Input<ComboBox>(window, "Mode").SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs();
            Input<TextBox>(window, "Port").Text = "invalid-number";
            Dispatcher.UIThread.RunJobs();
            bool activeInvalid = shell.Workspace.Form!.HasInputErrors;
            Input<ComboBox>(window, "Mode").SelectedIndex = 1;
            window.GetNamedControl<CheckBox>("OptionalEditors").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            var port = shell.Workspace.Fields.Single(field => field.Id == "port");
            return (activeInvalid, hidden: !RenderedField(window, "Port"),
                visible: port.IsVisible, error: port.HasError, ready: shell.Workspace.Validate());
        });
        await Assert.That(result.activeInvalid).IsTrue();
        await Assert.That(result.hidden).IsTrue();
        await Assert.That(result.visible).IsFalse();
        await Assert.That(result.error).IsFalse();
        await Assert.That(result.ready).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task InvalidStructuredNumericInputCannotBeSilentlyOmitted()
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            var editor = Input<TextBox>(window, "Owner age");
            editor.Focus();
            editor.Text = "not-an-integer";
            Dispatcher.UIThread.RunJobs();
            EnterReview(window);
            Click(window.GetNamedControl<Button>("PrepareSelection"));
            await CompletePreparationAsync(shell);
            Dispatcher.UIThread.RunJobs();
            var rejected = (shell.Publisher.CanSave, shell.Status, shell.Workspace.Form!.HasInputErrors);
            window.GetNamedControl<SukiUI.Controls.SukiSideMenu>("StageRail").SelectedItem =
                window.GetNamedControl<SukiUI.Controls.SukiSideMenuItem>("ConfigureStage");
            var returnedEditor = Input<TextBox>(window, "Owner age");
            return (rejected.CanSave, rejected.Status, rejected.HasInputErrors, draft: returnedEditor.Text);
        });
        await Assert.That(result.CanSave).IsFalse();
        await Assert.That(result.HasInputErrors).IsTrue();
        await Assert.That(result.Status).Contains("owner:input-invalid");
        await Assert.That(result.draft).IsEqualTo("not-an-integer");
    }

    [Test]
    [Arguments("config")]
    [Arguments("environment")]
    [Arguments("yaml")]
    [Arguments("notes")]
    public async Task GenericArtifactIdsSaveAllDeclaredFormats(string artifactId)
    {
        byte[] written = [];
        using var shell = Shell((_, bytes, _) =>
        {
            written = bytes.ToArray();
            return Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified());
        });
        try
        {
            await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition())).IsTrue();
            shell.Publisher.ArtifactId = artifactId;
            await Assert.That(await shell.Publisher.PrepareAsync()).IsEqualTo(DesktopPreparationOutcome.Prepared);
            await Assert.That(shell.Publisher.Preparation!.ArtifactId).IsEqualTo(artifactId);
            await Assert.That(shell.Publisher.Preparation.InputRevision).IsEqualTo(shell.Workspace.Form!.InputRevision);
            await Assert.That((await shell.Publisher.SaveAsync()).Succeeded).IsTrue();
            string output = Encoding.UTF8.GetString(written);
            await Assert.That(output).Contains("Example service");
            if (artifactId == "config")
            {
                using var parsed = JsonDocument.Parse(written);
                await Assert.That(parsed.RootElement.GetProperty("name").GetString()).IsEqualTo("Example service");
            }
            await Assert.That(shell.Publisher.CanSave).IsFalse();
            await Assert.That(shell.Publisher.Preparation).IsNull();
            await Assert.That((await shell.Publisher.SaveAsync()).Status).IsEqualTo(ProtectedArtifactStatus.InvalidRequest);
        }
        finally { CryptographicOperations.ZeroMemory(written); }
    }

    [Test]
    public async Task InputsTargetsAndDefinitionReplacementInvalidatePreparations()
    {
        using var shell = Shell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
        await shell.Publisher.PrepareAsync();
        shell.Workspace.Form!.Fields.Single(item => item.Definition.Id == "name").Text = "Updated";
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await shell.Publisher.PrepareAsync();
        shell.Publisher.FileName = "other.json";
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await shell.Publisher.PrepareAsync();
        shell.Publisher.OutputDirectory = Path.Combine(Path.GetTempPath(), "different");
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await shell.Publisher.PrepareAsync();
        shell.Publisher.SelectArtifact("notes", true);
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await shell.Publisher.PrepareAsync();
        string pin = shell.Loader.DefinitionPin;
        shell.ConfirmWorkspaceDiscard = _ => Task.FromResult(true);
        await Assert.That(await shell.Loader.LoadDefinitionBytesAsync(Definition(revision: 2))).IsTrue();
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That(shell.Loader.DefinitionPin == pin).IsFalse();
        await Assert.That(shell.Workspace.Profiles!.Target.Revision).IsEqualTo(2L);
        await Assert.That(shell.Workspace.Form.Fields.Single(item => item.Definition.Id == "name").Text).IsEqualTo("Example service");
        await shell.Publisher.PrepareAsync();
        var active = shell.Workspace.Form;
        var prepared = shell.Publisher.Preparation;
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes("{}"))).IsFalse();
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(active);
        await Assert.That(shell.Publisher.Preparation).IsSameReferenceAs(prepared);
    }

    [Test]
    public async Task FailedProtectedSaveConsumesOutputAndZeroesNativeBuffer()
    {
        ReadOnlyMemory<byte> observed = default;
        using var shell = Shell((_, bytes, _) =>
        {
            observed = bytes;
            return Task.FromResult(ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.UnsafeTarget));
        });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
        await shell.Publisher.PrepareAsync();
        await Assert.That((await shell.Publisher.SaveAsync()).Status).IsEqualTo(ProtectedArtifactStatus.UnsafeTarget);
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That(shell.Status).IsEqualTo("save-failed:UnsafeTarget");
        await Assert.That(observed.Span.ToArray().All(value => value == 0)).IsTrue();
        await Assert.That((await shell.Publisher.SaveAsync()).Status).IsEqualTo(ProtectedArtifactStatus.InvalidRequest);
    }

    [Test]
    public async Task StaleSaveCompletionCannotOverwriteNewDefinitionState()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken observed = default;
        using var shell = Shell(async (_, _, cancellation) =>
        {
            observed = cancellation;
            started.SetResult();
            await finish.Task;
            return ProtectedArtifactCommitResult.InstalledVerified();
        });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
        await shell.Publisher.PrepareAsync();
        Task<ProtectedArtifactCommitResult> pending = shell.Publisher.SaveAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition(revision: 2));
        await Assert.That(observed.IsCancellationRequested).IsTrue();
        finish.SetResult();
        await Assert.That((await pending.WaitAsync(TimeSpan.FromSeconds(5))).Succeeded).IsTrue();
        await Assert.That(shell.Status).IsEqualTo("definition-loaded");
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That(shell.Workspace.Profiles!.Target.Revision).IsEqualTo(2L);
    }

    [Test]
    public async Task CancellationConsumesOutputWithoutRestoringSave()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = Shell(async (_, _, cancellation) =>
        {
            using var subscription = cancellation.Register(() => cancelled.TrySetResult());
            started.SetResult();
            await cancelled.Task;
            cancellation.ThrowIfCancellationRequested();
            return ProtectedArtifactCommitResult.InstalledVerified();
        });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
        await shell.Publisher.PrepareAsync();
        var pending = shell.Publisher.SaveAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        shell.Cancel();
        await Assert.That((await pending.WaitAsync(TimeSpan.FromSeconds(5))).Status).IsEqualTo(ProtectedArtifactStatus.InvalidRequest);
        await Assert.That(shell.Status).IsEqualTo("operation-cancelled");
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That(shell.Publisher.IsSaving).IsFalse();
    }

    [Test]
    [Arguments("../output.json")]
    [Arguments("-")]
    [Arguments("/tmp/output.json")]
    public async Task UnsafeNamesNeverReachNativeOutput(string fileName)
    {
        bool reached = false;
        using var shell = Shell((_, _, _) =>
        {
            reached = true;
            return Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified());
        });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
        shell.Publisher.FileName = fileName;
        await shell.Publisher.PrepareAsync();
        await Assert.That((await shell.Publisher.SaveAsync()).Status).IsEqualTo(ProtectedArtifactStatus.UnsafeTarget);
        await Assert.That(reached).IsFalse();
        await Assert.That(shell.Publisher.CanSave).IsFalse();
    }

    [Test]
    public async Task UnsupportedHostHasNoPrivateSaveFallback()
    {
        bool reached = false;
        using var shell = DesktopTestContext.Root((_, _, _) =>
        {
            reached = true;
            return Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified());
        }, Path.GetTempPath(), protectedOutputAvailable: false);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
        await shell.Publisher.PrepareAsync();
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That((await shell.Publisher.SaveAsync()).Status).IsEqualTo(ProtectedArtifactStatus.UnsupportedPlatform);
        await Assert.That(reached).IsFalse();
        using var native = DesktopTestContext.Root();
        await Assert.That(native.Publisher.ProtectedSaveAvailable).IsEqualTo(OperatingSystem.IsLinux());
    }

    [Test]
    public async Task ExplicitLocalPathPinsAdmittedBytesUntilUserReloads()
    {
        string path = Path.Combine(Path.GetTempPath(), $"configurator-definition-{Guid.CreateVersion7():N}.json");
        using var shell = Shell();
        try
        {
            await File.WriteAllBytesAsync(path, Definition());
            shell.Loader.DefinitionPath = path;
            await Assert.That(await shell.Loader.LoadDefinitionAsync()).IsTrue();
            var pin = shell.Workspace.Profiles!.Target.Digest;
            await File.WriteAllBytesAsync(path, Definition(revision: 2));
            await shell.Publisher.PrepareAsync();
            await Assert.That(shell.Workspace.Profiles!.Target.Digest).IsEqualTo(pin);
            await Assert.That(shell.Publisher.Preparation!.InputRevision).IsEqualTo(shell.Workspace.Form!.InputRevision);
            await Assert.That(await shell.Loader.LoadDefinitionAsync()).IsTrue();
            await Assert.That(shell.Workspace.Profiles!.Target.Revision).IsEqualTo(2L);
            await Assert.That(shell.Publisher.CanSave).IsFalse();
        }
        finally { File.Delete(path); }
    }

    [Test]
    public async Task NoDefinitionMeansNoDefaultTargetOrArtifact()
    {
        using var shell = Shell();
        await Assert.That(shell.Workspace.Form).IsNull();
        await Assert.That(shell.Publisher.Artifacts.Count).IsEqualTo(0);
        await Assert.That(shell.Publisher.CanPrepare).IsFalse();
        await Assert.That(await shell.Publisher.PrepareAsync()).IsEqualTo(DesktopPreparationOutcome.Invalid);
        await Assert.That((await shell.Publisher.SaveAsync()).Status).IsEqualTo(ProtectedArtifactStatus.InvalidRequest);
    }

    [Test]
    public async Task PreparationMetadataAndDiagnosticsNeverContainProtectedAnswersOrBytes()
    {
        string marker = "Private-" + Guid.CreateVersion7().ToString("N");
        using var shell = Shell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
        shell.Workspace.Form!.Fields.Single(item => item.Definition.Id == "owner").Text =
            JsonSerializer.Serialize(new { name = marker });
        await shell.Publisher.PrepareAsync();
        await Assert.That(shell.Publisher.Preparation).IsNotNull();
        await Assert.That(JsonSerializer.Serialize(shell.Publisher.Preparation)).DoesNotContain(marker, StringComparison.Ordinal);
        await Assert.That(shell.Status).DoesNotContain(marker, StringComparison.Ordinal);
        await Assert.That(shell.ToString()).DoesNotContain(marker, StringComparison.Ordinal);
        shell.Workspace.Form.Fields.Single(item => item.Definition.Id == "owner").Text = marker;
        shell.Workspace.Validate();
        await Assert.That(shell.Status).DoesNotContain(marker, StringComparison.Ordinal);
        await Assert.That(shell.Publisher.CanSave).IsFalse();
    }

    [Test]
    public async Task PendingExistingFileImportCannotReplaceLaterEdit()
    {
        var pending = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = Shell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
        Task<bool> import = shell.ImportReview.ImportAsync(_ => pending.Task);
        shell.Workspace.Form!.Fields.Single(item => item.Definition.Id == "name").Text = "Later edit";
        pending.SetResult(Encoding.UTF8.GetBytes("{\"name\":\"Example service\"}"));
        await Assert.That(await import.WaitAsync(TimeSpan.FromSeconds(5))).IsFalse();
        await Assert.That(shell.Workspace.Form.Fields.Single(item => item.Definition.Id == "name").Text).IsEqualTo("Later edit");
        await Assert.That(shell.Status).DoesNotContain("Example service", StringComparison.Ordinal);
    }

    [Test]
    public async Task ChangingExistingFilePathDiscardsPendingImportWithoutChangingAnswers()
    {
        var pending = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = Shell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
        shell.ImportReview.ExistingFilePath = "first.json";
        Task<bool> import = shell.ImportReview.ImportAsync(_ => pending.Task);
        shell.ImportReview.ExistingFilePath = "second.json";
        pending.SetResult(Encoding.UTF8.GetBytes("{\"owner\":{\"name\":\"Synthetic private\"}}"));
        await Assert.That(await import.WaitAsync(TimeSpan.FromSeconds(5))).IsFalse();
        await Assert.That(shell.Status).IsEqualTo("inputs-changed");
        await Assert.That(shell.Workspace.Form!.Fields.Single(item => item.Definition.Id == "owner").Text).IsEmpty();
    }

    [Test]
    [NotInParallel]
    public async Task SourceChangeAfterImportCommitDoesNotReportStaleReadyStatus()
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            shell.Workspace.Form!.InputChanged += (_, _) => shell.ImportReview.ExistingFilePath = "next.json";
            bool committed = await shell.ImportReview.ImportAsync(_ => Task.FromResult<ReadOnlyMemory<byte>>(
                Encoding.UTF8.GetBytes("{\"owner\":{\"name\":\"Synthetic private\"}}")));
            return (committed, shell.Status,
                owner: shell.Workspace.Form.Fields.Single(item => item.Definition.Id == "owner").Text);
        });

        await Assert.That(result.committed).IsTrue();
        await Assert.That(result.Status).IsEqualTo("inputs-changed");
        await Assert.That(result.owner).Contains("Synthetic private");
    }

    [Test]
    public async Task ExistingFileImportAppliesSupportedValuesWithoutShowingPrivateAnswer()
    {
        using var directory = new TemporaryDirectory();
        string marker = "Synthetic-" + Guid.CreateVersion7().ToString("N");
        string path = Path.Combine(directory.Path, "existing.json");
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { owner = new { name = marker } }));
        using var shell = Shell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
        shell.ImportReview.ImportPurposeIndex = 1;
        shell.ImportReview.ExistingFilePath = path;
        await Assert.That(await shell.ImportReview.ImportFileAsync()).IsTrue();
        await Assert.That(shell.Status).IsEqualTo("import-ready");
        await Assert.That(shell.Status).DoesNotContain(marker, StringComparison.Ordinal);
        await Assert.That(shell.Workspace.Form!.Fields.Single(item => item.Definition.Id == "owner").Text).Contains(marker);
    }

    [Test]
    public async Task DeclaredBundleSelectionAndCapabilityHaveValueFreeStatus()
    {
        using var shell = Shell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
        shell.Publisher.SelectArtifact("environment", true);
        await Assert.That(await shell.Publisher.PrepareBundleAsync()).IsEqualTo(DesktopPreparationOutcome.Prepared);
        await Assert.That(shell.Publisher.SelectedArtifactIds).Contains("environment");
        await Assert.That(shell.Publisher.CanSaveBundle).IsTrue();
        await Assert.That(shell.Status).DoesNotContain("Example service", StringComparison.Ordinal);
        shell.Workspace.Form!.Fields.Single(item => item.Definition.Id == "name").Text = "Later edit";
        await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
        using var blocked = DesktopTestContext.Root((_, _, _) =>
            Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified()), Path.GetTempPath(), protectedOutputAvailable: false);
        await blocked.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
        await Assert.That(blocked.Publisher.ProtectedSaveAvailable).IsFalse();
        await Assert.That(blocked.Publisher.CanSaveBundle).IsFalse();
    }

    [Test]
    public async Task ExistingBundleDestinationBlocksAllFilesAndRecoveryCreatesSelectedOutputs()
    {
        using var directory = new TemporaryDirectory();
        string existing = Path.Combine(directory.Path, "service.env");
        await File.WriteAllTextAsync(existing, "EXISTING=unchanged\n");
        using var shell = DesktopTestContext.Root();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
        shell.Publisher.OutputDirectory = directory.Path;
        shell.Publisher.SelectArtifact("environment", true);
        await Assert.That(await shell.Publisher.PrepareBundleAsync()).IsEqualTo(DesktopPreparationOutcome.Prepared);
        var blocked = await shell.Publisher.SaveBundleAsync();
        await Assert.That(blocked!.Succeeded).IsFalse();
        await Assert.That(shell.Status).StartsWith("bundle-save-blocked:");
        await Assert.That(File.Exists(Path.Combine(directory.Path, "service.json"))).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(existing)).IsEqualTo("EXISTING=unchanged\n");
        await Assert.That(shell.Status).DoesNotContain(directory.Path, StringComparison.Ordinal);
        File.Delete(existing);
        await Assert.That(await shell.Publisher.PrepareBundleAsync()).IsEqualTo(DesktopPreparationOutcome.Prepared);
        var saved = await shell.Publisher.SaveBundleAsync();
        await Assert.That(saved!.Succeeded).IsTrue();
        await Assert.That(File.Exists(Path.Combine(directory.Path, "service.json"))).IsTrue();
        await Assert.That(File.Exists(existing)).IsTrue();
        await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
    }

    [Test]
    public async Task EditingDuringBundlePublicationCancelsAndFencesItsResult()
    {
        using var directory = new TemporaryDirectory();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = DesktopTestContext.Root((_, _, _) =>
            Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified()), directory.Path, protectedOutputAvailable: true,
            async (artifacts, output, observe, cancellation) =>
            {
                started.SetResult();
                await finish.Task;
                return await ProtectedArtifactBundlePublisher.PublishAsync(new ProtectedArtifactWriter(),
                    artifacts, output, observe, cancellation);
            });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
        shell.Publisher.SelectArtifact("environment", true);
        await Assert.That(await shell.Publisher.PrepareBundleAsync()).IsEqualTo(DesktopPreparationOutcome.Prepared);
        Task<ProtectedArtifactBundleResult?> pending = shell.Publisher.SaveBundleAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        shell.Workspace.Form!.Fields.Single(item => item.Definition.Id == "name").Text = "Later edit";
        finish.SetResult();
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(result!.Succeeded).IsFalse();
        await Assert.That(shell.Status).IsEqualTo("inputs-changed");
        await Assert.That(File.Exists(Path.Combine(directory.Path, "service.json"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(directory.Path, "service.env"))).IsFalse();
        await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
    }

    [Test]
    public async Task PublisherIoFailureClearsBusyStateWithoutShowingPrivatePath()
    {
        string privatePath = "/synthetic/private/output";
        using var shell = DesktopTestContext.Root((_, _, _) =>
            Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified()), Path.GetTempPath(), protectedOutputAvailable: true,
            (_, _, _, _) => throw new IOException(privatePath));
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
        await Assert.That(await shell.Publisher.PrepareBundleAsync()).IsEqualTo(DesktopPreparationOutcome.Prepared);
        await Assert.That(await shell.Publisher.SaveBundleAsync()).IsNull();
        await Assert.That(shell.Status).IsEqualTo("bundle-save-blocked:IoFailure");
        await Assert.That(shell.Status).DoesNotContain(privatePath, StringComparison.Ordinal);
        await Assert.That(shell.Publisher.IsSaving).IsFalse();
        await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task GuidedControlsExposeImportBundleAndProtectedCapability()
    {
        var result = await InWindow(window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            EnterReview(window, import: true);
            return (import: window.GetNamedControl<Button>("Import").IsVisible,
                bundle: window.GetNamedControl<Button>("PrepareSelection").IsVisible,
                capability: window.GetNamedControl<TextBlock>("ProtectedCapability").Text,
                selections: window.GetNamedControl<ItemsControl>("ArtifactSelections").ItemCount,
                saveEnabled: window.GetNamedControl<Button>("SaveSelection").IsEffectivelyEnabled,
                available: shell.Publisher.ProtectedSaveAvailable);
        });
        await Assert.That(result.import).IsTrue();
        await Assert.That(result.bundle).IsTrue();
        await Assert.That(result.capability).IsNotNull();
        await Assert.That(result.selections).IsGreaterThan(0);
        await Assert.That(result.saveEnabled).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task RenderedComparisonDefaultsToReviewAndExposesNamedDeliberateAdoption()
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            EnterReview(window, import: true);
            ComboBox? purpose = window.FindNamedControl<ComboBox>("ImportPurpose");
            bool compared = (await shell.Workspace.Form!.CompareAsync("config",
                _ => Task.FromResult<ReadOnlyMemory<byte>>("""{"name":"private-comparison-sentinel"}"""u8.ToArray()))
                ).Succeeded;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Control? review = window.FindNamedControl<Control>("ImportComparison");
            Button? fill = review?.GetLogicalDescendants().OfType<Button>().SingleOrDefault(button => button.Name == "FillImportFields");
            Button? discard = review?.GetLogicalDescendants().OfType<Button>().SingleOrDefault(button => button.Name == "ClearImportComparison");
            bool leaked = review?.GetLogicalDescendants().OfType<TextBlock>().Any(block =>
                block.Text?.Contains("private-comparison-sentinel", StringComparison.Ordinal) == true) == true;
            return (defaultCompare: purpose?.SelectedIndex == 0, compared,
                visible: review?.IsVisible == true, fillNamed: fill is not null &&
                    !string.IsNullOrWhiteSpace(AutomationProperties.GetName(fill)) && fill.Command is not null,
                discardNamed: discard is not null && !string.IsNullOrWhiteSpace(AutomationProperties.GetName(discard)) &&
                    discard.Command is not null, leaked);
        });
        await Assert.That(result.defaultCompare).IsTrue();
        await Assert.That(result.compared).IsTrue();
        await Assert.That(result.visible).IsTrue();
        await Assert.That(result.fillNamed).IsTrue();
        await Assert.That(result.discardNamed).IsTrue();
        await Assert.That(result.leaked).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task RenderedComparisonPagesBlockingFindingsWithoutRenderingPrivateMapKeys()
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(ViewModels.DefinitionEditingTests.Definition().CanonicalBytes);
            EnterReview(window, import: true);
            byte[] input = JsonSerializer.SerializeToUtf8Bytes(new
            {
                named = Enumerable.Range(0, 70).ToDictionary(index => "private-entry-" + index, _ => 0)
            });
            bool compared = await shell.ImportReview.CompareAsync(_ => Task.FromResult<ReadOnlyMemory<byte>>(input));
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var review = window.GetNamedControl<StackPanel>("ImportComparison");
            var items = review.GetLogicalDescendants().OfType<ItemsControl>().Single();
            int firstPage = items.ItemCount;
            bool blocked = review.GetLogicalDescendants().OfType<TextBlock>().Any(block =>
                block.Classes.Contains("blocking") && block.Foreground is Avalonia.Media.ISolidColorBrush brush &&
                brush.Color.R > brush.Color.G);
            Button next = review.GetLogicalDescendants().OfType<Button>().Single(button =>
                ReferenceEquals(button.Command, shell.ImportReview.NextImportPageCommand));
            next.Command!.Execute(null);
            window.UpdateLayout();
            int secondPage = items.ItemCount;
            bool previousEnabled = shell.ImportReview.PreviousImportPageCommand.CanExecute(null);
            bool leaked = review.GetLogicalDescendants().OfType<TextBlock>().Any(block =>
                block.Text?.Contains("private-entry-", StringComparison.Ordinal) == true);
            shell.ImportReview.ClearImportComparisonCommand.Execute(null);
            window.UpdateLayout();
            return (compared, firstPage, secondPage, blocked, previousEnabled, leaked,
                retired: !review.IsVisible && items.ItemCount == 0);
        });
        await Assert.That(result.compared).IsTrue();
        await Assert.That(result.firstPage).IsEqualTo(32);
        await Assert.That(result.secondPage).IsEqualTo(32);
        await Assert.That(result.blocked).IsTrue();
        await Assert.That(result.previousEnabled).IsTrue();
        await Assert.That(result.leaked).IsFalse();
        await Assert.That(result.retired).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task RenderedImportRefreshesMaskedFieldWithoutDisplayingPrivateAnswer()
    {
        string marker = "Synthetic-" + Guid.CreateVersion7().ToString("N");
        byte[] content = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { owner = new { name = marker } }));
        var result = await InWindow(window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            bool imported = shell.ImportReview.ImportAsync(_ => Task.FromResult<ReadOnlyMemory<byte>>(content))
                .GetAwaiter().GetResult();
            Dispatcher.UIThread.RunJobs();
            return (success: imported, masked: Input<TextBox>(window, "Owner name").PasswordChar != '\0',
                displayed: Input<TextBox>(window, "Owner name").Text == marker,
                machineStatus: shell.Status,
                statusText: window.GetNamedControl<TextBlock>("Status").Text ?? string.Empty);
        });
        CryptographicOperations.ZeroMemory(content);
        await Assert.That(result.machineStatus).IsEqualTo("import-ready");
        await Assert.That(string.IsNullOrWhiteSpace(result.statusText)).IsFalse();
        await Assert.That(result.statusText).IsNotEqualTo("import-ready");
        await Assert.That(result.success).IsTrue();
        await Assert.That(result.masked).IsTrue();
        await Assert.That(result.displayed).IsTrue();
        await Assert.That(result.statusText).DoesNotContain(marker, StringComparison.Ordinal);
    }

    private static DesktopShellViewModel Shell(
        Func<string, ReadOnlyMemory<byte>, CancellationToken, Task<ProtectedArtifactCommitResult>>? save = null) =>
        DesktopTestContext.Root(save ?? ((_, _, _) => Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified())),
            Path.GetTempPath(), protectedOutputAvailable: true);

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("configurator-desktop-bundle-").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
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
            if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes(source.ToJsonString())))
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
                .Single(button => ReferenceEquals(button.Command, settings.SupplyCommand)));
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
        });
        await Assert.That(result.typed).IsTrue();
        await Assert.That(result.masked).IsTrue();
        await Assert.That(result.answer).IsEqualTo("[]");
    }

    private static bool RenderedField(MainWindow window, string title) =>
        window.GetLogicalDescendants().OfType<StackPanel>().Any(control =>
            control.DataContext is FieldViewModel field && field.Title == title && control.IsEffectivelyVisible);

    private static T Input<T>(MainWindow window, string title) where T : Control
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        return window.GetLogicalDescendants().OfType<T>().Single(control => AutomationProperties.GetName(control) == title);
    }
    private static void EnterReview(MainWindow window, bool import = false)
    {
        window.GetNamedControl<SukiUI.Controls.SukiSideMenu>("StageRail").SelectedItem =
                    window.GetNamedControl<SukiUI.Controls.SukiSideMenuItem>("ReviewStage");
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        if (import)
        {
            window.GetNamedControl<Expander>("OptionalImport").IsExpanded = true;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }
    }
    private static void ClickFieldAction(MainWindow window, System.Windows.Input.ICommand command)
    {
        MenuItem header = window.GetLogicalDescendants().OfType<MenuItem>().Single(item =>
            item.Items.OfType<MenuItem>().Any(action => ReferenceEquals(action.Command, command)));
        header.IsSubMenuOpen = true;
        Dispatcher.UIThread.RunJobs();
        MenuItem action = header.Items.OfType<MenuItem>().Single(item => ReferenceEquals(item.Command, command));
        if (!action.IsEffectivelyEnabled || !command.CanExecute(action.CommandParameter))
            throw new InvalidOperationException("field-action-disabled");
        action.Focus();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(Button button)
    {
        var command = button.Command ?? throw new InvalidOperationException("action-unbound");
        if (button.IsEffectivelyEnabled && command.CanExecute(button.CommandParameter))
        {
            button.Focus();
            command.Execute(button.CommandParameter);
        }
    }

    private static Task<T> InWindow<T>(Func<MainWindow, T> action) =>
        InWindowAsync(window => Task.FromResult(action(window)));

    private static Task CompletePreparationAsync(DesktopShellViewModel shell) =>
        (shell.Publisher.PrepareSelectionCommand.ExecutionTask ?? throw new InvalidOperationException("prepare-command-not-started"))
            .WaitAsync(TimeSpan.FromSeconds(10));

    private static async Task<T> InWindowAsync<T>(Func<MainWindow, Task<T>> action)
    {
        return await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = Shell();
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
            var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                return await action(window);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
    }

    [Test]
    [NotInParallel]
    public async Task RealCloseControlsRemainReachableAndForceCloseFencesLateResults()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            var clock = new DesktopCloseLifecycleTests.CloseClock();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ReadOnlyMemory<byte> borrowed = default;
            using var shell = DesktopTestContext.Root(save: async (_, bytes, _) =>
            {
                borrowed = bytes;
                entered.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
                return ProtectedArtifactCommitResult.InstalledUnverified().WithCleanupFailure();
            }, protectedOutputAvailable: true, timeProvider: clock);
            var window = new MainWindow { DataContext = shell, Width = 600, Height = 540 };
            int closeCount = 0;
            window.Closed += (_, _) => { closeCount++; closed.TrySetResult(); };
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition());
                shell.Publisher.ArtifactId = "environment";
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                await shell.Publisher.PrepareAsync();
                Task saving = shell.Publisher.SaveAsync();
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Task decision = DesktopCloseLifecycleTests.DecisionSignal(shell);
                window.Close();
                clock.Advance(TimeSpan.FromSeconds(2));
                await decision.WaitAsync(TimeSpan.FromSeconds(10));
                window.UpdateLayout();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var stay = window.GetNamedControl<Button>("StayOpen");
                var force = window.GetNamedControl<Button>("ForceClose");
                bool reachable = stay.IsEffectivelyVisible && stay.IsEffectivelyEnabled &&
                    force.IsEffectivelyVisible && force.IsEffectivelyEnabled &&
                    ReferenceEquals(stay.Command, shell.StayOpenCommand) &&
                    ReferenceEquals(force.Command, shell.ForceCloseCommand) &&
                    !string.IsNullOrWhiteSpace(AutomationProperties.GetName(stay)) &&
                    !string.IsNullOrWhiteSpace(AutomationProperties.GetName(force)) &&
                    !string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(stay)) &&
                    !string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(force)) && stay.Focus() && stay.IsFocused;
                bool heldOpen = window.IsVisible && !closed.Task.IsCompleted && !shell.ActiveCompletion.IsCompleted;
                Click(stay);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                bool stayed = window.IsVisible && !shell.IsClosing && shell.IsBusy;
                decision = DesktopCloseLifecycleTests.DecisionSignal(shell);
                window.Close();
                clock.Advance(TimeSpan.FromSeconds(2));
                await decision.WaitAsync(TimeSpan.FromSeconds(10));
                Click(force);
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
                bool retained = !shell.ActiveCompletion.IsCompleted &&
                    borrowed.Span.SequenceEqual("NAME=Example service\n"u8);
                release.TrySetResult();
                await saving.WaitAsync(TimeSpan.FromSeconds(10));
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                return (reachable, heldOpen, stayed, retained, closeCount,
                    detached: window.DataContext is null && shell.Workspace.Form is null && !window.IsVisible,
                    cleared: borrowed.ToArray().All(value => value == 0),
                    installed: shell.Publisher.PublicationHistory.Single().Outcomes.Single().Result!.InstallationEstablished);
            }
            finally
            {
                release.TrySetResult();
                await shell.ActiveCompletion.WaitAsync(TimeSpan.FromSeconds(10));
                window.Close();
            }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(observed.reachable && observed.heldOpen && observed.stayed && observed.retained).IsTrue();
        await Assert.That(observed.closeCount).IsEqualTo(1);
        await Assert.That(observed.detached && observed.cleared && observed.installed).IsTrue();
    }

    internal static byte[] Definition(long revision = 1) => Encoding.UTF8.GetBytes(
        """
        {
          "schemaVersion":"0.0.1","profile":"bounded-v0.0.1","familyId":"69cdb122-41d2-4fab-9b82-7929a889c726",
          "revision":REVISION,"project":{"id":"example.service","name":"Example setup","publisher":"example"},
          "applicationVersions":["1.0"],"entryPoints":["setup"],"locales":["en"],
          "requiredCapabilities":["environment.docker-run","predicate.root","projection.copy","projection.list","projection.object",
            "schema.array","schema.boolean","schema.bounds","schema.enum","schema.integer","schema.notBlank",
            "schema.number","schema.object","schema.string","values.initial"],
          "configuration":{"type":"object","additionalProperties":false,"required":["name"],
            "x-configurator":{"sensitivity":"public"},"properties":{
              "name":{"type":"string","title":"Service name",
                "x-configurator":{"initialValue":"Example service","notBlank":true,"sensitivity":"public","detail":"basic"}},
              "mode":{"type":"string","title":"Mode","enum":["local","remote"],"description":"Remote mode needs a declared port.",
                "x-configurator":{"initialValue":"local","sensitivity":"public","detail":"basic"}},
              "enabled":{"type":"boolean","title":"Enabled","x-configurator":{"initialValue":true,"sensitivity":"public","detail":"standard"}},
              "port":{"type":"integer","title":"Port","minimum":1,"maximum":65535,
                "x-configurator":{"initialValue":443,"sensitivity":"public","detail":"standard",
                  "applicableWhen":{"op":"equals","reference":{"scope":"root","path":"/mode"},"value":"remote"}}},
              "ratio":{"type":"number","title":"Ratio","x-configurator":{"initialValue":1,"sensitivity":"public","detail":"standard"}},
              "owner":{"type":"object","title":"Owner","additionalProperties":false,
                "x-configurator":{"sensitivity":"public","detail":"standard"},"properties":{
                  "name":{"type":"string","title":"Owner name","x-configurator":{"sensitivity":"sensitive","detail":"standard"}},
                  "age":{"type":"integer","title":"Owner age","x-configurator":{"sensitivity":"public","detail":"standard"}}}},
              "hosts":{"type":"array","items":{"type":"string","x-configurator":{"sensitivity":"public"}},
                "title":"Hosts","maxItems":3,"x-configurator":{"sensitivity":"public","detail":"standard"}},
              "note":{"type":"string","title":"Advanced note","maxLength":8,"x-configurator":{"sensitivity":"public","detail":"advanced"}}
            }},
          "artifacts":[
            {"id":"config","format":"json","fileName":"service.json","targetUpdateMode":"create","restartRequirement":"process",
              "projection":{"op":"object","members":{"name":{"op":"copy","reference":{"scope":"root","path":"/name"}},
                "owner":{"op":"copy","reference":{"scope":"root","path":"/owner"}},"hosts":{"op":"copy","reference":{"scope":"root","path":"/hosts"}}}}},
            {"id":"environment","format":"dotenv","fileName":"service.env","surface":"process-environment","environmentDialect":"docker-run","targetUpdateMode":"create","restartRequirement":"process",
              "projection":{"op":"object","members":{"NAME":{"op":"copy","reference":{"scope":"root","path":"/name"}}}}},
            {"id":"yaml","format":"yaml","fileName":"service.yaml","targetUpdateMode":"replace","restartRequirement":"none",
              "projection":{"op":"object","members":{"name":{"op":"copy","reference":{"scope":"root","path":"/name"}}}}},
            {"id":"notes","format":"markdown","fileName":"notes.md","targetUpdateMode":"generationOnly","restartRequirement":"none",
              "projection":{"op":"list","items":[{"op":"copy","reference":{"scope":"root","path":"/name"}}]}}
          ]
        }
        """.Replace("REVISION", revision.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));

    internal static byte[] DefinitionWithExperiences(bool includeArabic = false, long revision = 2)
    {
        JsonObject source = JsonNode.Parse(Definition(revision))!.AsObject();
        if (includeArabic)
        {
            source["locales"] = new JsonArray("ar", "en");
            source["localization"] = JsonNode.Parse("""
                {"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}}
                """);
        }
        source["presentation"] = JsonNode.Parse("""
            {"defaultJourney":"deployment","navigation":"sections",
             "sections":[{"id":"service","title":"Service settings","pointers":["/name","/mode","/enabled","/port","/ratio","/owner","/hosts","/note"]}],
             "journeys":[
               {"id":"deployment","title":"Prepare deployment","sections":["service"]},
               {"id":"inspection","title":"Inspect all settings","sections":["service"]}]}
            """);
        return Encoding.UTF8.GetBytes(source.ToJsonString());
    }
}
