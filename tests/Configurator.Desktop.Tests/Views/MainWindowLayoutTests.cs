namespace Configurator.Desktop.Tests.Views;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Core.Definitions;
using Configurator.Desktop.ViewModels;
using Configurator.Desktop.Views;
using Configurator.Presentation.Store;

public sealed class MainWindowLayoutTests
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
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences(includeArabic: true)))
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
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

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
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences(includeArabic: true)))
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
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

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
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()))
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
                shell.Navigation.ReviewCommand.Execute(null);
                return (configure, review: VisiblePrimaryActions());
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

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
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences(includeArabic: true)))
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
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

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
                var last = control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), ancestor);
                return first is { } a && last is { } b &&
                    Math.Min(a.X, b.X) >= -1 && Math.Min(a.Y, b.Y) >= -1 &&
                    Math.Max(a.X, b.X) <= ancestor.Bounds.Width + 1 &&
                    Math.Max(a.Y, b.Y) <= ancestor.Bounds.Height + 1;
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
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences(includeArabic: true)))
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
                shell.Navigation.ReviewCommand.Execute(null);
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
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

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
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences(includeArabic: true)))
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
                bool reachedDetails = ReferenceEquals(window.FocusManager?.GetFocusedElement(), details);
                double offsetBefore = details.Offset.Y;
                window.KeyPress(Key.PageDown, RawInputModifiers.None, PhysicalKey.PageDown, null);
                window.KeyRelease(Key.PageDown, RawInputModifiers.None, PhysicalKey.PageDown, null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                return (overflows: details.Extent.Height > details.Viewport.Height, reachedDetails,
                    scrolled: details.Offset.Y > offsetBefore, correctionVisible: FitsVisibleClips(correction, window));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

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
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences());
                Dispatcher.UIThread.RunJobs();
                var active = shell.Workspace.Form;
                var configureCanValidate = window.GetVisualDescendants().OfType<Button>()
                    .Any(button => button.Name == "Validate" && button.IsEffectivelyVisible);

                shell.Navigation.OpenCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var openHasActions = window.GetVisualDescendants().OfType<Button>()
                    .Any(button => button.Name is "Validate" or "Cancel" && button.IsEffectivelyVisible);
                return (configureCanValidate, openHasActions, activeRetained: active is not null &&
                    ReferenceEquals(active, shell.Workspace.Form));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        await Assert.That(observed.activeRetained).IsTrue();
        await Assert.That(observed.configureCanValidate).IsTrue();
        await Assert.That(observed.openHasActions).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task StageRailKeepsOneWorkspaceAndSynchronizesWhenSectionsAreAvailable()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
            try
            {
                window.Show();
                window.UpdateLayout();
                var rail = window.FindNamedControl<SukiUI.Controls.SukiSideMenu>("StageRail");
                if (rail is null || rail.ItemCount != 4)
                    return (available: false, synchronized: false, sameWorkspace: false);

                var configure = (Control)rail.Items[1]!;
                var review = (Control)rail.Items[2]!;
                bool available = rail.IsEffectivelyVisible && !configure.IsEffectivelyVisible && !review.IsEffectivelyVisible;
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences());
                Dispatcher.UIThread.RunJobs();
                var workspace = shell.Workspace.Form;
                bool synchronized = configure.IsEffectivelyVisible && review.IsEffectivelyVisible &&
                    configure.IsEffectivelyEnabled && review.IsEffectivelyEnabled && ReferenceEquals(rail.SelectedItem, configure);
                rail.SelectedItem = rail.Items[3];
                Dispatcher.UIThread.RunJobs();
                synchronized &= shell.Navigation.IsSettings;
                rail.SelectedItem = configure;
                Dispatcher.UIThread.RunJobs();
                return (available, synchronized: synchronized && shell.Navigation.IsConfigure,
                    sameWorkspace: workspace is not null && ReferenceEquals(workspace, shell.Workspace.Form));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(observed.available).IsTrue();
        await Assert.That(observed.synchronized).IsTrue();
        await Assert.That(observed.sameWorkspace).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task HeaderAndSectionRailStayFixedWhileBodyScrollsAndRailScrollsIndependently()
    {
        Definition definition = await LoadBundledEventDefinitionAsync();
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 560 };
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(definition.CanonicalBytes.ToArray());
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var openStage = window.GetNamedControl<SukiUI.Controls.SukiSideMenuItem>("OpenStage");
                var settingsStage = window.GetNamedControl<SukiUI.Controls.SukiSideMenuItem>("SettingsStage");
                var appearance = window.GetNamedControl<ComboBox>("Appearance");
                var locale = window.GetNamedControl<ComboBox>("DefinitionLocale");
                var accent = window.GetNamedControl<ComboBox>("AccentSelector");
                bool expanderRemoved = window.FindNamedControl<Expander>("WorkspaceSettings") is null;
                var rail = window.GetNamedControl<ListBox>("SectionRail");
                var bodyScroll = window.GetNamedControl<ScrollViewer>("WorkspaceScroll");

                double headerBeforeY = openStage.TranslatePoint(default, window)!.Value.Y;
                double settingsButtonBeforeY = settingsStage.TranslatePoint(default, window)!.Value.Y;
                double appearanceBeforeY = appearance.TranslatePoint(default, window)!.Value.Y;
                bool headerSingleRow = Math.Abs(appearanceBeforeY - accent.TranslatePoint(default, window)!.Value.Y) < 4 &&
                    Math.Abs(appearanceBeforeY - locale.TranslatePoint(default, window)!.Value.Y) < 4 &&
                    appearance.IsEffectivelyVisible && locale.IsEffectivelyVisible && accent.IsEffectivelyVisible;
                double railBeforeY = rail.TranslatePoint(default, window)!.Value.Y;
                bool railVisible = rail.IsEffectivelyVisible;
                bool railFitsViewport = railBeforeY + rail.Bounds.Height <= window.Bounds.Height + 1;
                var footer = window.GetNamedControl<WorkspaceActionBar>("PersistentWorkspaceActions");
                double footerTop = footer.TranslatePoint(default, window)!.Value.Y;
                double railGap = footerTop - railBeforeY - rail.Bounds.Height;
                double bodyGap = footerTop - bodyScroll.TranslatePoint(default, window)!.Value.Y - bodyScroll.Bounds.Height;

                bodyScroll.Offset = new Vector(0, 220);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                double bodyScrolledY = bodyScroll.Offset.Y;
                double headerAfterBodyScrollY = openStage.TranslatePoint(default, window)!.Value.Y;
                double settingsAfterBodyScrollY = settingsStage.TranslatePoint(default, window)!.Value.Y;
                double appearanceAfterBodyScrollY = appearance.TranslatePoint(default, window)!.Value.Y;
                double railAfterBodyScrollY = rail.TranslatePoint(default, window)!.Value.Y;

                ScrollViewer? railScroll = rail.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
                double railExtentY = railScroll?.Extent.Height ?? 0;
                double railViewportY = railScroll?.Viewport.Height ?? 0;
                if (railScroll is not null)
                {
                    railScroll.Offset = new Vector(0, 120);
                    window.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }

                return (
                    expanderRemoved,
                    headerSingleRow,
                    railVisible,
                    railFitsViewport,
                    railEndsAboveFooter: railGap is >= 0 and <= 24,
                    bodyEndsAboveFooter: bodyGap is >= 0 and <= 24,
                    footerPinned: footer.IsEffectivelyVisible && Math.Abs(footer.TranslatePoint(default, window)!.Value.Y - footerTop) < 0.5,
                    bodyScrolled: bodyScrolledY > 0,
                    headerPinned: Math.Abs(headerBeforeY - headerAfterBodyScrollY) < 0.5 &&
                        Math.Abs(settingsButtonBeforeY - settingsAfterBodyScrollY) < 0.5 &&
                        Math.Abs(appearanceBeforeY - appearanceAfterBodyScrollY) < 0.5,
                    railPinned: Math.Abs(railBeforeY - railAfterBodyScrollY) < 0.5,
                    railCanScrollInternally: railExtentY > railViewportY,
                    railScrolled: (railScroll?.Offset.Y ?? 0) > 0,
                    bodyPreserved: Math.Abs(bodyScroll.Offset.Y - bodyScrolledY) < 0.5,
                    headerStillPinnedAfterRailScroll: Math.Abs(openStage.TranslatePoint(default, window)!.Value.Y - headerBeforeY) < 0.5
                );
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        await Assert.That(result.expanderRemoved).IsTrue();
        await Assert.That(result.headerSingleRow).IsTrue();
        await Assert.That(result.railVisible).IsTrue();
        await Assert.That(result.railFitsViewport).IsTrue();
        await Assert.That(result.railEndsAboveFooter).IsTrue();
        await Assert.That(result.bodyEndsAboveFooter).IsTrue();
        await Assert.That(result.footerPinned).IsTrue();
        await Assert.That(result.bodyScrolled).IsTrue();
        await Assert.That(result.headerPinned).IsTrue();
        await Assert.That(result.railPinned).IsTrue();
        await Assert.That(result.railCanScrollInternally).IsTrue();
        await Assert.That(result.railScrolled).IsTrue();
        await Assert.That(result.bodyPreserved).IsTrue();
        await Assert.That(result.headerStillPinnedAfterRailScroll).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task SectionRailCollapsesOutsideConfigureAndBelowWidthBreakpoint()
    {
        Definition definition = await LoadBundledEventDefinitionAsync();
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 700 };
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(definition.CanonicalBytes.ToArray());
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var rail = window.GetNamedControl<ListBox>("SectionRail");
                var bodyScroll = window.GetNamedControl<ScrollViewer>("WorkspaceScroll");
                var selector = window.GetNamedControl<ComboBox>("SectionSelector");
                var stageBody = window.GetNamedControl<Grid>("StageBody");
                bool configureWideRail = rail.IsEffectivelyVisible;

                shell.Navigation.OpenCommand.Execute(null);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                bool openRailHidden = !rail.IsEffectivelyVisible;
                double openBodyLeftX = bodyScroll.TranslatePoint(default, stageBody)!.Value.X;

                shell.Navigation.ReviewCommand.Execute(null);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                bool reviewRailHidden = !rail.IsEffectivelyVisible;
                double reviewBodyLeftX = bodyScroll.TranslatePoint(default, stageBody)!.Value.X;

                shell.Navigation.ConfigureCommand.Execute(null);
                window.Width = 600;
                window.Height = 540;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                return (
                    configureWideRail,
                    openRailHidden,
                    reviewRailHidden,
                    openFullWidth: openBodyLeftX <= 24,
                    reviewFullWidth: reviewBodyLeftX <= 24,
                    narrowRailHidden: !rail.IsEffectivelyVisible,
                    narrowSelectorVisible: selector.IsEffectivelyVisible);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        await Assert.That(result.configureWideRail).IsTrue();
        await Assert.That(result.openRailHidden).IsTrue();
        await Assert.That(result.reviewRailHidden).IsTrue();
        await Assert.That(result.openFullWidth).IsTrue();
        await Assert.That(result.reviewFullWidth).IsTrue();
        await Assert.That(result.narrowRailHidden).IsTrue();
        await Assert.That(result.narrowSelectorVisible).IsTrue();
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
                bool switchedToKeyboard = shell.Navigation.IsKeyboardSettings;

                window.Width = 600;
                window.Height = 540;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var compactSelector = window.GetNamedControl<ComboBox>("SettingsSectionSelector");

                return (
                    settingsInitiallyVisible,
                    stageIsSettings: shell.Navigation.Stage == DesktopWorkspaceStage.Settings,
                    viewVisible: settingsView.IsEffectivelyVisible,
                    railVisibleWide,
                    sectionCount,
                    switchedToKeyboard,
                    narrowRailHidden: !settingsRail.IsEffectivelyVisible,
                    narrowSelectorVisible: compactSelector.IsEffectivelyVisible);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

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
        IReadOnlyList<DefinitionStoreProject> projects = await provider.LoadAsync();
        DefinitionStoreProject project = projects.Single(item => item.ProjectId == "islamu-event");
        DefinitionStoreResult opened = await provider.OpenAsync(project.ProjectId, project.Revisions[0].Revision);
        return ((DefinitionStoreResult.Success)opened).Definition;
    }
}
