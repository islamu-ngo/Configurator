namespace Configurator.Desktop.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Platform.Storage;
using Configurator.Desktop.Platform.Threading;
using Configurator.Desktop.ViewModels.Editors;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Panels;
using Configurator.Desktop.Views.Windows;
using Configurator.Presentation;

internal sealed class DesktopResponsiveLayoutTests
{
    public static Avalonia.AppBuilder BuildAvaloniaApp() => DesktopApplicationTests.BuildAvaloniaApp();

    [Test]
    [NotInParallel]
    [Arguments("radio", "en", 1)]
    [Arguments("radio", "ar", 2)]
    [Arguments("select", "en", 1)]
    [Arguments("select", "ar", 2)]
    public async Task SelectedChoiceGuidanceAppearsOnceInTheForm(string widget, string locale, int textScale)
    {
        const string guidance = "Runs only the local service.";
        var source = JsonNode.Parse(DesktopApplicationTests.DefinitionWithExperiences())!;
        var metadata = source["configuration"]!["properties"]!["mode"]!["x-configurator"]!;
        metadata["widget"] = widget;
        metadata["choices"] = new JsonArray(new JsonObject { ["value"] = "local", ["explanation"] = guidance });
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 600, Height = 540 };
            window.Resources["WorkspaceTextSize"] = 14d * textScale;
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes(source.ToJsonString())).ConfigureAwait(continueOnCapturedContext: true);
                shell.Workspace.SelectedLocale = locale;
                var field = shell.Workspace.Fields.OfType<EnumFieldViewModel>().SingleOrDefault(item => item.Id == "mode");
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var descriptions = window.GetVisualDescendants().OfType<TextBlock>()
                    .Where(text => text.IsEffectivelyVisible && text.Text == guidance).ToArray();
                return (correctWidget: widget == "radio" ? field?.IsRadioWidget == true : field?.IsSelectWidget == true,
                    selected: field?.SelectedIndex == 1,
                    descriptions: descriptions.Length,
                    measured: descriptions.All(text => text.Bounds.Width > 0 && text.Bounds.Height > 0));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.correctWidget).IsTrue();
        await Assert.That(result.selected).IsTrue();
        await Assert.That(result.descriptions).IsEqualTo(1);
        await Assert.That(result.measured).IsTrue();
    }

    [Test]
    [NotInParallel]
    [Arguments("en", 1)]
    [Arguments("ar", 2)]
    public async Task DiagnosticsGivesSourceAndPreviewTheirOwnWidth(string locale, int textScale)
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 680, Height = 730 };
            window.Resources["WorkspaceTextSize"] = 14d * textScale;
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true);
                shell.Workspace.SelectedLocale = locale;
                shell.SelectDocumentTab();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var document = window.GetVisualDescendants().OfType<DocumentEditorView>().Single();
                var editor = document.GetNamedControl<TextBox>("DocumentSourceTextBox");
                var widthShare = editor.Bounds.Width / document.Bounds.Width;
                bool editorVisible = editor.IsEffectivelyVisible;
                shell.SelectDiffTab();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var preview = document.GetVisualDescendants().OfType<TextBlock>()
                    .Single(text => text.Text == shell.Workspace.Strings["DocumentPreviewHeading"]);
                var previewPane = preview.GetVisualAncestors().OfType<Border>()
                    .First(border => border.Classes.Contains("workspace-card"));
                return (visible: editorVisible && preview.IsEffectivelyVisible,
                    widthShare, previewWidth: previewPane.Bounds.Width / document.Bounds.Width,
                    separated: !editor.IsEffectivelyVisible);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(observed.visible).IsTrue();
        await Assert.That(observed.widthShare).IsGreaterThanOrEqualTo(0.95d);
        await Assert.That(observed.previewWidth).IsGreaterThanOrEqualTo(0.95d);
        await Assert.That(observed.separated).IsTrue();
    }

    [Test]
    [NotInParallel]
    [Arguments("en", 1)]
    [Arguments("ar", 1)]
    [Arguments("en", 2)]
    [Arguments("ar", 2)]
    public async Task WideReadingWidthIsBoundedAndResizePreservesTheEditingControl(string locale, int textScale)
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 1440, Height = 1000 };
            window.Resources["WorkspaceTextSize"] = 14d * textScale;
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(ViewModels.DefinitionEditingTests.Definition().CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
                shell.Workspace.SelectedLocale = locale;
                var field = shell.Workspace.Fields.Single(item => item.Id == "text");
                field.Text = "Example service";
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                TextBox editor = window.GetLogicalDescendants().OfType<TextBox>()
                    .Single(control => ReferenceEquals(objA: control.DataContext, objB: field) &&
                        AutomationProperties.GetName(control) == field.Name);
                if (!editor.Focus(NavigationMethod.Tab))
                    throw new InvalidOperationException("The surviving field must accept keyboard focus.");
                editor.SelectionStart = 1;
                editor.SelectionEnd = 4;
                double wideWidth = editor.Bounds.Width;
                window.Width = 600;
                window.Height = 540;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                TextBox compact = window.GetLogicalDescendants().OfType<TextBox>()
                    .Single(control => ReferenceEquals(objA: control.DataContext, objB: field) &&
                        AutomationProperties.GetName(control) == field.Name);
                return (wideWidth, minimumHeight: compact.Bounds.Height,
                    fontSize: compact.FontSize,
                    same: ReferenceEquals(objA: editor, objB: compact),
                    focused: compact.IsFocused,
                    selection: (compact.SelectionStart, compact.SelectionEnd),
                    reachable: compact.IsEffectivelyVisible && compact.Bounds.Width > 0);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.wideWidth).IsLessThanOrEqualTo(800);
        await Assert.That(result.fontSize).IsEqualTo(14 * textScale);
        await Assert.That(result.minimumHeight).IsGreaterThanOrEqualTo(36);
        await Assert.That(result.same).IsTrue();
        await Assert.That(result.focused).IsTrue();
        await Assert.That(result.selection).IsEqualTo((1, 4));
        await Assert.That(result.reachable).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task SplitViewRailCollapsesToOverlayBelowBreakpointAndFieldOneLeadsAboveFoldAt960x800()
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 960, Height = 800 };
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var splitView = window.FindNamedControl<SplitView>("WorkspaceSplitView");
                var wideMode = splitView?.DisplayMode;
                var discoveryOverlay = window.FindNamedControl<Control>("DiscoveryOverlay");
                bool discoveryHiddenInitially = discoveryOverlay is not null && !discoveryOverlay.IsEffectivelyVisible;
                var firstField = shell.Workspace.Fields.First(field => field.IsVisible);
                var firstInput = window.GetLogicalDescendants().OfType<Control>()
                    .FirstOrDefault(control => ReferenceEquals(objA: control.DataContext, objB: firstField) &&
                        control is TextBox or ComboBox);
                double firstFieldBottom = firstInput?.TranslatePoint(new Point(x: 0, y: firstInput.Bounds.Height), window)?.Y ?? 9999;

                window.Width = 600;
                window.Height = 640;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var narrowMode = splitView?.DisplayMode;

                return (
                    hasSplitView: splitView is not null,
                    wideMode,
                    narrowMode,
                    discoveryHiddenInitially,
                    firstFieldBottom);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.hasSplitView).IsTrue();
        await Assert.That(result.wideMode is SplitViewDisplayMode.CompactInline or SplitViewDisplayMode.Inline).IsTrue();
        await Assert.That(result.narrowMode).IsEqualTo(SplitViewDisplayMode.Overlay);
        await Assert.That(result.discoveryHiddenInitially).IsTrue();
        await Assert.That(result.firstFieldBottom).IsLessThanOrEqualTo(420d);
    }

    [Test]
    [NotInParallel]
    public async Task StoreProjectsRenderCompactLandscapeTwoColumnCardsWithDecodedLogoAndDetailsModal()
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var storeProvider = new Configurator.Catalog.Embedded.EmbeddedDefinitionStoreProvider();
            var messenger = new CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger();
            using var loader = DesktopTestContext.Loader(messenger, new NoDialogs(), storeProvider: storeProvider);
            using var workspace = new FormWorkspaceViewModel(messenger);
            using var publisher = new ArtifactPublisherViewModel(messenger, new NoDialogs(), new Configurator.Artifacts.ProtectedArtifactWriter());
            using var importReview = new DesktopImportReviewViewModel(messenger, new NoDialogs(), publisher, DesktopLocalFiles.OpenRead, DesktopDispatcher.YieldDispatcherAsync, DesktopDispatcher.Deliver);
            using var shell = new DesktopShellViewModel(messenger, loader, workspace, publisher, importReview);
            await shell.Loader.LoadStoreAsync().ConfigureAwait(continueOnCapturedContext: true);

            var window = new MainWindow { DataContext = shell, Width = 1280, Height = 860 };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var cardsControl = window.GetNamedControl<ItemsControl>("StoreProjects");
                var cards = cardsControl.GetVisualDescendants().OfType<SukiUI.Controls.GlassCard>()
                    .Where(border => border.Classes.Contains("store-project-card"))
                    .ToArray();
                double firstCardTop = cards.Length > 0 ? cards[0].TranslatePoint(default, cardsControl)!.Value.Y : -1;
                double secondCardTop = cards.Length > 1 ? cards[1].TranslatePoint(default, cardsControl)!.Value.Y : -1;
                bool twoColumnRow = cards.Length >= 2 && Math.Abs(firstCardTop - secondCardTop) < 4d;
                bool compactLandscape = cards.All(card => card.Bounds.Height is > 80d and <= 190d);

                Image? logo = cards.SelectMany(card => card.GetVisualDescendants().OfType<Image>())
                    .FirstOrDefault(image => image.Name == "StoreProjectLogo" && image.IsEffectivelyVisible && image.Source is not null);
                double? logoWidth = logo?.Bounds.Width;
                var logoCard = logo?.GetVisualAncestors().OfType<SukiUI.Controls.GlassCard>()
                    .FirstOrDefault(card => card.Classes.Contains("store-project-card"));
                Button? detailsButton = logoCard?.GetVisualDescendants().OfType<Button>()
                    .SingleOrDefault(button => button.Name == "StoreProjectDetailsButton");
                var project = detailsButton?.CommandParameter as Configurator.Presentation.Store.StoreProjectCardViewModel;
                bool focusedInvoker = detailsButton?.Focus() == true;
                if (detailsButton?.Command is { } detailsCmd && detailsCmd.CanExecute(detailsButton.CommandParameter))
                    detailsCmd.Execute(detailsButton.CommandParameter);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var detailsModal = window.GetVisualDescendants().OfType<Control>()
                    .SingleOrDefault(control => control.Name == "StoreProjectDetailsDialog");
                bool modalVisible = detailsModal?.IsEffectivelyVisible == true;
                bool modalHasIsolatedContext = detailsModal?.DataContext is not null &&
                    !ReferenceEquals(objA: detailsModal.DataContext, objB: shell) &&
                    !ReferenceEquals(objA: detailsModal.DataContext, objB: workspace) &&
                    !ReferenceEquals(objA: detailsModal.DataContext, objB: loader);
                bool modalFocused = detailsModal?.GetVisualDescendants().OfType<Button>()
                    .Any(button => button.IsFocused) == true;
                string modalText = detailsModal is null
                    ? string.Empty
                    : string.Join("\n", detailsModal.GetVisualDescendants().OfType<TextBlock>()
                        .Where(tb => !string.IsNullOrWhiteSpace(tb.Text))
                        .Select(tb => tb.Text!));

                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, Source = window });
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                bool modalClosedOnEsc = shell.Loader.SelectedStoreDetails is null;
                bool restoredFocus = detailsButton?.IsFocused == true;

                window.Width = 600;
                window.Height = 540;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var idLabel = cardsControl.GetVisualDescendants().OfType<TextBlock>()
                    .Single(text => text.Text == "example.service");
                bool unbrokenId = idLabel.TextLayout.TextLines.Count == 1 &&
                    idLabel.TextLayout.Width <= idLabel.Bounds.Width &&
                    AutomationProperties.GetName(idLabel) == "example.service";

                return (
                    cardCount: cards.Length,
                    twoColumnRow,
                    compactLandscape,
                    hasDecodedLogo: logo is not null && logoWidth is >= 38d and <= 42d,
                    hasDetailsButton: detailsButton is not null,
                    modalVisible,
                    modalHasIsolatedContext,
                    hasLicenseInModal: project?.IconLicense is { Length: > 0 } license &&
                        modalText.Contains(license, StringComparison.Ordinal),
                    matchesProject: project is not null && modalText.Contains(project.Name, StringComparison.Ordinal),
                    modalClosedOnEsc,
                    focusedInvoker,
                    modalFocused,
                    restoredFocus,
                    unbrokenId);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.cardCount).IsGreaterThanOrEqualTo(2);
        await Assert.That(result.twoColumnRow).IsTrue();
        await Assert.That(result.compactLandscape).IsTrue();
        await Assert.That(result.hasDecodedLogo).IsTrue();
        await Assert.That(result.hasDetailsButton).IsTrue();
        await Assert.That(result.modalVisible).IsTrue();
        await Assert.That(result.modalHasIsolatedContext).IsTrue();
        await Assert.That(result.hasLicenseInModal).IsTrue();
        await Assert.That(result.matchesProject).IsTrue();
        await Assert.That(result.modalClosedOnEsc).IsTrue();
        await Assert.That(result.focusedInvoker).IsTrue();
        await Assert.That(result.modalFocused).IsTrue();
        await Assert.That(result.restoredFocus).IsTrue();
        await Assert.That(result.unbrokenId).IsTrue();
    }

    private sealed class NoDialogs : IStorageDialogService
    {
        public Task<StorageSelection<Uri>> SelectAsync(DesktopPathSelectionKind kind, CancellationToken cancellationToken = default) =>
            Task.FromResult(new StorageSelection<Uri>(StorageSelectionStatus.Cancelled));
        public Task<StorageSelection<Configurator.Artifacts.BoundedFileInput>> ReadImportAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new StorageSelection<Configurator.Artifacts.BoundedFileInput>(StorageSelectionStatus.Cancelled));
    }
}
