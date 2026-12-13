namespace Configurator.Desktop.Tests;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Desktop.Composition;
using Configurator.Desktop.Views.Windows;

internal sealed class DesktopThemeTests
{
    public static AppBuilder BuildAvaloniaApp() => DesktopApplicationTests.BuildAvaloniaApp();

    [Test]
    [NotInParallel]
    [Arguments(1)]
    [Arguments(2)]
    public async Task ShortcutInstructionsHaveAnOpaqueReadableSurfaceOverTheSettingsPage(int appearance)
    {
        var observed = await DesktopHeadless.Session.Dispatch(() =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 1240, Height = 920 };
            int previous = shell.AppearanceIndex;
            try
            {
                window.Show();
                shell.AppearanceIndex = appearance;
                shell.OpenShortcutsHelpCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var sheet = window.GetVisualDescendants().OfType<StackPanel>()
                    .Single(panel => panel.Name == "ShortcutsSheetPanel" && panel.IsEffectivelyVisible);
                var instructions = sheet.Children.OfType<TextBlock>().Last();
                var surface = instructions.GetVisualAncestors()
                    .TakeWhile(parent => parent is not SukiUI.Controls.SukiDialogHost)
                    .Select(parent => parent switch
                    {
                        Border border => border.Background,
                        Panel panel => panel.Background,
                        _ => null
                    }).OfType<ISolidColorBrush>().FirstOrDefault(brush => brush.Color.A == 255 && brush.Opacity == 1);
                int visibleCopies = window.GetVisualDescendants().OfType<TextBlock>()
                    .Count(block => block.IsEffectivelyVisible && block.Text == instructions.Text);
                return (visibleCopies, opaque: surface is not null,
                    contrast: surface is not null && instructions.Foreground is ISolidColorBrush ink
                        ? Contrast(first: surface.Color, second: ink.Color) : 0d);
            }
            finally
            {
                shell.AppearanceIndex = previous;
                window.Close();
            }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(observed.visibleCopies).IsEqualTo(1);
        await Assert.That(observed.opaque).IsTrue();
        await Assert.That(observed.contrast).IsGreaterThanOrEqualTo(4.5d);
    }

    [Test]
    [NotInParallel]
    [Arguments(1)]
    [Arguments(2)]
    public async Task TextEditorBoundaryAndKeyboardFocusContrastWithItsSurface(int appearance)
    {
        var contrasts = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 1100, Height = 800 };
            int previousAppearance = shell.AppearanceIndex;
            try
            {
                window.Show();
                shell.AppearanceIndex = appearance;
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var editor = window.GetVisualDescendants().OfType<TextBox>()
                    .First(control => control.IsEffectivelyVisible);
                var optional = window.GetNamedControl<CheckBox>("OptionalEditors");
                optional.Focus(NavigationMethod.Tab);
                Dispatcher.UIThread.RunJobs();
                bool accessibleUnchecked = optional.IsChecked == false && optional.IsFocused;
                Color fill = ((ISolidColorBrush)editor.Background!).Color;
                Color rest = ((ISolidColorBrush)editor.BorderBrush!).Color;
                editor.Focus(NavigationMethod.Tab);
                Dispatcher.UIThread.RunJobs();
                Color focus = ((ISolidColorBrush)editor.BorderBrush!).Color;
                return (rest: Contrast(first: fill, second: rest), focus: Contrast(first: fill, second: focus),
                    focusDistinct: editor.IsFocused && rest != focus, accessibleUnchecked);
            }
            finally
            {
                shell.AppearanceIndex = previousAppearance;
                window.Close();
            }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(contrasts.rest).IsGreaterThanOrEqualTo(3d);
        await Assert.That(contrasts.focus).IsGreaterThanOrEqualTo(3d);
        await Assert.That(contrasts.focusDistinct).IsTrue();
        await Assert.That(contrasts.accessibleUnchecked).IsTrue();
    }

    private static double Contrast(Color first, Color second)
    {
        static double Linear(byte value)
        {
            double channel = value / 255d;
            return channel <= 0.04045 ? channel / 12.92 : Math.Pow(x: (channel + 0.055) / 1.055, y: 2.4);
        }
        static double Luminance(Color color) =>
            0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);

        double a = Luminance(first), b = Luminance(second);
        return (Math.Max(val1: a, val2: b) + 0.05) / (Math.Min(val1: a, val2: b) + 0.05);
    }

    [Test]
    [NotInParallel]
    [Arguments(1)]
    [Arguments(2)]
    public async Task OptionalEditorsCheckboxKeepsAReadableBoundaryAndKeyboardFocus(int appearance)
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell, Width = 900, Height = 700 };
            int previousAppearance = shell.AppearanceIndex;
            try
            {
                window.Show();
                shell.AppearanceIndex = appearance;
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The checkbox layout fixture did not load.");
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var checkbox = window.GetNamedControl<CheckBox>("OptionalEditors");
                checkbox.IsChecked = false;
                var indicator = checkbox.GetVisualDescendants().OfType<Border>()
                    .Single(border => border.Name == "CheckIndicator");
                var border = ((ISolidColorBrush)indicator.BorderBrush!).Color;
                var fill = ((ISolidColorBrush)indicator.Background!).Color;
                bool focus = checkbox.Focus(NavigationMethod.Tab);
                Dispatcher.UIThread.RunJobs();
                return (contrast: Contrast(first: border, second: fill),
                    visible: indicator.IsEffectivelyVisible && indicator.Bounds.Width >= 16 &&
                        indicator.Bounds.Height >= 16,
                    focused: focus && checkbox.IsFocused && checkbox.IsChecked == false);
            }
            finally
            {
                shell.AppearanceIndex = previousAppearance;
                window.Close();
            }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(observed.visible).IsTrue();
        await Assert.That(observed.focused).IsTrue();
        await Assert.That(observed.contrast).IsGreaterThanOrEqualTo(3d);
    }

    [Test]
    [NotInParallel]
    public async Task BuiltInAccentChangesTheRenderedSettingsAndTitleBarTogether()
    {
        var result = await DesktopHeadless.Session.Dispatch(() =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                shell.Navigation.Layout.SettingsCommand.Execute(null);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var settings = window.GetVisualDescendants().OfType<ComboBox>().SingleOrDefault(control => control.Name == "SettingsAccentSelector" && control.IsEffectivelyVisible);
                var titleBar = window.FindNamedControl<ComboBox>("AccentSelector");
                if (settings is null || titleBar is null || settings.ItemCount < 2)
                    return (available: false, synchronized: false, changed: false);

                Color? before = EffectivePrimaryColor(window);
                settings.SelectedIndex = settings.SelectedIndex == 0 ? 1 : 0;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Color? after = EffectivePrimaryColor(window);
                return (available: settings.IsEffectivelyVisible && titleBar.IsEffectivelyVisible,
                    synchronized: titleBar.SelectedIndex == settings.SelectedIndex,
                    changed: before.HasValue && after.HasValue && before != after);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.available).IsTrue();
        await Assert.That(result.synchronized).IsTrue();
        await Assert.That(result.changed).IsTrue();
    }

    private static Color? EffectivePrimaryColor(Window window) =>
        window.TryFindResource("SukiPrimaryColor", window.ActualThemeVariant, out var resource) && resource is Color color
            ? color
            : null;

    [Test]
    [NotInParallel]
    public async Task ClosingAWindowRetiresItsAppearanceBindingWithoutResettingTheSession()
    {
        var result = await DesktopHeadless.Session.Dispatch(() =>
        {
            var application = (App)Application.Current!;
            using var closedShell = DesktopTestContext.Root();
            var closedWindow = new MainWindow { DataContext = closedShell };
            closedWindow.Show();
            closedWindow.GetNamedControl<ComboBox>("Appearance").SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs();
            bool dark = closedWindow.ActualThemeVariant == ThemeVariant.Dark;
            closedWindow.Close();
            Dispatcher.UIThread.RunJobs();
            bool detached = closedWindow.DataContext is null;
            int retiredNotifications = 0;
            closedShell.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(closedShell.AppearanceIndex))
                    retiredNotifications++;
            };
            using var nextShell = DesktopTestContext.Root();
            var nextWindow = new MainWindow { DataContext = nextShell };
            try
            {
                nextWindow.Show();
                var selector = nextWindow.GetNamedControl<ComboBox>("Appearance");
                bool reused = selector.SelectedIndex == 2 && nextWindow.ActualThemeVariant == ThemeVariant.Dark;
                selector.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();
                bool light = nextWindow.ActualThemeVariant == ThemeVariant.Light;
                selector.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();
                bool followsSystem = application.RequestedThemeVariant == ThemeVariant.Default;
                return (dark, detached, reused, light, followsSystem, retiredNotifications);
            }
            finally { nextWindow.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.dark).IsTrue();
        await Assert.That(result.detached).IsTrue();
        await Assert.That(result.reused).IsTrue();
        await Assert.That(result.light).IsTrue();
        await Assert.That(result.followsSystem).IsTrue();
        await Assert.That(result.retiredNotifications).IsEqualTo(0);
    }
}
