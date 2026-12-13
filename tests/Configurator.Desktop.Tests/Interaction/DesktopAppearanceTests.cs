namespace Configurator.Desktop.Tests;

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Desktop.ViewModels.Items;
using Configurator.Desktop.Views.Windows;

internal sealed class DesktopAppearanceTests
{
    public static Avalonia.AppBuilder BuildAvaloniaApp() => DesktopApplicationTests.BuildAvaloniaApp();

    [Test]
    [NotInParallel]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task IntakeUsesHostProviderLanguageAndDirectionBeforeDefinitionAdmission(string locale)
    {
        var result = await DesktopHeadless.Session.Dispatch(() =>
        {
            CultureInfo previous = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
            try
            {
                using var shell = DesktopTestContext.Root();
                var window = new MainWindow { DataContext = shell };
                try
                {
                    window.Show();
                    window.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();
                    string label = window.GetNamedControl<SukiUI.Controls.SukiSideMenuItem>("OpenStage").Header?.ToString() ?? "";
                    return (arabic: label.Any(character => character is >= '\u0600' and <= '\u06ff'),
                        rtl: window.FlowDirection == FlowDirection.RightToLeft,
                        pathLtr: window.GetNamedControl<TextBox>("DefinitionPath").FlowDirection == FlowDirection.LeftToRight,
                        pinArabic: shell.Loader.DefinitionPin.Any(character => character is >= '\u0600' and <= '\u06ff'),
                        culture: CultureInfo.CurrentUICulture.Name);
                }
                finally { window.Close(); }
            }
            finally { CultureInfo.CurrentUICulture = previous; }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.arabic).IsEqualTo(locale == "ar");
        await Assert.That(result.rtl).IsEqualTo(locale == "ar");
        await Assert.That(result.pinArabic).IsEqualTo(locale == "ar");
        await Assert.That(result.pathLtr).IsTrue();
        await Assert.That(result.culture).IsEqualTo(locale);
    }

    [Test]
    [NotInParallel]
    public async Task AppearanceSelectorOffersThreeSessionChoicesWithoutChangingPreparedWorkspace()
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(ViewModels.DefinitionEditingTests.Definition().CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
            await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
            var preparation = shell.Publisher.Preparation;
            long revision = shell.Workspace.Form!.InputRevision;
            var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                var selector = window.FindNamedControl<ComboBox>("Appearance");
                bool startsSystem = selector?.SelectedIndex == 0;
                bool dark = false;
                bool localized = false;
                if (selector is not null)
                {
                    selector.Focus();
                    selector.SelectedIndex = 2;
                    Dispatcher.UIThread.RunJobs();
                    dark = Application.Current!.RequestedThemeVariant == ThemeVariant.Dark;
                    string? english = ((ComboBoxItem)selector.Items[2]!).Content?.ToString();
                    shell.Workspace.SelectedLocale = "ar";
                    Dispatcher.UIThread.RunJobs();
                    string? arabic = ((ComboBoxItem)selector.Items[2]!).Content?.ToString();
                    localized = english != arabic && arabic?.Any(c => c is >= '\u0600' and <= '\u06ff') == true &&
                        selector.SelectedIndex == 2 && selector.IsFocused;
                }
                return (present: selector is { ItemCount: 3 }, startsSystem,
                    selected: selector?.SelectedIndex == 2, dark, localized,
                    preserved: revision == shell.Workspace.Form.InputRevision &&
                        preparation is not null && ReferenceEquals(objA: preparation, objB: shell.Publisher.Preparation));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.present).IsTrue();
        await Assert.That(result.startsSystem).IsTrue();
        await Assert.That(result.selected).IsTrue();
        await Assert.That(result.dark).IsTrue();
        await Assert.That(result.localized).IsTrue();
        await Assert.That(result.preserved).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task AppearanceSelectorChangesTheResolvedSukiBackgroundBetweenLightAndDark()
    {
        var result = await DesktopHeadless.Session.Dispatch(() =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                var selector = window.GetNamedControl<ComboBox>("Appearance");
                Color BackgroundAt(int index)
                {
                    selector.SelectedIndex = index;
                    Dispatcher.UIThread.RunJobs();
                    return window.TryFindResource("SukiCardBackground", window.ActualThemeVariant, out object? value) &&
                        value is Color color
                        ? color
                        : throw new InvalidOperationException("The SukiUI card surface did not resolve to a color.");
                }
                Color light = BackgroundAt(1);
                ThemeVariant lightVariant = window.ActualThemeVariant;
                Color dark = BackgroundAt(2);
                ThemeVariant darkVariant = window.ActualThemeVariant;
                return (light, lightVariant, dark, darkVariant, lightAgain: BackgroundAt(1));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.lightVariant).IsEqualTo(ThemeVariant.Light);
        await Assert.That(result.darkVariant).IsEqualTo(ThemeVariant.Dark);
        await Assert.That(result.dark).IsNotEqualTo(result.light);
        await Assert.That(result.lightAgain).IsEqualTo(result.light);
    }

    [Test]
    [NotInParallel]
    public async Task SystemAppearanceResolvesThePlatformVariantAgainAfterAnExplicitOverride()
    {
        var rendered = await DesktopHeadless.Session.Dispatch(() =>
        {
            var application = Application.Current!;
            var platformTheme = application.PlatformSettings!.GetColorValues().ThemeVariant == PlatformThemeVariant.Dark
                ? ThemeVariant.Dark : ThemeVariant.Light;
            using var shell = DesktopTestContext.Root();
            using var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                ThemeVariant EffectiveTheme()
                {
                    Dispatcher.UIThread.RunJobs();
                    return window.ActualThemeVariant;
                }

                var initialSystem = EffectiveTheme();
                shell.AppearanceIndex = 1;
                var explicitLight = EffectiveTheme();
                shell.AppearanceIndex = 2;
                var explicitDark = EffectiveTheme();
                shell.AppearanceIndex = 0;
                var resumedSystem = EffectiveTheme();
                return (platformTheme, initialSystem, explicitLight, explicitDark, resumedSystem, application.RequestedThemeVariant);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(rendered.initialSystem).IsEqualTo(rendered.platformTheme);
        await Assert.That(rendered.explicitLight).IsEqualTo(ThemeVariant.Light);
        await Assert.That(rendered.explicitDark).IsEqualTo(ThemeVariant.Dark);
        await Assert.That(rendered.resumedSystem).IsEqualTo(rendered.platformTheme);
        await Assert.That(rendered.RequestedThemeVariant).IsEqualTo(ThemeVariant.Default);
    }

    [Test]
    [NotInParallel]
    public async Task SettingsLayoutHeadingFollowsWorkspaceLanguage()
    {
        string? heading = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(ViewModels.DefinitionEditingTests.Definition().CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
                shell.Workspace.SelectedLocale = "ar";
                shell.Navigation.Layout.SettingsCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var layout = window.GetVisualDescendants().OfType<SukiUI.Controls.SettingsLayout>()
                    .Single(control => control.IsEffectivelyVisible);
                return layout.GetVisualDescendants().OfType<TextBlock>()
                    .FirstOrDefault(label => label.IsEffectivelyVisible)?.Text;
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(heading).IsEqualTo("الإعدادات");
    }

    [Test]
    [NotInParallel]
    public async Task SettingsRetainDefaultNamingAndKeyboardShortcutsWithEnlargedText()
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(ViewModels.DefinitionEditingTests.Definition().CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
            var window = new MainWindow { DataContext = shell, Width = 1280, Height = 860 };
            try
            {
                window.Show();
                shell.Navigation.Layout.SettingsCommand.Execute(null);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                ComboBox? namingSelector = window.GetVisualDescendants().OfType<ComboBox>()
                    .SingleOrDefault(control => control.Name == "SettingsDefaultNamingSelector" && control.IsEffectivelyVisible);
                var namingLabel = window.GetVisualDescendants().OfType<TextBlock>().Single(label =>
                    label.IsEffectivelyVisible && label.Text == shell.Workspace.Strings["SettingsDefaultNamingLabel"]);
                double enlargedFontSize = namingLabel.FontSize * 2;
                window.Resources["WorkspaceTextSize"] = enlargedFontSize;

                shell.DefaultNamingMode = Configurator.Presentation.WorkspaceNamingMode.Technical;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                bool namingLabelScales = namingLabel.FontSize == enlargedFontSize && namingLabel.Bounds.Height > 0;
                bool fourStagesPresent =
                    window.FindNamedControl<SukiUI.Controls.SukiSideMenuItem>("OpenStage") is not null &&
                    window.FindNamedControl<SukiUI.Controls.SukiSideMenuItem>("ConfigureStage") is not null &&
                    window.FindNamedControl<SukiUI.Controls.SukiSideMenuItem>("ReviewStage") is not null &&
                    window.FindNamedControl<SukiUI.Controls.SukiSideMenuItem>("SettingsStage") is not null;

                shell.Navigation.Layout.SettingsNavigation.SelectedSettingsSection = shell.Navigation.Layout.SettingsNavigation.SettingsSections
                    .Single(section => section.Id == DesktopSettingsSectionId.KeyboardAndDialogs);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Button? shortcutsButton = window.GetVisualDescendants().OfType<Button>()
                    .SingleOrDefault(control => control.Name == "SettingsShortcutsButton" && control.IsEffectivelyVisible);
                shortcutsButton?.Command?.Execute(shortcutsButton.CommandParameter);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                return (hasNamingSelector: namingSelector is { ItemCount: 2 },
                    hasShortcutsButton: shortcutsButton is not null,
                    shortcutsActive: shell.Navigation.Layout.SettingsNavigation.IsKeyboardSettings && shell.ShortcutsDialogOpen,
                    namingLabelScales,
                    workspaceNamingSynced: shell.Workspace.NamingMode == Configurator.Presentation.WorkspaceNamingMode.Technical,
                    fourStagesPresent);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.hasNamingSelector).IsTrue();
        await Assert.That(result.hasShortcutsButton).IsTrue();
        await Assert.That(result.shortcutsActive).IsTrue();
        await Assert.That(result.namingLabelScales).IsTrue();
        await Assert.That(result.workspaceNamingSynced).IsTrue();
        await Assert.That(result.fourStagesPresent).IsTrue();
    }
}
