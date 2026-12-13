namespace Configurator.Desktop.NativeHost;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Configurator.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Windows;

internal static partial class Program
{
    private static async Task DeploymentContextAsync(MainWindow window, DesktopShellViewModel shell, string directory)
    {
        Definition definition = DefinitionSourceCodec.ParseJson(System.Text.Encoding.UTF8.GetBytes("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"54dd865a-e11f-4b54-9fd7-753e05831e8b","revision":1},
             "project":{"id":"native-scope","name":"Native scope"},"applicationVersions":["1"],
             "localization":{"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{
              "/deployment/recipes/0/title":"منفصل","/deployment/recipes/0/scopes/1/title":"لوحة التحكم"}}}},
             "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"required":["recipe","scope","worker","dashboard"],"properties":{
              "recipe":{"type":"string","enum":["split"],"x-configurator":{"sensitivity":"public","initialValue":"split"}},
              "scope":{"type":"string","enum":["all","dashboard"],"x-configurator":{"sensitivity":"public","initialValue":"all"}},
              "worker":{"type":"string","x-configurator":{"sensitivity":"public","initialValue":"synthetic-worker"}},
              "dashboard":{"type":"string","x-configurator":{"sensitivity":"public","initialValue":"synthetic-dashboard"}}}},
             "deployment":{"recipePointer":"/recipe","scopePointer":"/scope","components":[{"id":"worker","title":"Worker"},{"id":"dashboard","title":"Dashboard"}],
              "recipes":[{"id":"split","title":"Split","scopes":[
               {"id":"all","title":"All","componentIds":["worker","dashboard"],"artifactIds":["worker","dashboard"]},
               {"id":"dashboard","title":"Dashboard","componentIds":["dashboard"],"artifactIds":["dashboard"]}]}]},
             "outputs":{
              "worker.json":{"id":"worker","format":"json","consumerIds":["worker"],"bindings":{"/value":{"scope":"root","path":"/worker"}}},
              "dashboard.json":{"id":"dashboard","format":"json","consumerIds":["dashboard"],"bindings":{"/value":{"scope":"root","path":"/dashboard"}}}}}
            """));
        Require(await AdmitNextFixtureAsync(shell, definition.CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true), "deployment-load");
        shell.Workspace.SelectedLocale = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        window.UpdateLayout();
        ComboBox selector = window.GetNamedControl<ComboBox>("ConfigurationContext");
        Require(selector.IsVisible && selector.Focus() && selector.IsFocused, "deployment-selector-focus");
        Require(!string.IsNullOrWhiteSpace(AutomationProperties.GetName(selector)), "deployment-selector-name");
        shell.Publisher.ArtifactId = "worker";
        Require(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true) == DesktopPreparationOutcome.Prepared && shell.Publisher.CanSave, "deployment-prepare");
        long revision = shell.Workspace.Form!.InputRevision;
        selector.SelectedItem = shell.Workspace.ConfigurationChoices.Single(choice => choice.ScopeId == "dashboard");
        Require(shell.Workspace.Form.InputRevision == revision + 1 &&
            shell.Workspace.Form.ConfigurationContext?.ScopeId == "dashboard", "deployment-atomic-binding");
        Require(shell.Publisher.Artifacts.Count == 1 && shell.Publisher.ArtifactId == "dashboard" &&
            !shell.Publisher.CanSave && shell.Publisher.Preparation is null, "deployment-stale-output");
        shell.Publisher.OutputDirectory = directory;
        shell.Publisher.FileName = "deployment-dashboard.json";
        Require(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true) == DesktopPreparationOutcome.Prepared, "deployment-scoped-prepare");
        ProtectedArtifactCommitResult saved = await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true);
        string output = Path.Combine(path1: directory, path2: "deployment-dashboard.json");
        Require(saved.VerificationSucceeded && await File.ReadAllTextAsync(output).ConfigureAwait(continueOnCapturedContext: true) == """{"value":"synthetic-dashboard"}""",
            "deployment-scoped-output");
        Require(OperatingSystem.IsLinux() && File.GetUnixFileMode(output) == (UnixFileMode.UserRead | UnixFileMode.UserWrite),
            "deployment-scoped-permissions");
        selector.SelectedItem = shell.Workspace.ConfigurationChoices.Single(choice => choice.ScopeId == "all");
        Require(shell.Publisher.Artifacts.Count == 2 && shell.Workspace.Form.ConfigurationContext?.ScopeId == "all",
            "deployment-switch-back");
        await CaptureAsync(window, "deployment-context").ConfigureAwait(continueOnCapturedContext: true);
    }

    private static byte[] RootDefinition(string resource)
    {
        using Stream stream = typeof(Program).Assembly.GetManifestResourceStream(resource)
            ?? throw new QualificationException("root-fixture-missing");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        JsonNode source = JsonNode.Parse(System.Text.Encoding.UTF8.GetString(bytes.ToArray()))!;
        source["identity"]!["familyId"] = resource switch
        {
            "Conformance.RootMap" => "fbb85d13-d9b1-4af9-9a96-94885bbab587",
            "Conformance.RootVariant" => "50171829-21dd-436e-af92-d0682a7fc040",
            _ => throw new QualificationException("root-fixture-unknown")
        };
        source["configuration"]!["title"] = "Root settings";
        source["localization"] = JsonNode.Parse("""
            {"defaultLocale":"en","translations":{"ar":{"direction":"rtl",
             "overrides":{"/configuration/title":"إعدادات الجذر"}}}}
            """);
        return DefinitionSourceCodec.ParseJson(System.Text.Encoding.UTF8.GetBytes(source.ToJsonString())).CanonicalBytes.ToArray();
    }

    private static async Task RootMapAsync(MainWindow window, DesktopShellViewModel shell, string directory)
    {
        Require(await AdmitNextFixtureAsync(shell, RootDefinition("Conformance.RootMap")).ConfigureAwait(continueOnCapturedContext: true), "root-map-load");
        shell.Workspace.SelectedLocale = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        ComboBox purpose = window.GetNamedControl<ComboBox>("ImportPurpose");
        Require(purpose.SelectedIndex == shell.ImportReview.ImportPurposeIndex &&
            purpose.SelectedIndex == 0 && purpose.SelectionBoxItem is not null, "root-import-purpose-localized-selection");
        Require(ControlAutomationPeer.CreatePeerForElement((ComboBoxItem)purpose.SelectedItem!).GetName() ==
            shell.ImportReview.ImportPurposes[0],
            "root-import-purpose-localized-caption");
        var root = (RootFieldViewModel)shell.Workspace.Fields.Single();
        var map = (MapFieldViewModel)root.Editor;
        TextBox key = Input<TextBox>(window, map.NewKeyLabel);
        Require(key.Focus() && key.IsFocused, "root-map-key-focus");
        key.Text = "a/b";
        Click(CommandButton(window, map.AddEntryCommand));
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        var first = (EnumFieldViewModel)map.Entries.Single();
        Input<ComboBox>(window, first.Name).SelectedIndex = 2;
        key.Text = "A";
        Click(CommandButton(window, map.AddEntryCommand));
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        var second = (EnumFieldViewModel)map.Entries.Single(entry => entry.Id == "A");
        Input<ComboBox>(window, second.Name).SelectedIndex = 3;
        Click(CommandButton(window, first.SetNullCommand));
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(ReferenceEquals(objA: map.Entries.Single(entry => entry.Id == "a/b"), objB: first), "root-map-stable-entry");
        Require(shell.Workspace.Form!.Snapshot().Values["a/b"].ValueKind == JsonValueKind.Null &&
            shell.Workspace.Form.Snapshot().Values["A"].GetInt32() == 30, "root-map-typed-values");
        shell.Publisher.ArtifactId = "config";
        shell.Publisher.OutputDirectory = directory;
        shell.Publisher.FileName = "native-root-map.json";
        Require(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true) == DesktopPreparationOutcome.Prepared, "root-map-prepare");
        ProtectedArtifactCommitResult saved = await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(saved.VerificationSucceeded &&
            await File.ReadAllTextAsync(Path.Combine(path1: directory, path2: "native-root-map.json")).ConfigureAwait(continueOnCapturedContext: true) == """{"A":30,"a/b":null}""",
            "root-map-protected-output");
        await CaptureAsync(window, "root-map-ready").ConfigureAwait(continueOnCapturedContext: true);
        Click(CommandButton(window, map.ResetCommand));
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(shell.Workspace.Form.Snapshot().Values.Count == 0, "root-map-reset");
        window.GetNamedControl<ComboBox>("ImportPurpose").SelectedIndex = 0;
        window.GetNamedControl<TextBox>("ExistingFilePath").Text = Path.Combine(path1: directory, path2: "native-root-map.json");
        await ActionAsync(window, shell, "Import", () => shell.ImportReview.HasImportComparison && !shell.IsBusy).ConfigureAwait(continueOnCapturedContext: true);
        Require(shell.ImportReview.CanFillImportFields, "root-map-import-adoption-unavailable");
        Click(CommandButton(window, shell.ImportReview.FillImportFieldsCommand));
        await shell.ImportReview.FillImportFieldsCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(shell.Workspace.Form.Snapshot().Values["a/b"].ValueKind == JsonValueKind.Null &&
            shell.Workspace.Form.Snapshot().Values["A"].GetInt32() == 30 &&
            map.Entries.Count == 2 && !first.ClearCommand.CanExecute(null), "root-map-import-projection");
        await CaptureAsync(window, "root-map-imported").ConfigureAwait(continueOnCapturedContext: true);
    }

    private static async Task RootVariantAsync(MainWindow window, DesktopShellViewModel shell)
    {
        Require(await AdmitNextFixtureAsync(shell, RootDefinition("Conformance.RootVariant")).ConfigureAwait(continueOnCapturedContext: true), "root-variant-load");
        shell.Workspace.SelectedLocale = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        var root = (RootFieldViewModel)shell.Workspace.Fields.Single();
        var variant = (VariantFieldViewModel)root.Editor;
        ComboBox selector = Input<ComboBox>(window, variant.Title);
        Require(selector.Focus() && selector.IsFocused, "root-variant-selector-focus");
        selector.SelectedIndex = 0;
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        var directory = (StringFieldViewModel)variant.Children.Single(child => child.Id == "directory");
        Input<TextBox>(window, directory.Name).Text = "native-spool";
        selector.SelectedIndex = 1;
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        long revision = shell.Workspace.Form!.InputRevision;
        directory.Text = "retired-edit";
        Require(shell.Workspace.Form.InputRevision == revision &&
            !shell.Workspace.Form.Snapshot().Values.ContainsKey("directory"), "root-variant-retired-editor");
        var token = (StringFieldViewModel)variant.Children.Single(child => child.Id == "token");
        Require(Input<TextBox>(window, token.Name).PasswordChar != '\0', "root-variant-secret-mask");
        Require(!shell.Workspace.Validate() && root.HasError, "root-variant-required-correction");
        await CaptureAsync(window, "root-variant-correction").ConfigureAwait(continueOnCapturedContext: true);
        selector.SelectedIndex = 0;
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        var fresh = (StringFieldViewModel)variant.Children.Single(child => child.Id == "directory");
        Require(!ReferenceEquals(objA: directory, objB: fresh) && fresh.Text.Length == 0 &&
            !shell.Workspace.Form.Snapshot().Values.ContainsKey("token"), "root-variant-fresh-branch");
        fresh.RequestFocus();
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(Input<TextBox>(window, fresh.Name).IsFocused, "root-variant-fresh-focus");
        await CaptureAsync(window, "root-variant-fresh").ConfigureAwait(continueOnCapturedContext: true);
    }

    private static async Task SharedEditingAsync()
    {
        _currentStep = "shared-editing-actions";
        string culture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        using var shell = PublicationShell((_, _, _) =>
            Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified()));
        using var window = new MainWindow { DataContext = shell };
        try
        {
            window.Show();
            Require(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(EditingDefinition()).ConfigureAwait(continueOnCapturedContext: true), "editing-definition");
            shell.Workspace.SelectedLocale = culture;
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            var form = shell.Workspace.Form!;
            long revision = form.InputRevision;
            shell.Workspace.OptionalEditorsExpanded = true;
            shell.Workspace.OptionalEditorsExpanded = false;
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Require(form.InputRevision == revision && !form.Snapshot().Values.ContainsKey("empty.object") &&
                !form.Snapshot().Values.ContainsKey("empty.list"), "browsing-supplied-answer");
            foreach (FieldViewModel field in shell.Workspace.Fields.Where(field =>
                field.Id is "empty.object" or "empty.list"))
            {
                Button[] buttons = window.GetLogicalDescendants().OfType<Button>()
                    .Where(button => ReferenceEquals(objA: button.DataContext, objB: field)).ToArray();
                Button supply = buttons.Single(button => ReferenceEquals(objA: button.Command, objB: field.SupplyCommand));
                Control clear = CommandButton(window, field.ClearCommand);
                Require(Equals(objA: supply.Content, objB: shell.Workspace.Strings.SupplyLabel) &&
                    Equals(objA: ((MenuItem)clear).Header, objB: shell.Workspace.Strings.ClearLabel), "localized-labels-" + culture);
                Require(AutomationProperties.GetName(supply) == shell.Workspace.Strings.SupplyName(field.Title) &&
                    AutomationProperties.GetName(clear) == shell.Workspace.Strings.ClearName(field.Title), "localized-names-" + culture);
                Require(AutomationProperties.GetHelpText(supply) == shell.Workspace.Strings.SupplyHelp &&
                    AutomationProperties.GetHelpText(clear) == shell.Workspace.Strings.ClearHelp, "localized-help-" + culture);
                Click(supply);
                await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
                Require(supply.IsFocused && form.Snapshot().Values[field.Id].GetRawText() ==
                    (field is ObjectFieldViewModel ? "{}" : "[]"), "empty-presence-or-focus");
                Click(clear);
                await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
                // The synthetic key event can leave the native popup's deferred focus
                // restoration pending. End that interaction before starting a new one.
                if (clear is MenuItem item)
                    foreach (MenuItem owner in item.GetLogicalAncestors().OfType<MenuItem>())
                        owner.IsSubMenuOpen = false;
                await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
                Require(supply.IsFocused && !form.Snapshot().Values.ContainsKey(field.Id), "clear-presence-or-focus");
            }
            var list = (ListFieldViewModel)shell.Workspace.Fields.Single(field => field.Id == "rows.part");
            var survivor = (ObjectFieldViewModel)list.Items[1];
            survivor.IsExpanded = true;
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            TextBox count = window.GetLogicalDescendants().OfType<TextBox>()
                .Single(control => ReferenceEquals(objA: control.DataContext, objB: survivor.Children.Single(child => child.Id == "count.part")));
            Require(count.Focus(), "row-focus");
            count.BringIntoView();
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            count.Text = "unfinished-number";
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Require(survivor.Children.Single(child => child.Id == "count.part").HasError &&
                !survivor.Children.Single(child => child.Id == "note.part").HasError, "sibling-error-leak");
            // Establish the focus precondition after the preceding menu and draft
            // interactions have settled; never repair focus after the mutation.
            Require(count.Focus() && count.IsFocused, "row-focus-before-removal");
            Require(form.RemoveListItem(["rows.part"], 0), "row-removal");
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Require(ReferenceEquals(objA: list.Items.Single(), objB: survivor), "survivor-draft-owner");
            Require(count.Text == "unfinished-number", "survivor-draft-content");
            Require(count.IsFocused, "survivor-keyboard-focus:" +
                (window.FocusManager?.GetFocusedElement() as Control)?.GetType().Name);
            await CaptureAsync(window, "shared-editing-" + culture).ConfigureAwait(continueOnCapturedContext: true);
            count.Text = "4";
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Require(shell.Workspace.Validate() &&
                form.Snapshot().Values["rows.part"].GetRawText() == """[{"count.part":4,"note.part":"second"}]""",
                "corrected-row");
        }
        finally { window.Close(); }
    }

    private static async Task StructuredEditingAsync(MainWindow window, DesktopShellViewModel shell, string directory)
    {
        Require(await AdmitNextFixtureAsync(shell, EditingDefinition()).ConfigureAwait(continueOnCapturedContext: true), "structured-definition");
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        var workspace = shell.Workspace;
        var form = workspace.Form!;
        var publisher = shell.Publisher;
        var choice = (EnumFieldViewModel)workspace.Fields.Single(field => field.Id == "choice");
        ComboBox choices = Input<ComboBox>(window, "Choice");
        Require(choice.Choices[1].Label == choice.Choices[2].Label &&
            choices.SelectedIndex == 1 && !form.Snapshot().Values.ContainsKey("choice"), "initial-not-descriptive-default");
        choices.SelectedIndex = 2;
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(form.Snapshot().Values["choice"].GetInt32() == 2, "equal-label-typed-choice");
        Click(CommandButton(window, choice.SetNullCommand));
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(form.Snapshot().Values["choice"].ValueKind == JsonValueKind.Null, "explicit-null-not-supplied");
        Click(CommandButton(window, choice.ClearCommand));
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(!form.Snapshot().Values.ContainsKey("choice") && choices.SelectedIndex == 0, "omission-restores-initial");
        Click(CommandButton(window, choice.ResetCommand));
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(!form.Snapshot().Values.ContainsKey("choice") && choices.SelectedIndex == 1, "reset-not-initial");
        Click(CommandButton(window, choice.ApplySuggestionCommand));
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(form.Snapshot().Values["choice"].GetInt32() == 2, "deliberate-suggestion");
        Click(CommandButton(window, choice.ResetCommand));
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);

        var map = (MapFieldViewModel)workspace.Fields.Single(field => field.Id == "named");
        window.GetLogicalDescendants().OfType<TextBox>().Single(control =>
            ReferenceEquals(objA: control.DataContext, objB: map) && AutomationProperties.GetName(control) == map.NewKeyLabel).Text = "literal/key";
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Click(CommandButton(window, map.AddEntryCommand));
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        FieldViewModel entry = map.Entries.Single();
        TextBox number = window.GetLogicalDescendants().OfType<TextBox>()
            .Single(control => ReferenceEquals(objA: control.DataContext, objB: entry));
        FieldViewModel caption = map.Children.Single(child => child.Id == "caption");
        TextBox captionInput = Input<TextBox>(window, "Fixed caption");
        Require(caption is StringFieldViewModel && caption.IsRequired &&
            captionInput.IsVisible, "mixed-map-fixed-schema");
        Require(!workspace.Validate(), "mixed-map-missing-fixed-ready");
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(captionInput.IsFocused, "mixed-map-fixed-correction");
        captionInput.Text = "fixed caption";
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        number.Text = "unfinished-number";
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(entry.HasError && !workspace.Validate(), "map-invalid-draft-ready");
        number.Text = "7";
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(!entry.HasError && form.Snapshot().Values["named"].GetProperty("literal/key").GetInt32() == 7,
            "map-key-or-value-not-typed");

        var provider = (VariantFieldViewModel)workspace.Fields.Single(field => field.Id == "provider");
        Input<ComboBox>(window, "Provider").SelectedItem = provider.Choices[0];
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        TextBox retired = Input<TextBox>(window, "Branch count");
        retired.Text = "5";
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Select(window, shell, "config");
        window.GetNamedControl<TextBox>("OutputDirectory").Text = directory;
        await PrepareAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
        Input<ComboBox>(window, "Provider").SelectedItem = provider.Choices[1];
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(!publisher.CanSave && !publisher.CanSaveBundle &&
            form.Snapshot().Values["provider"].GetRawText() == """{"kind":"second"}""", "branch-keeps-stale-output");
        long switchedRevision = form.InputRevision;
        retired.Text = "99";
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(form.InputRevision == switchedRevision &&
            form.Snapshot().Values["provider"].GetRawText() == """{"kind":"second"}""", "retired-branch-writes-answer");

        window.GetNamedControl<TextBox>("FileName").Text = "typed-before.json";
        await PrepareAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
        await ActionAsync(window, shell, "SaveSelection", () => !shell.IsSaving && shell.Status.StartsWith("save-", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
        string beforePath = Path.Combine(path1: directory, path2: "typed-before.json");
        await VerifyJsonAsync(path: beforePath, expected: """
            {"choice":1,"named":{"caption":"fixed caption","literal/key":7},"provider":{"kind":"second"},
             "rows.part":[{"count.part":1,"note.part":"first"},{"count.part":2,"note.part":"second"}]}
            """).ConfigureAwait(continueOnCapturedContext: true);
        window.GetNamedControl<TextBox>("FileName").Text = "typed-after.json";
        await PrepareAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
        var prepared = publisher.Preparation;
        long revision = form.InputRevision;
        JsonElement answers = JsonSerializer.SerializeToElement(form.Snapshot().Values);
        foreach (string locale in new[] { "ar", "en" })
        {
            _currentStep = "structured-locale-" + locale;
            ComboBox localePicker = window.GetNamedControl<ComboBox>("DefinitionLocale");
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void ViewChanged(object? sender, EventArgs args)
            {
                if (form.Locale == locale) changed.TrySetResult();
            }
            form.ViewChanged += ViewChanged;
            try
            {
                localePicker.SelectedItem = locale;
                // Admission can already have selected the host locale; no view event
                // is expected when the selector is set to its current value.
                if (form.Locale == locale) changed.TrySetResult();
                await changed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            }
            finally { form.ViewChanged -= ViewChanged; }
            Require(form.InputRevision == revision && ReferenceEquals(objA: prepared, objB: publisher.Preparation) && publisher.CanSave &&
                JsonElement.DeepEquals(element1: answers, element2: JsonSerializer.SerializeToElement(form.Snapshot().Values)) &&
                choice.SelectedIndex == 1 && choice.Choices[1].Label == choice.Choices[2].Label &&
                choice.Choices[1].Label == (locale == "ar" ? "Translated equal" : "Equal") &&
                window.FlowDirection == (locale == "ar" ? Avalonia.Media.FlowDirection.RightToLeft : Avalonia.Media.FlowDirection.LeftToRight) &&
                ReferenceEquals(objA: number, objB: window.GetLogicalDescendants().OfType<TextBox>()
                    .Single(control => ReferenceEquals(objA: control.DataContext, objB: entry))), "locale-mutates-answer-or-preparation");
            await CaptureAsync(window, "typed-editing-" + locale).ConfigureAwait(continueOnCapturedContext: true);
        }
        await ActionAsync(window, shell, "SaveSelection", () => !shell.IsSaving && shell.Status.StartsWith("save-", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
        string afterPath = Path.Combine(path1: directory, path2: "typed-after.json");
        byte[] beforeBytes = await File.ReadAllBytesAsync(beforePath).ConfigureAwait(continueOnCapturedContext: true);
        byte[] afterBytes = await File.ReadAllBytesAsync(afterPath).ConfigureAwait(continueOnCapturedContext: true);
        Require(beforeBytes.AsSpan().SequenceEqual(afterBytes) &&
            OperatingSystem.IsLinux() && File.GetUnixFileMode(beforePath) == (UnixFileMode.UserRead | UnixFileMode.UserWrite) &&
            File.GetUnixFileMode(afterPath) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "locale-output-or-protection");
    }
}
