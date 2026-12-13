namespace Configurator.Desktop.Tests.ViewModels;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Configurator.Core.Definitions;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.Views.Panels;
using Configurator.Presentation;

internal sealed partial class FieldViewModelTests
{
    private static readonly string[] PublicBooleanLabels = ["Not supplied", "Yes", "No"];

    [Test]
    public async Task ReadonlyNullableFieldDoesNotOfferNullOrReset()
    {
        using var form = Form("""
            {"value":{"title":"Fixed","type":["integer","null"],"readOnly":true,
             "x-configurator":{"sensitivity":"public","initialValue":4}}}
            """, ["projection.literal", "schema.integer", "schema.nullable", "schema.object", "values.initial"]);
        using var factory = new FormFieldFactory();
        var field = factory.Create(form).Single();
        await Assert.That(field.SetNullCommand.CanExecute(null)).IsFalse();
        await Assert.That(field.ResetCommand.CanExecute(null)).IsFalse();
    }

    [Test]
    public async Task OptionalAdvancedSecretDoesNotOpenBecauseItIsProtected()
    {
        using var form = Form("""
            {"token":{"title":"Token","type":"string","x-configurator":{"sensitivity":"secret","detail":"advanced",
             "guidance":{"instructions":"Acquire a token only if this optional integration is needed."}}}}
            """, ["projection.literal", "schema.object", "schema.string"]);
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            await Assert.That(fields.Single().IsVisible).IsFalse();
            await Assert.That(fields.Single().RequiresMasking).IsTrue();
            long revision = form.InputRevision;
            form.SetAllSectionsExpanded(expanded: true);
            await Assert.That(fields.Single().IsVisible).IsTrue();
            form.SetAllSectionsExpanded(expanded: false);
            await Assert.That(fields.Single().IsVisible).IsFalse();
            await Assert.That(form.Snapshot().Values.ContainsKey("token")).IsFalse();
            await Assert.That(form.InputRevision).IsEqualTo(revision);
        }
        finally { Dispose(fields); }
    }

    [Test]
    public async Task EmptyEnumSelectionSurvivesRefreshAndClearMeansOmission()
    {
        using var form = Form("""
            {"value":{"title":"Value","type":"string","enum":["","other"],"x-configurator":{"sensitivity":"public","detail":"standard"}}}
            """, ["projection.literal", "schema.enum", "schema.object", "schema.string"]);
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            var field = (EnumFieldViewModel)fields.Single();
            long before = form.InputRevision;
            form.SetAllSectionsExpanded(expanded: true);
            factory.Refresh();
            await Assert.That(form.InputRevision).IsEqualTo(before);
            await Assert.That(form.Snapshot().Values.ContainsKey("value")).IsFalse();
            field.SelectedIndex = 2;
            field.SelectedIndex = 1;
            await Assert.That(form.Snapshot().Values["value"].GetRawText()).IsEqualTo("\"\"");
            before = form.InputRevision;
            form.SetAllSectionsExpanded(expanded: false);
            factory.Refresh();
            await Assert.That(form.InputRevision).IsEqualTo(before);
            field.ClearCommand.Execute(null);
            await Assert.That(form.Snapshot().Values.ContainsKey("value")).IsFalse();
        }
        finally { Dispose(fields); }
    }

    [Test]
    public async Task DefaultEmptyStringAndErasedStringRemainSuppliedUntilClear()
    {
        using var form = Form("""
            {"value":{"title":"Value","type":"string","x-configurator":{"sensitivity":"public","detail":"standard","initialValue":""}}}
            """, ["projection.literal", "schema.object", "schema.string", "values.initial"]);
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            FieldViewModel field = fields.Single();
            long before = form.InputRevision;
            form.SetAllSectionsExpanded(expanded: true);
            factory.Refresh();
            await Assert.That(form.InputRevision).IsEqualTo(before);
            await Assert.That(form.Validate().TryGetEffectiveValue(DefinitionPath.Parse("/value"), out var initialized)).IsTrue();
            await Assert.That(initialized.GetRawText()).IsEqualTo("\"\"");
            await Assert.That(form.Snapshot().Values.ContainsKey("value")).IsFalse();
            field.Text = "erase";
            field.Text = "";
            await Assert.That(form.Snapshot().Values["value"].GetRawText()).IsEqualTo("\"\"");
            field.ClearCommand.Execute(null);
            await Assert.That(form.Snapshot().Values.ContainsKey("value")).IsFalse();
        }
        finally { Dispose(fields); }
    }

    [Test]
    public async Task FactoryProjectsEveryDeclaredType()
    {
        using var form = Form();
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            await Assert.That(fields.Select(field => field.GetType()).ToArray()).IsEquivalentTo(
                new[] { typeof(StringFieldViewModel), typeof(EnumFieldViewModel), typeof(BooleanFieldViewModel),
                    typeof(NumericFieldViewModel), typeof(NumericFieldViewModel), typeof(ObjectFieldViewModel),
                    typeof(ListFieldViewModel), typeof(StringFieldViewModel) });
        }
        finally { Dispose(fields); }
    }

    [Test]
    [Arguments("string", false)]
    [Arguments("string", true)]
    [Arguments("boolean", false)]
    [Arguments("integer", false)]
    [Arguments("number", false)]
    public async Task EveryNonPublicScalarMasksAndSuppressesChoiceDisclosure(string type, bool hasChoices)
    {
        string extra = hasChoices ? ""","enum":["synthetic-private-choice","other"]""" : "";
        using var form = Form($$$"""
            {"value":{"title":"Protected","description":"Declared help","type":"{{{type}}}",
             "x-configurator":{"sensitivity":"sensitive","detail":"standard"}{{{extra}}}}}
            """, hasChoices
                ? ["projection.literal", "schema.enum", "schema.object", "schema.string"]
                : new[] { "projection.literal", "schema." + type, "schema.object" }.Order(StringComparer.Ordinal).ToArray());
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            var field = fields.Single();
            field.Text = "synthetic-private-answer";
            await Assert.That(field.RequiresMasking).IsTrue();
            await Assert.That(field.PasswordChar).IsEqualTo('●');
            await Assert.That(field.Name).IsEqualTo("Protected");
            await Assert.That(field.HelpText.Contains("synthetic-private", StringComparison.Ordinal)).IsFalse();
            if (field is EnumFieldViewModel choice)
            {
                await Assert.That(choice.Choices.Count).IsEqualTo(0);
                await Assert.That(choice.SelectedIndex).IsEqualTo(-1);
            }
            if (field is BooleanFieldViewModel boolean)
                await Assert.That(boolean.Value).IsNull();
        }
        finally { Dispose(fields); }
    }

    [Test]
    [NotInParallel]
    public async Task PublicBooleanUsesExplicitChoicesWhileProtectedBooleanStaysMasked()
    {
        var result = await DesktopHeadless.Session.Dispatch(() =>
        {
            using var form = Form("""
                {"public":{"title":"Public choice","type":"boolean","x-configurator":{"sensitivity":"public","detail":"basic"}},
                 "protected":{"title":"Protected choice","type":"boolean","x-configurator":{"sensitivity":"sensitive","detail":"basic"}}}
                """, ["projection.literal", "schema.boolean", "schema.object"]);
            using var factory = new FormFieldFactory();
            var fields = factory.Create(form);
            var publicChoice = (BooleanFieldViewModel)fields.Single(field => field.Id == "public");
            var protectedChoice = (BooleanFieldViewModel)fields.Single(field => field.Id == "protected");
            var window = new Window { Content = new ItemsControl { ItemsSource = fields } };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                ComboBox choice = window.GetLogicalDescendants().OfType<ComboBox>()
                    .Single(control => ReferenceEquals(objA: control.DataContext, objB: publicChoice));
                string[] labels = choice.Items.Cast<object>().Select(item => item.ToString() ?? "").ToArray();
                choice.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();
                bool yes = form.Snapshot().Values["public"].GetBoolean();
                choice.SelectedIndex = 2;
                Dispatcher.UIThread.RunJobs();
                bool no = !form.Snapshot().Values["public"].GetBoolean();
                choice.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();
                TextBox protectedInput = window.GetLogicalDescendants().OfType<TextBox>()
                    .Single(control => ReferenceEquals(objA: control.DataContext, objB: protectedChoice));
                bool protectedChoices = window.GetLogicalDescendants().OfType<ComboBox>()
                    .Any(control => ReferenceEquals(objA: control.DataContext, objB: protectedChoice) &&
                        (control.IsEffectivelyVisible || control.Items.Cast<object>().Any()));
                return (labels, yes, no,
                    omitted: !form.Snapshot().Values.ContainsKey("public"),
                    protectedChoices, masked: protectedInput.PasswordChar == '●');
            }
            finally { window.Close(); Dispose(fields); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: false);
        await Assert.That(result.labels).IsEquivalentTo(PublicBooleanLabels);
        await Assert.That(result.yes).IsTrue();
        await Assert.That(result.no).IsTrue();
        await Assert.That(result.omitted).IsTrue();
        await Assert.That(result.protectedChoices).IsFalse();
        await Assert.That(result.masked).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task OrdinaryStringsDoNotMountSecretActionsAndSecondaryActionsUseAMenu()
    {
        var result = await DesktopHeadless.Session.Dispatch(() =>
        {
            using var form = Form("""
                {"value":{"title":"Value","type":["string","null"],
                 "x-configurator":{"sensitivity":"public","detail":"basic","initialValue":"initial","suggestedValue":"suggested"}}}
                """, ["projection.literal", "schema.nullable", "schema.object", "schema.string", "values.initial", "values.suggested"]);
            using var factory = new FormFieldFactory();
            var field = factory.Create(form).Single();
            var window = new Window { Content = new ContentControl { Content = field } };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                string[] actions = window.GetLogicalDescendants().OfType<MenuItem>()
                    .Select(item => item.Header?.ToString() ?? "").ToArray();
                return (
                    secretActions: window.GetLogicalDescendants().OfType<SecretActionsView>()
                        .Any(control => control.IsEffectivelyVisible),
                    actions);
            }
            finally { window.Close(); field.Dispose(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: false);
        await Assert.That(result.secretActions).IsFalse();
        await Assert.That(result.actions).Contains("_Clear");
        await Assert.That(result.actions).Contains("_Use suggestion");
        await Assert.That(result.actions).Contains("_Reset");
        await Assert.That(result.actions).Contains("Supply _null");
    }

    [Test]
    public async Task ScalarEditsImportsAndActionsSynchronizeBothDirections()
    {
        using var form = Form("""
            {"value":{"title":"Value","type":"integer","minimum":1,"maximum":9,
             "x-configurator":{"sensitivity":"public","detail":"standard","suggestedValue":4}}}
            """, ["projection.literal", "schema.bounds", "schema.integer", "schema.object", "values.suggested"]);
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            var field = fields.Single();
            field.Text = "3";
            await Assert.That(form.Fields.Single().Text).IsEqualTo("3");
            form.Fields.Single().Text = "7";
            await Assert.That(field.Text).IsEqualTo("7");
            field.ApplySuggestionCommand.Execute(null);
            await Assert.That(form.Fields.Single().Text).IsEqualTo("4");
            field.ClearCommand.Execute(null);
            await Assert.That(form.Fields.Single().Text).IsEmpty();
            await Assert.That(((NumericFieldViewModel)field).Minimum).IsEqualTo(1m);
            await Assert.That(((NumericFieldViewModel)field).Maximum).IsEqualTo(9m);
            await Assert.That(string.Join(",", System.Text.RegularExpressions.Regex.Matches(
                input: field.ConstraintsSummary, pattern: "[0-9]+").Select(match => match.Value))).IsEqualTo("1,9");
            field.RequestFocus();
            await Assert.That(field.FocusRequestVersion > 0).IsTrue();
        }
        finally { Dispose(fields); }
    }

    [Test]
    public async Task ExpansionRestoresAuthoredDefaultsAndKeepsActiveCorrectionsReachable()
    {
        using var form = Form();
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            var note = fields.Single(field => field.Id == "note");
            await Assert.That(note.IsVisible).IsFalse();
            await Assert.That(fields.Single(field => field.Id == "mode").IsVisible).IsTrue();
            await Assert.That(fields.Single(field => field.Id == "owner").IsVisible).IsTrue();
            form.GetFieldEditor("note").Input.Text = "too-long-note";
            factory.Refresh();
            await Assert.That(note.HasError).IsTrue();
            await Assert.That(note.IsVisible).IsTrue();
            await Assert.That(note.ErrorText.Contains("too-long-note", StringComparison.Ordinal)).IsFalse();
            note.ClearCommand.Execute(null);
            await Assert.That(note.HasError).IsFalse();
            long revision = form.InputRevision;
            form.SetAllSectionsExpanded(expanded: true);
            await Assert.That(note.IsVisible).IsTrue();
            form.SetAllSectionsExpanded(expanded: false);
            await Assert.That(note.IsVisible).IsFalse();
            await Assert.That(form.InputRevision).IsEqualTo(revision);
            await Assert.That(ReferenceEquals(objA: note, objB: fields.Single(field => field.Id == "note"))).IsTrue();
        }
        finally { Dispose(fields); }
    }

    [Test]
    public async Task DisposalDetachesInputAndPreventsRetiredEdits()
    {
        using var form = Form();
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        var name = fields.Single(field => field.Id == "name");
        Dispose(fields);
        form.Fields[0].Text = "later";
        name.Text = "retired";
        name.ClearCommand.Execute(null);
        await Assert.That(form.Fields[0].Text).IsEqualTo("later");
    }

    [Test]
    public async Task OptionalEssentialFieldStaysVisibleAndReportsStringBounds()
    {
        using var form = Form("""
            {"note":{"title":"Note","type":"string","minLength":1,"maxLength":8,
             "x-configurator":{"sensitivity":"public","detail":"basic"}}}
            """, ["projection.literal", "schema.bounds", "schema.object", "schema.string"]);
        using var factory = new FormFieldFactory();
        var fields = factory.Create(form);
        try
        {
            var note = fields.Single();
            await Assert.That(note.IsVisible).IsTrue();
            await Assert.That(string.Join(",", System.Text.RegularExpressions.Regex.Matches(
                input: note.ConstraintsSummary, pattern: "[0-9]+").Select(match => match.Value))).IsEqualTo("1,8");
        }
        finally { Dispose(fields); }
    }

    [Test]
    [NotInParallel]
    public async Task CompiledTemplatesRecursivelyMaskAllScalarsAndSynchronizeActualControls()
    {
        var result = await DesktopHeadless.Session.Dispatch(() =>
        {
            using var form = Form("""
                {"settings":{"title":"Settings","type":"object","additionalProperties":false,
                 "x-configurator":{"sensitivity":"secret","detail":"standard"},"properties":{
                   "name":{"title":"Name","type":"string","x-configurator":{"sensitivity":"public","detail":"standard"}},
                   "mode":{"title":"Mode","type":"string","enum":["synthetic-choice","other"],"x-configurator":{"sensitivity":"public","detail":"standard"}},
                   "enabled":{"title":"Enabled","type":"boolean","x-configurator":{"sensitivity":"public","detail":"standard"}},
                   "count":{"title":"Count","type":"integer","x-configurator":{"sensitivity":"public","detail":"standard"}},
                   "ratio":{"title":"Ratio","type":"number","x-configurator":{"sensitivity":"public","detail":"standard"}},
                   "aliases":{"title":"Aliases","type":"array","items":{"type":"string","x-configurator":{"sensitivity":"public"}},
                     "x-configurator":{"sensitivity":"public","detail":"standard"}}}}}
                """, ["projection.literal", "schema.array", "schema.boolean", "schema.enum", "schema.integer", "schema.number", "schema.object", "schema.string"]);
            form.Fields.Single().Text = """
                {"name":"synthetic-answer","mode":"synthetic-choice","enabled":true,"count":42,"ratio":0.5}
                """;
            using var factory = new FormFieldFactory();
            var fields = factory.Create(form);
            var window = new Window { Content = new ContentControl { Content = fields.Single() } };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var inputs = window.GetLogicalDescendants().OfType<TextBox>().Where(control => control.IsEffectivelyVisible).ToArray();
                bool masked = inputs.Length == 5 && inputs.All(control => control.PasswordChar == '●');
                bool named = inputs.All(control => !string.IsNullOrEmpty(AutomationProperties.GetName(control)) &&
                    !(AutomationProperties.GetHelpText(control) ?? "").Contains("synthetic", StringComparison.Ordinal));
                bool choicesHidden = window.GetLogicalDescendants().OfType<ComboBox>()
                    .All(control => !control.IsEffectivelyVisible && !control.Items.Cast<object>().Any());
                inputs.Single(control => AutomationProperties.GetName(control) == "Count").Text = "43";
                Dispatcher.UIThread.RunJobs();
                using var changed = JsonDocument.Parse(form.Fields.Single().Text);
                bool synchronized = changed.RootElement.GetProperty("count").GetInt32() == 43;
                var list = (ListFieldViewModel)((ObjectFieldViewModel)fields.Single()).Children.Single(field => field.Id == "aliases");
                list.AddItemCommand.Execute(null);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var row = window.GetLogicalDescendants().OfType<TextBox>().Single(control => AutomationProperties.GetName(control) == "Aliases item");
                list.RequestFocus();
                Dispatcher.UIThread.RunJobs();
                bool focus = row.IsFocused;
                row.Text = "synthetic-alias";
                Dispatcher.UIThread.RunJobs();
                bool recursive = row.PasswordChar == '●' && form.Fields.Single().Text.Contains("synthetic-alias", StringComparison.Ordinal);
                // Erasing a supplied string is distinct from explicit omission.
                list.Items.Single().Text = "";
                using var cleared = JsonDocument.Parse(form.Fields.Single().Text);
                recursive &= cleared.RootElement.GetProperty("aliases")[0].GetString() is { Length: 0 };
                var add = window.GetLogicalDescendants().OfType<Button>()
                    .Single(control => AutomationProperties.GetName(control) == "Add item to Aliases");
                bool actionNames = window.GetLogicalDescendants().OfType<MenuItem>()
                    .Any(control => AutomationProperties.GetName(control) == "Remove item from Aliases") &&
                    window.GetLogicalDescendants().OfType<MenuItem>()
                    .Any(control => AutomationProperties.GetName(control) == "Clear Settings");
                list.RemoveItemCommand.Execute(list.Items.Single());
                Dispatcher.UIThread.RunJobs();
                focus &= add.IsFocused;
                fields.Single().ClearCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                focus &= add.IsFocused;
                return (masked, named, choicesHidden, synchronized, recursive, actionNames, focus);
            }
            finally { window.Close(); Dispose(fields); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: false);
        await Assert.That(result.masked).IsTrue();
        await Assert.That(result.named).IsTrue();
        await Assert.That(result.choicesHidden).IsTrue();
        await Assert.That(result.synchronized).IsTrue();
        await Assert.That(result.recursive).IsTrue();
        await Assert.That(result.actionNames).IsTrue();
        await Assert.That(result.focus).IsTrue();
    }

    private static DefinitionFormModel Form(string? properties = null, string[]? capabilities = null)
    {
        JsonObject source = JsonNode.Parse(DesktopApplicationTests.Definition())!.AsObject();
        if (properties is not null)
        {
            source.Remove("presentation");
            source["configuration"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" },
                ["properties"] = JsonNode.Parse(properties)
            };
            source["requiredCapabilities"] = new JsonArray(capabilities!.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
            source["artifacts"] = JsonNode.Parse("""
                [{"id":"config","format":"json","fileName":"config.json","targetUpdateMode":"create","restartRequirement":"process",
                  "projection":{"op":"literal","value":{}}}]
                """);
        }
        return new DefinitionFormModel(DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
    }

    private static void Dispose(IEnumerable<FieldViewModel> fields)
    {
        foreach (var field in fields) field.Dispose();
    }
}
