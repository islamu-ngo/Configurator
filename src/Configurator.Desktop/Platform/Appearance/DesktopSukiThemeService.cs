namespace Configurator.Desktop.Platform.Appearance;

using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Resources;
using SukiUI;
using SukiUI.Enums;

/// <summary>Owns Desktop's session appearance without changing workspace state.</summary>
internal sealed class DesktopSukiThemeService : ObservableObject, IDesktopAppearance
{
    private static readonly SukiColor[] Accents = [SukiColor.Blue, SukiColor.Green, SukiColor.Red, SukiColor.Orange];
    private readonly Application _application;
    private readonly SukiTheme _theme;
    private DesktopAppearance _appearance;

    internal DesktopSukiThemeService(Application application, SukiTheme theme)
    {
        _application = application;
        _theme = theme;
    }

    public int AppearanceIndex
    {
        get => (int)_appearance;
        set
        {
            Dispatcher.UIThread.VerifyAccess();
            if (value is < 0 or > 2 || value == AppearanceIndex) return;
            _appearance = (DesktopAppearance)value;
            _application.RequestedThemeVariant = _appearance switch
            {
                DesktopAppearance.Light => ThemeVariant.Light,
                DesktopAppearance.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default
            };
            OnPropertyChanged();
        }
    }

    public int AccentIndex
    {
        get => Array.IndexOf(Accents, _theme.ThemeColor);
        set
        {
            Dispatcher.UIThread.VerifyAccess();
            if ((uint)value >= (uint)Accents.Length || value == AccentIndex) return;
            _theme.ChangeColorTheme(Accents[value]);
            OnPropertyChanged();
        }
    }
}
