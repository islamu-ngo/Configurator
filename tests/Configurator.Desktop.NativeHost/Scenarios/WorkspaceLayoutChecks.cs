namespace Configurator.Desktop.NativeHost;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Configurator.Artifacts;
using Configurator.Desktop.Composition;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Items;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Dialogs;
using Configurator.Desktop.Views.Panels;
using Configurator.Desktop.Views.Windows;
using SukiUI.Controls;

internal static partial class Program
{
    private static async Task CheckInformationalHostsAsync(MainWindow window, DesktopShellViewModel shell)
    {
        _currentStep = "informational-hosts";
        if (shell.Loader.StoreCatalog.Projects.Count == 0)
            Require(await shell.Loader.LoadStoreAsync().ConfigureAwait(continueOnCapturedContext: true), "store-catalogue-unavailable");
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);

        var invoker = window.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => button.Name == "StoreProjectDetailsButton" && button.IsEffectivelyVisible)
            ?? throw new QualificationException("store-details-action-unavailable");
        Click(invoker);
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        var details = window.GetVisualDescendants().OfType<Control>()
            .SingleOrDefault(control => control.Name == "StoreProjectDetailsDialog" && control.IsEffectivelyVisible);
        Require(details?.DataContext is StoreProjectDetailsContent content &&
            ReferenceEquals(objA: content.Card, objB: invoker.CommandParameter) &&
            details.GetVisualDescendants().OfType<Button>().Any(button =>
                button.Name == "CloseStoreDetailsButton" && button.IsFocused), "store-details-context-or-focus");

        void Escape() => window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        Escape();
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        Require(shell.Loader.SelectedStoreDetails is null && invoker.IsFocused, "store-details-dismiss-focus");

        window.RaiseEvent(new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = Key.OemQuestion,
            KeyModifiers = KeyModifiers.Shift
        });
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        Require(shell.ShortcutsDialogOpen && window.GetVisualDescendants().OfType<Button>().Any(button =>
            button.Name == "CloseShortcutsButton" && button.IsEffectivelyVisible && button.IsFocused &&
            !string.IsNullOrWhiteSpace(AutomationProperties.GetName(button))), "shortcuts-dialog-focus");
        Escape();
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        Require(!shell.ShortcutsDialogOpen && shell.Navigation.Layout.SettingsNavigation.IsKeyboardSettings &&
            window.GetVisualDescendants().OfType<Button>().Any(button =>
                button.Name == "SettingsShortcutsButton" && button.IsEffectivelyVisible && button.IsFocused) &&
            shell.Workspace.Form is null, "shortcuts-dismiss-focus");
    }

    private static async Task RedesignAsync(MainWindow window, DesktopShellViewModel shell, string directory)
    {
        _currentStep = "redesign";
        _currentCheck = "D25-appearance-preference";
        var app = (App)Application.Current!;
        var theme = app.Appearance;
        int originalAppearance = theme.AppearanceIndex;
        int originalAccent = theme.AccentIndex;
        using (var appearanceShell = PublicationShell((_, _, _) =>
            Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified())))
        {
            using var appearanceWindow = new MainWindow { DataContext = appearanceShell };
            try
            {
                appearanceWindow.Show();
                Require(await appearanceShell.Loader.LoadDefinitionBytesNonInteractiveAsync(NativeDefinition()).ConfigureAwait(continueOnCapturedContext: true), "appearance-load");
                appearanceShell.Workspace.SelectedLocale = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                await appearanceShell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
                var preparation = appearanceShell.Publisher.Preparation;
                long revision = appearanceShell.Workspace.Form!.InputRevision;
                var stageRail = appearanceWindow.GetNamedControl<SukiSideMenu>("StageRail");
                var settingsStage = appearanceWindow.GetNamedControl<SukiSideMenuItem>("SettingsStage");
                stageRail.SelectedItem = settingsStage;
                await FrameAsync(appearanceWindow).ConfigureAwait(continueOnCapturedContext: true);
                Require(appearanceShell.Navigation.Layout.IsSettings && ReferenceEquals(objA: stageRail.SelectedItem, objB: settingsStage) &&
                    stageRail.Items.OfType<SukiSideMenuItem>().All(item =>
                        !SukiUI.ControlsAnimation.SukiSideMenuItemMotion.GetEnable(item)),
                    "appearance-stage-rail-stationary");
                var selector = appearanceWindow.GetNamedControl<ComboBox>("Appearance");
                var accent = appearanceWindow.GetNamedControl<ComboBox>("AccentSelector");
                var settings = appearanceWindow.GetLogicalDescendants().OfType<SettingsWorkspaceView>().Single();
                var settingsMode = settings.GetVisualDescendants().OfType<ComboBox>().Single(control => control.Name == "SettingsAppearanceModeSelector" && control.IsEffectivelyVisible);
                var settingsAccent = settings.GetVisualDescendants().OfType<ComboBox>().Single(control => control.Name == "SettingsAccentSelector" && control.IsEffectivelyVisible);
                Require(selector.ItemCount == 3 && accent.ItemCount == 4 && settingsMode.ItemCount == 3 &&
                    settingsAccent.ItemCount == 4 && settingsMode.IsEffectivelyVisible &&
                    settingsAccent.IsEffectivelyVisible && selector.Focus(), "appearance-selector");

                selector.SelectedIndex = 1;
                await FrameAsync(appearanceWindow).ConfigureAwait(continueOnCapturedContext: true);
                Require(appearanceWindow.ActualThemeVariant == ThemeVariant.Light &&
                    settingsMode.SelectedIndex == 1, "appearance-light");
                Require(selector.IsFocused && !string.IsNullOrWhiteSpace(
                    ControlAutomationPeer.CreatePeerForElement(selector).GetName()), "appearance-semantics");
                settingsMode.SelectedIndex = 2;
                await FrameAsync(appearanceWindow).ConfigureAwait(continueOnCapturedContext: true);
                Require(appearanceWindow.ActualThemeVariant == ThemeVariant.Dark &&
                    selector.SelectedIndex == 2, "appearance-dark");
                Require(selector.IsFocused && !string.IsNullOrWhiteSpace(
                    ControlAutomationPeer.CreatePeerForElement(selector).GetName()), "appearance-semantics");

                accent.SelectedIndex = 0;
                await FrameAsync(appearanceWindow).ConfigureAwait(continueOnCapturedContext: true);
                Color blue = PrimaryColor(accent, appearanceWindow.ActualThemeVariant);
                Require(settingsAccent.SelectedIndex == 0 &&
                    PrimaryColor(settingsAccent, appearanceWindow.ActualThemeVariant) == blue, "appearance-accent-header");
                settingsAccent.SelectedIndex = 1;
                await FrameAsync(appearanceWindow).ConfigureAwait(continueOnCapturedContext: true);
                Color green = PrimaryColor(settingsAccent, appearanceWindow.ActualThemeVariant);
                Require(accent.SelectedIndex == 1 && green != blue &&
                    PrimaryColor(accent, appearanceWindow.ActualThemeVariant) == green, "appearance-accent-settings");

                Require(selector.Focus(), "appearance-popup-focus");
                selector.IsDropDownOpen = true;
                await FrameAsync(appearanceWindow).ConfigureAwait(continueOnCapturedContext: true);
                Require(selector.IsDropDownOpen && appearanceWindow.OpenedPopups.Count > 0,
                    "appearance-popup-missing");
                await CaptureAsync(appearanceWindow, "appearance-popup", appearanceWindow.OpenedPopups[^1]).ConfigureAwait(continueOnCapturedContext: true);
                selector.IsDropDownOpen = false;
                Require(revision == appearanceShell.Workspace.Form.InputRevision && preparation is not null &&
                    ReferenceEquals(objA: preparation, objB: appearanceShell.Publisher.Preparation), "appearance-workspace-changed");
            }
            finally
            {
                appearanceWindow.Close();
                theme.AppearanceIndex = originalAppearance;
                theme.AccentIndex = originalAccent;
            }
        }
        Pass();

        _currentCheck = "D26-guided-root-correction";
        Require(await AdmitNextFixtureAsync(shell, RootDefinition("Conformance.RootVariant")).ConfigureAwait(continueOnCapturedContext: true), "guided-root-load");
        shell.Workspace.SelectedLocale = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        var root = (RootFieldViewModel)shell.Workspace.Fields.Single();
        var variant = (VariantFieldViewModel)root.Editor;
        Input<ComboBox>(window, variant.Title).SelectedIndex = 1;
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Input<TextBox>(window, variant.Children.Single(child => child.Id == "endpoint")).Text = "synthetic-queue";
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Review(window, shell);
        Require(!shell.Workspace.Validate(), "guided-root-invalid");
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        var token = variant.Children.Single(child => child.Id == "token");
        TextBox correction = Input<TextBox>(window, token);
        Require(shell.Navigation.Layout.IsConfigure, "guided-root-correction-stage");
        Require(correction.IsFocused, "guided-root-correction-focus");
        Require(correction.PasswordChar != '\0', "guided-root-correction-mask");
        Require(root.HasError && !shell.Publisher.CanSaveSelection, "guided-root-correction-readiness");
        Require(!window.GetNamedControl<Button>("SaveSelection").IsEffectivelyVisible, "hidden-review-action");
        await CaptureAsync(window, "guided-root-error").ConfigureAwait(continueOnCapturedContext: true);
        Pass();

        _currentCheck = "D27-responsive-scale-focus";
        Require(await AdmitNextFixtureAsync(shell, NativeDefinition()).ConfigureAwait(continueOnCapturedContext: true), "responsive-load");
        shell.Workspace.SelectedLocale = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        TextBox editor = Input<TextBox>(window, "Service name");
        long inputRevision = shell.Workspace.Form!.InputRevision;
        double editorFontSize = editor.FontSize;
        var textSizes = window.GetLogicalDescendants().OfType<TextBlock>()
            .Where(control => control.IsEffectivelyVisible)
            .Select(control => (control, size: control.FontSize)).ToArray();
        double width = window.Width, height = window.Height;
        try
        {
            window.Resources["WorkspaceTextSize"] = 28d;
            window.Resources["WorkspaceHeadingSize"] = 48d;
            window.Resources["WorkspaceTitleSize"] = 52d;
            foreach (var size in new[] { new Size(width: 600, height: 540), new Size(width: 960, height: 800), new Size(width: 1440, height: 1000) })
            {
                await ResizeAsync(window, size).ConfigureAwait(continueOnCapturedContext: true);
                if (size.Width == 600)
                    await WaitForCompactStageRailAsync(window).ConfigureAwait(continueOnCapturedContext: true);
                Require(ReferenceEquals(objA: editor, objB: Input<TextBox>(window, "Service name")) &&
                    editor.FontSize == editorFontSize * 2, "responsive-editor-text-scale");
                foreach (var item in textSizes.Where(item => item.control.FontSize != item.size * 2).Take(10))
                    await Console.Error.WriteLineAsync(FormattableString.Invariant(
                        $"native-text-scale:{item.control.GetType().Name}:{string.Join('/', item.control.GetLogicalAncestors().OfType<Control>().Take(10).Select(control => control.GetType().Name))}:{item.size}:{item.control.FontSize}")).ConfigureAwait(continueOnCapturedContext: true);
                Require(textSizes.Length > 0 && textSizes.All(item =>
                    item.control.FontSize == item.size * 2), "responsive-all-text-scale");
                Require(editor.Focus(), "responsive-focus");
                editor.BringIntoView();
                await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
                var scroll = window.GetNamedControl<ScrollViewer>("WorkspaceScroll");
                Point location = editor.TranslatePoint(default, scroll) ??
                    throw new QualificationException("responsive-editor-detached");
                bool editorVisible = editor.IsFocused && editor.IsEffectivelyVisible && editor.Bounds.Width > 0 &&
                    location.X >= 0 && location.Y >= 0 &&
                    location.X + editor.Bounds.Width <= scroll.Bounds.Width + 1 &&
                    location.Y + editor.Bounds.Height <= scroll.Bounds.Height + 1 &&
                    shell.Workspace.Form.InputRevision == inputRevision;
                if (!editorVisible)
                {
                    await Console.Error.WriteLineAsync(FormattableString.Invariant(
                        $"native-responsive:{size.Width}x{size.Height}:focus={editor.IsFocused}:visible={editor.IsEffectivelyVisible}:editor={location.X:F1},{location.Y:F1},{editor.Bounds.Width:F1},{editor.Bounds.Height:F1}:viewport={scroll.Bounds.Width:F1},{scroll.Bounds.Height:F1}")).ConfigureAwait(continueOnCapturedContext: true);
                    var stageBody = window.GetNamedControl<Grid>("StageBody");
                    foreach (Control row in stageBody.Children)
                        await Console.Error.WriteLineAsync(FormattableString.Invariant(
                            $"native-responsive-row:{Grid.GetRow(row)}:{row.Name}:{row.Bounds.Height:F1}:desired={row.DesiredSize.Height:F1}")).ConfigureAwait(continueOnCapturedContext: true);
                    if (_framebufferDirectory is { } captureDirectory)
                        await CaptureX11WindowAsync(window, Path.Combine(path1: captureDirectory, path2: "responsive-focus-failure.png")).ConfigureAwait(continueOnCapturedContext: true);
                    foreach (var ancestor in scroll.GetLogicalAncestors().OfType<Control>())
                        await Console.Error.WriteLineAsync(FormattableString.Invariant(
                            $"native-responsive-layout:{ancestor.GetType().Name}:{ancestor.Name}:{ancestor.Bounds.Width:F1},{ancestor.Bounds.Height:F1}")).ConfigureAwait(continueOnCapturedContext: true);
                }
                Require(editorVisible, "responsive-focus-visibility");
            }
            await CaptureAsync(window, "responsive-text-200").ConfigureAwait(continueOnCapturedContext: true);
            if (_framebufferDirectory is not null)
            {
                PixelPoint originalPosition = window.Position;
                int captureAccent = theme.AccentIndex;
                try
                {
                    window.Position = new PixelPoint(x: 20, y: 20);
                    await CaptureFocusedEditorAsync(window, editor, new Size(width: 600, height: 540), 2, 2, "compact-dark-200").ConfigureAwait(continueOnCapturedContext: true);
                    await CaptureCompactContextPointerAsync(window).ConfigureAwait(continueOnCapturedContext: true);
                    await CaptureFooterKeyboardAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
                    await CaptureFocusedEditorAsync(window, editor, new Size(width: 900, height: 700), 1, 1.5, "medium-light-150").ConfigureAwait(continueOnCapturedContext: true);
                    theme.AccentIndex = 3; // Orange exercises a different stage accent from the default blue.
                    await CaptureOptionalCheckboxAsync(window).ConfigureAwait(continueOnCapturedContext: true);
                    await CaptureFocusedEditorAsync(window, editor, new Size(width: 1440, height: 900), 0, 1, "wide-system-100").ConfigureAwait(continueOnCapturedContext: true);
                    await CaptureDocumentDrawerAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
                }
                finally
                {
                    theme.AccentIndex = captureAccent;
                    window.Position = originalPosition;
                }
            }
        }
        finally
        {
            window.Resources["WorkspaceTextSize"] = 14d;
            window.Resources["WorkspaceHeadingSize"] = 24d;
            window.Resources["WorkspaceTitleSize"] = 26d;
            theme.AppearanceIndex = originalAppearance;
            await ResizeAsync(window, new Size(width: width, height: height)).ConfigureAwait(continueOnCapturedContext: true);
        }
        Pass();

        _currentCheck = "D28-collection-page-identity";
        JsonNode paging = JsonNode.Parse(NativeSource())!;
        paging["identity"]!["familyId"] = "3ad6ae53-415d-46fa-b6d1-c51939fd567a";
        paging["configuration"] = JsonNode.Parse("""
            {"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
             "properties":{"rows":{"type":"array","title":"Rows",
              "items":{"type":"integer","x-configurator":{"sensitivity":"public"}},
              "x-configurator":{"sensitivity":"public","detail":"basic"}}}}
            """);
        paging["configuration"]!["properties"]!["rows"]!["x-configurator"]!["initialValue"] =
            new JsonArray(Enumerable.Range(start: 0, count: 51).Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
        paging["outputs"] = JsonNode.Parse("""{"config.json":{"id":"config","format":"json"}}""");
        Require(await AdmitNextFixtureAsync(shell, System.Text.Encoding.UTF8.GetBytes(paging.ToJsonString())).ConfigureAwait(continueOnCapturedContext: true), "paging-load");
        shell.Workspace.SelectedLocale = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        var list = (ListFieldViewModel)shell.Workspace.Fields.Single();
        var survivor = list.Items[50];
        string identity = shell.Workspace.Form!.GetEditorIdentity(["rows", "50"]);
        Require(window.GetLogicalDescendants().OfType<TextBox>().Count(control =>
            control.IsEffectivelyVisible && control.DataContext is FieldViewModel field && list.Items.Contains(field)) == 25,
            "paging-initial-mount");
        survivor.RequestFocus();
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        TextBox draft = Input<TextBox>(window, survivor);
        Require(draft.IsFocused && window.GetLogicalDescendants().OfType<TextBox>().Count(control =>
            control.IsEffectivelyVisible && control.DataContext is FieldViewModel field && list.Items.Contains(field)) == 1,
            "paging-off-page-focus");
        draft.Text = "unfinished-number";
        list.RemoveItemCommand.Execute(list.Items[0]);
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        TextBox remounted = Input<TextBox>(window, survivor);
        Require(ReferenceEquals(objA: list.Items[49], objB: survivor) &&
            shell.Workspace.Form.GetEditorIdentity(["rows", "49"]) == identity &&
            remounted.Text == "unfinished-number" && survivor.HasError &&
            window.GetLogicalDescendants().OfType<TextBox>().Count(control =>
                control.IsEffectivelyVisible && control.DataContext is FieldViewModel field && list.Items.Contains(field)) == 25,
            "paging-survivor-identity");
        await CaptureAsync(window, "collection-page-identity").ConfigureAwait(continueOnCapturedContext: true);
        Pass();

        _currentCheck = "D29-private-metadata-discovery";
        JsonNode discovery = JsonNode.Parse(EditingSource())!;
        discovery["identity"]!["familyId"] = "94ad4245-43bc-422c-953a-14bf66047ab8";
        discovery["configuration"]!["properties"]!["named"]!["x-configurator"]!["sensitivity"] = "sensitive";
        Require(await AdmitNextFixtureAsync(shell, System.Text.Encoding.UTF8.GetBytes(discovery.ToJsonString())).ConfigureAwait(continueOnCapturedContext: true), "discovery-load:" + shell.Status);
        shell.Workspace.SelectedLocale = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        shell.Workspace.Form!.SetValue(["named"], JsonSerializer.SerializeToElement(
            new Dictionary<string, object>
            {
                ["caption"] = "synthetic-private-caption-9d02",
                ["synthetic-private-key-9d02"] = 4
            }));
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true) == DesktopPreparationOutcome.Prepared, "discovery-prepare");
        var retained = shell.Publisher.Preparation;
        inputRevision = shell.Workspace.Form!.InputRevision;
        shell.Navigation.Layout.ConfigureCommand.Execute(null);
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        TextBox search = window.GetNamedControl<TextBox>("ConfigurationSearch");
        ListBox results = window.GetNamedControl<ListBox>("DiscoveryResults");
        foreach (string query in new[] { "synthetic-private-caption-9d02", "synthetic-private-key-9d02" })
        {
            search.Text = query;
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            Require(results.ItemCount == 0 && shell.Navigation.DiscoveryTotal == 0 &&
                inputRevision == shell.Workspace.Form.InputRevision &&
                ReferenceEquals(objA: retained, objB: shell.Publisher.Preparation), "discovery-private-match");
        }
        search.Text = "Named values";
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        Require(results.ItemCount > 0 && results.IsEffectivelyVisible &&
            !string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(search).GetName()),
            "discovery-public-metadata");
        await CaptureAsync(window, "metadata-discovery").ConfigureAwait(continueOnCapturedContext: true);
        Pass();

        _currentCheck = "D30-selected-output-review";
        Require(await AdmitNextFixtureAsync(shell, NativeDefinition()).ConfigureAwait(continueOnCapturedContext: true), "selected-output-load");
        shell.Workspace.SelectedLocale = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        Select(window, shell, "config");
        Include(window, "environment", selected: true);
        string outputDirectory = Directory.CreateDirectory(Path.Combine(path1: directory, path2: "selected-output")).FullName;
        shell.Publisher.OutputDirectory = outputDirectory;
        shell.Publisher.FileName = "qualification-ignored.json";
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        var review = window.GetVisualDescendants().OfType<ArtifactPublicationView>().Single();
        var discard = review.GetNamedControl<Button>("DiscardReviewPreparation");
        var cancel = review.GetNamedControl<Button>("CancelReviewWork");
        Require(!window.GetNamedControl<TextBox>("FileName").IsEffectivelyVisible &&
            !window.GetNamedControl<Button>("SaveSelection").IsEffectivelyEnabled &&
            !discard.IsEffectivelyVisible && !cancel.IsEffectivelyVisible, "selected-output-review-state");
        CheckBox[] selections = window.GetLogicalDescendants().OfType<CheckBox>()
            .Where(control => control.DataContext is ArtifactSelectionViewModel { IsSelected: true }).ToArray();
        Require(selections.Length == 2 && selections.All(control => control.IsEffectivelyVisible &&
            !string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(control).GetName())),
            "selected-output-semantics");
        await PrepareBundleAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
        Require(discard.IsEffectivelyVisible && discard.IsEffectivelyEnabled &&
            !cancel.IsEffectivelyVisible, "selected-output-discard-state");
        Click(discard);
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(!shell.Publisher.CanSaveSelection && !discard.IsEffectivelyVisible &&
            Directory.GetFileSystemEntries(outputDirectory).Length == 0, "selected-output-discard-result");
        await PrepareBundleAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
        Require(shell.Publisher.CanSaveSelection, "selected-output-prepared");
        window.GetNamedControl<Expander>("OptionalImport").IsExpanded = true;
        await CaptureAsync(window, "selected-output-review").ConfigureAwait(continueOnCapturedContext: true);
        var popup = new Popup
        {
            PlacementTarget = window.GetNamedControl<Button>("PrepareSelection"),
            Child = new TextBox { Text = "Synthetic popup editor" }
        };
        var popupOwner = (StackPanel)window.GetNamedControl<ScrollViewer>("WorkspaceScroll").Content!;
        popupOwner.Children.Add(popup);
        try
        {
            popup.Open();
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            Require(popup.IsOpen, "selected-output-popup-open");
            await CaptureAsync(window, "selected-output-popup", popup).ConfigureAwait(continueOnCapturedContext: true);
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            Require(!popup.IsOpen && shell.Publisher.CanSaveSelection, "selected-output-popup-escape");
        }
        finally
        {
            popup.Close();
            popupOwner.Children.Remove(popup);
        }
        await ActionAsync(window, shell, "SaveSelection", () => !shell.IsBusy && !shell.Publisher.CanSaveSelection).ConfigureAwait(continueOnCapturedContext: true);
        Require(shell.Publisher.PublicationHistory[^1] is { IsSettled: true } receipt &&
            receipt.Outcomes.Count == 2 && receipt.Outcomes.All(outcome => outcome.Result is { Succeeded: true }) &&
            File.Exists(Path.Combine(path1: outputDirectory, path2: "service.json")) &&
            File.Exists(Path.Combine(path1: outputDirectory, path2: "service.env")) &&
            !File.Exists(Path.Combine(path1: outputDirectory, path2: "qualification-ignored.json")) &&
            window.GetNamedControl<TextBlock>("PublicationReceipt").IsEffectivelyVisible &&
            !window.GetNamedControl<Button>("SaveSelection").IsEffectivelyEnabled, "selected-output-save-result");
        await CaptureAsync(window, "selected-output-save-result").ConfigureAwait(continueOnCapturedContext: true);
        await PrepareBundleAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
        Include(window, "environment", selected: false);
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(!shell.Publisher.CanSaveSelection &&
            window.GetNamedControl<TextBox>("FileName").IsEffectivelyVisible, "selected-output-retirement");
        Pass();
    }

    private static Color PrimaryColor(Control control, ThemeVariant variant) =>
        control.TryFindResource("SukiPrimaryColor", variant, out object? value) && value is Color color
            ? color
            : throw new QualificationException("appearance-accent-resource");
}
