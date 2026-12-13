namespace Configurator.Desktop.Tests.Interaction;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Core.Definitions;
using Configurator.Desktop.Views.Panels;
using Configurator.Desktop.Views.Windows;

internal sealed partial class MainWindowLayoutTests
{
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
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true);
                Dispatcher.UIThread.RunJobs();
                var workspace = shell.Workspace.Form;
                bool synchronized = configure.IsEffectivelyVisible && review.IsEffectivelyVisible &&
                    configure.IsEffectivelyEnabled && review.IsEffectivelyEnabled && ReferenceEquals(objA: rail.SelectedItem, objB: configure);
                rail.SelectedItem = rail.Items[3];
                Dispatcher.UIThread.RunJobs();
                synchronized &= shell.Navigation.Layout.IsSettings;
                rail.SelectedItem = configure;
                Dispatcher.UIThread.RunJobs();
                return (available, synchronized: synchronized && shell.Navigation.Layout.IsConfigure,
                    sameWorkspace: workspace is not null && ReferenceEquals(objA: workspace, objB: shell.Workspace.Form));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(observed.available).IsTrue();
        await Assert.That(observed.synchronized).IsTrue();
        await Assert.That(observed.sameWorkspace).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task HeaderAndSectionRailStayFixedWhileBodyScrollsAndRailScrollsIndependently()
    {
        Definition definition = await LoadBundledEventDefinitionAsync().ConfigureAwait(continueOnCapturedContext: true);
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 560 };
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(definition.CanonicalBytes.ToArray()).ConfigureAwait(continueOnCapturedContext: true);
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

                bodyScroll.Offset = new Vector(x: 0, y: 220);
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
                    railScroll.Offset = new Vector(x: 0, y: 120);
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
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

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
        Definition definition = await LoadBundledEventDefinitionAsync().ConfigureAwait(continueOnCapturedContext: true);
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 700 };
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(definition.CanonicalBytes.ToArray()).ConfigureAwait(continueOnCapturedContext: true);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var rail = window.GetNamedControl<ListBox>("SectionRail");
                var bodyScroll = window.GetNamedControl<ScrollViewer>("WorkspaceScroll");
                var selector = window.GetNamedControl<ComboBox>("SectionSelector");
                var stageBody = window.GetNamedControl<Grid>("StageBody");
                bool configureWideRail = rail.IsEffectivelyVisible;

                shell.Navigation.Layout.OpenCommand.Execute(null);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                bool openRailHidden = !rail.IsEffectivelyVisible;
                double openBodyLeftX = bodyScroll.TranslatePoint(default, stageBody)!.Value.X;

                shell.Navigation.Layout.ReviewCommand.Execute(null);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                bool reviewRailHidden = !rail.IsEffectivelyVisible;
                double reviewBodyLeftX = bodyScroll.TranslatePoint(default, stageBody)!.Value.X;

                shell.Navigation.Layout.ConfigureCommand.Execute(null);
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
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.configureWideRail).IsTrue();
        await Assert.That(result.openRailHidden).IsTrue();
        await Assert.That(result.reviewRailHidden).IsTrue();
        await Assert.That(result.openFullWidth).IsTrue();
        await Assert.That(result.reviewFullWidth).IsTrue();
        await Assert.That(result.narrowRailHidden).IsTrue();
        await Assert.That(result.narrowSelectorVisible).IsTrue();
    }
}
