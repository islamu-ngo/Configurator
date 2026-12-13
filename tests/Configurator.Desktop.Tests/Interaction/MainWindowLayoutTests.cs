namespace Configurator.Desktop.Tests.Interaction;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Catalog.Embedded;
using Configurator.Core.Definitions;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Panels;
using Configurator.Desktop.Views.Windows;
using Configurator.Presentation.Store;

internal sealed partial class MainWindowLayoutTests
{
    private static readonly string[] PrimaryActions = ["Validate", "CommandPaletteButton", "ReviewWorkspace", "NextCorrection"];
    private static readonly string[] ContextSelectors = ["Appearance", "DefinitionLocale", "AccentSelector"];

    public static AppBuilder BuildAvaloniaApp() => DesktopApplicationTests.BuildAvaloniaApp();

    [Test]
    [NotInParallel]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task WideContextSelectorsFitAtDoubleTextSize(string locale)
    {
        var clipped = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
            window.Resources["WorkspaceTextSize"] = 28d;
            try
            {
                window.Show();
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences(includeArabic: true)).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The context layout fixture did not load.");
                shell.Workspace.SelectedLocale = locale;
                if (shell.Workspace.SelectedLocale != locale)
                    throw new InvalidOperationException("The context layout fixture did not select the requested locale.");
                shell.SelectDocumentTab();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                return !FitsVisibleClips(window.GetNamedControl<ComboBox>("Appearance"), window) ||
                    !FitsVisibleClips(window.GetNamedControl<ComboBox>("DefinitionLocale"), window) ||
                    !FitsVisibleClips(window.GetNamedControl<ComboBox>("AccentSelector"), window);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(clipped).IsFalse();
    }

    [Test]
    [NotInParallel]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task CompactContextSelectorsFitAtRestAndRemainReachableByTab(string locale)
    {
        var clipped = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 600, Height = 540 };
            window.Resources["WorkspaceTextSize"] = 28d;
            try
            {
                window.Show();
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences(includeArabic: true)).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The compact context layout fixture did not load.");
                shell.Workspace.SelectedLocale = locale;
                if (shell.Workspace.SelectedLocale != locale)
                    throw new InvalidOperationException("The compact context fixture did not select the requested locale.");
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var selectors = ContextSelectors.Select(window.GetNamedControl<ComboBox>).ToArray();
                var failures = selectors.Where(selector => !FitsVisibleClips(selector, window))
                    .Select(selector => $"{selector.Name}: resting layout").ToList();
                if (!selectors[0].Focus(NavigationMethod.Tab))
                    throw new InvalidOperationException("The first context selector could not receive keyboard focus.");

                for (int i = 0; i < selectors.Length; i++)
                {
                    if (i > 0)
                    {
                        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
                        window.KeyRelease(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
                    }
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    if (!selectors[i].IsFocused || !FitsVisibleClips(selectors[i], window))
                        failures.Add($"{selectors[i].Name}: keyboard traversal");
                }
                return failures;
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(clipped).IsEmpty();
    }

    [Test]
    [NotInParallel]
    public async Task ConfigureHasOnePrimaryReviewActionAndReviewDoesNotRepeatIt()
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            using var window = new MainWindow { DataContext = shell, Width = 960, Height = 800 };
            try
            {
                window.Show();
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The review action fixture did not load.");
                var actions = window.GetNamedControl<WorkspaceActionBar>("PersistentWorkspaceActions");
                string[] VisiblePrimaryActions()
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    return actions.GetVisualDescendants().OfType<Button>()
                        .Where(button => button.IsEffectivelyVisible && button.Classes.Contains("primary"))
                        .Select(button => button.Name ?? "(unnamed)").ToArray();
                }
                var configure = VisiblePrimaryActions();
                shell.Navigation.Layout.ReviewCommand.Execute(null);
                return (configure, review: VisiblePrimaryActions());
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.configure).IsEquivalentTo(["ReviewWorkspace"]);
        await Assert.That(result.review).IsEmpty();
    }

    [Test]
    [NotInParallel]
    [Arguments("en", 600, 540, 2.0)]
    [Arguments("ar", 600, 540, 2.0)]
    [Arguments("ar", 900, 700, 1.5)]
    public async Task EnlargedConfigureKeepsItsToolbarAndPrimaryActionsUnclipped(
        string locale, int width, int height, double textScale)
    {
        var clipped = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = width, Height = height };
            window.Resources["WorkspaceTextSize"] = 14d * textScale;
            window.Resources["WorkspaceHeadingSize"] = 24d * textScale;
            window.Resources["WorkspaceTitleSize"] = 26d * textScale;
            try
            {
                window.Show();
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences(includeArabic: true)).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The layout fixture did not load.");
                shell.Workspace.SelectedLocale = locale;
                if (shell.Workspace.SelectedLocale != locale)
                    throw new InvalidOperationException("The Configure fixture did not select the requested locale.");
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var actions = PrimaryActions.Select(window.GetNamedControl<Button>)
                    .Append(window.GetNamedControl<Button>("ConfigureTools"));

                return actions.Where(action => !FitsVisibleClips(action, window))
                    .Select(action => action.Name).ToArray();
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(clipped).IsEmpty();
    }

    private static bool FitsVisibleClips(Control control, Window window)
    {
        if (!control.IsEffectivelyVisible || control.Bounds.Width <= 0 || control.Bounds.Height <= 0)
            return false;
        return control.GetVisualAncestors().Where(ancestor => ancestor.ClipToBounds || ancestor == window)
            .All(ancestor =>
            {
                var first = control.TranslatePoint(default, ancestor);
                var last = control.TranslatePoint(new Point(x: control.Bounds.Width, y: control.Bounds.Height), ancestor);
                return first is { } a && last is { } b &&
                    Math.Min(val1: a.X, val2: b.X) >= -1 && Math.Min(val1: a.Y, val2: b.Y) >= -1 &&
                    Math.Max(val1: a.X, val2: b.X) <= ancestor.Bounds.Width + 1 &&
                    Math.Max(val1: a.Y, val2: b.Y) <= ancestor.Bounds.Height + 1;
            });
    }

    [Test]
    [NotInParallel]
    [Arguments("en", 600, 540, 2.0, true)]
    [Arguments("ar", 900, 700, 1.5, false)]
    [Arguments("en", 1440, 900, 1.0, true)]
    public async Task FooterShowsLiveDirtyAndProtectedSaveStateAcrossWidths(
        string locale, int width, int height, double textScale, bool saveAvailable)
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root(protectedOutputAvailable: saveAvailable);
            using var window = new MainWindow { DataContext = shell, Width = width, Height = height };
            window.Resources["WorkspaceTextSize"] = 14d * textScale;
            window.Resources["WorkspaceHeadingSize"] = 24d * textScale;
            window.Resources["WorkspaceTitleSize"] = 26d * textScale;
            try
            {
                window.Show();
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences(includeArabic: true)).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The footer fixture did not load.");
                shell.Workspace.SelectedLocale = locale;
                var footer = window.GetNamedControl<WorkspaceActionBar>("PersistentWorkspaceActions");
                var capability = window.GetNamedControl<TextBlock>("ProtectedCapability");
                void Layout()
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }
                bool DirtyNoticeVisible() => footer.GetVisualDescendants().OfType<TextBlock>().Any(text =>
                    text.IsEffectivelyVisible && text.Text == shell.Workspace.Strings["WorkspaceChanged"]);

                Layout();
                bool startsClean = !DirtyNoticeVisible() && !capability.IsEffectivelyVisible;
                shell.Workspace.Fields.Single(item => item.Id == "name").Text = "Synthetic footer edit";
                Layout();
                bool configureDirty = DirtyNoticeVisible() && !capability.IsEffectivelyVisible;
                shell.Navigation.Layout.ReviewCommand.Execute(null);
                Layout();
                string capabilityKey = saveAvailable ? "ProtectedSaveAvailable" : "ProtectedSaveUnavailable";
                bool reviewState = DirtyNoticeVisible() && capability.IsEffectivelyVisible &&
                    capability.Text == shell.Workspace.Strings[capabilityKey];
                shell.Workspace.UndoCommand.Execute(null);
                Layout();
                return (locale: shell.Workspace.SelectedLocale, startsClean, configureDirty, reviewState,
                    undoClearedDirty: !DirtyNoticeVisible());
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(observed.locale).IsEqualTo(locale);
        await Assert.That(observed.startsClean).IsTrue();
        await Assert.That(observed.configureDirty).IsTrue();
        await Assert.That(observed.reviewState).IsTrue();
        await Assert.That(observed.undoClearedDirty).IsTrue();
    }

    [Test]
    [NotInParallel]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task CompactConfigureStatusDetailsAreReachableAndScrollableByKeyboard(string locale)
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 600, Height = 540 };
            window.Resources["WorkspaceTextSize"] = 28d;
            window.Resources["WorkspaceHeadingSize"] = 48d;
            window.Resources["WorkspaceTitleSize"] = 52d;
            try
            {
                window.Show();
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences(includeArabic: true)).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The status layout fixture did not load.");
                shell.Workspace.SelectedLocale = locale;
                if (shell.Workspace.SelectedLocale != locale)
                    throw new InvalidOperationException("The compact footer fixture did not select the requested locale.");
                shell.Workspace.Form!.EditValue(["name"], "compact-status-fixture");
                shell.Workspace.Validate();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var status = window.GetNamedControl<TextBlock>("Status");
                var details = status.GetVisualAncestors().OfType<ScrollViewer>().First();
                var correction = window.GetNamedControl<Button>("NextCorrection");
                var review = window.GetNamedControl<Button>("ReviewWorkspace");
                if (!(correction.IsEffectivelyEnabled ? correction : review).Focus())
                    throw new InvalidOperationException("The last enabled Configure action could not receive keyboard focus.");

                window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
                window.KeyRelease(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
                bool reachedDetails = ReferenceEquals(objA: window.FocusManager?.GetFocusedElement(), objB: details);
                double offsetBefore = details.Offset.Y;
                window.KeyPress(Key.PageDown, RawInputModifiers.None, PhysicalKey.PageDown, null);
                window.KeyRelease(Key.PageDown, RawInputModifiers.None, PhysicalKey.PageDown, null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                return (overflows: details.Extent.Height > details.Viewport.Height, reachedDetails,
                    scrolled: details.Offset.Y > offsetBefore, correctionVisible: FitsVisibleClips(correction, window));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.overflows).IsTrue();
        await Assert.That(result.reachedDetails).IsTrue();
        await Assert.That(result.scrolled).IsTrue();
        await Assert.That(result.correctionVisible).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task OpenDoesNotOfferConfigurationActionsWhileRetainingItsWorkspace()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 840, Height = 600 };
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true);
                Dispatcher.UIThread.RunJobs();
                var active = shell.Workspace.Form;
                var configureCanValidate = window.GetVisualDescendants().OfType<Button>()
                    .Any(button => button.Name == "Validate" && button.IsEffectivelyVisible);

                shell.Navigation.Layout.OpenCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var openHasActions = window.GetVisualDescendants().OfType<Button>()
                    .Any(button => button.Name is "Validate" or "Cancel" && button.IsEffectivelyVisible);
                return (configureCanValidate, openHasActions, activeRetained: active is not null &&
                    ReferenceEquals(objA: active, objB: shell.Workspace.Form));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(observed.activeRetained).IsTrue();
        await Assert.That(observed.configureCanValidate).IsTrue();
        await Assert.That(observed.openHasActions).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task SettingsButtonOpensSettingsWorkspaceWithLeftSidebarSections()
    {
        var result = await DesktopHeadless.Session.Dispatch(() =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 700 };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var settingsButton = window.GetNamedControl<SukiUI.Controls.SukiSideMenuItem>("SettingsStage");
                bool settingsInitiallyVisible = settingsButton.IsEffectivelyVisible && settingsButton.IsEnabled;
                window.GetNamedControl<SukiUI.Controls.SukiSideMenu>("StageRail").SelectedItem =
                    window.GetNamedControl<SukiUI.Controls.SukiSideMenuItem>("SettingsStage");
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var settingsRail = window.GetNamedControl<ListBox>("SettingsSectionRail");
                var settingsView = window.GetLogicalDescendants().OfType<SettingsWorkspaceView>().Single();
                bool railVisibleWide = settingsRail.IsEffectivelyVisible;
                int sectionCount = settingsRail.ItemCount;

                settingsRail.SelectedIndex = 2;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                bool switchedToKeyboard = shell.Navigation.Layout.SettingsNavigation.IsKeyboardSettings;

                window.Width = 600;
                window.Height = 540;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var compactSelector = window.GetNamedControl<ComboBox>("SettingsSectionSelector");

                return (
                    settingsInitiallyVisible,
                    stageIsSettings: shell.Navigation.Layout.Stage == DesktopWorkspaceStage.Settings,
                    viewVisible: settingsView.IsEffectivelyVisible,
                    railVisibleWide,
                    sectionCount,
                    switchedToKeyboard,
                    narrowRailHidden: !settingsRail.IsEffectivelyVisible,
                    narrowSelectorVisible: compactSelector.IsEffectivelyVisible);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.settingsInitiallyVisible).IsTrue();
        await Assert.That(result.stageIsSettings).IsTrue();
        await Assert.That(result.viewVisible).IsTrue();
        await Assert.That(result.railVisibleWide).IsTrue();
        await Assert.That(result.sectionCount).IsEqualTo(4);
        await Assert.That(result.switchedToKeyboard).IsTrue();
        await Assert.That(result.narrowRailHidden).IsTrue();
        await Assert.That(result.narrowSelectorVisible).IsTrue();
    }

    private static async Task<Definition> LoadBundledEventDefinitionAsync()
    {
        using var provider = new EmbeddedDefinitionStoreProvider();
        IReadOnlyList<DefinitionStoreProject> projects = await provider.LoadAsync().ConfigureAwait(continueOnCapturedContext: true);
        DefinitionStoreProject project = projects.Single(item => item.ProjectId == "islamu-event");
        DefinitionStoreResult opened = await provider.OpenAsync(project.ProjectId, project.Revisions[0].Revision).ConfigureAwait(continueOnCapturedContext: true);
        return ((DefinitionStoreSuccess)opened).Definition;
    }
}
