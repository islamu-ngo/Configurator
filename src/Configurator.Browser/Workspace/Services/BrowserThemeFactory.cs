namespace Configurator.Browser.Services;

using Configurator.Presentation.Theming;
using MudBlazor;

/// <summary>Projects the selected presentation palette and system contrast into MudBlazor theme tokens.</summary>
internal static class BrowserThemeFactory
{
    private static readonly Typography SharedTypography = new()
    {
        Default = new DefaultTypography
        {
            FontFamily = ["Inter", "system-ui", "-apple-system", "Segoe UI", "sans-serif"],
            FontSize = ".9375rem",
            FontWeight = "400",
            LineHeight = "1.5",
            LetterSpacing = "-.011em"
        },
        H1 = new H1Typography { FontSize = "clamp(1.875rem, 1.5rem + 1.04vw, 2.5rem)", FontWeight = "700", LineHeight = "1.2", LetterSpacing = "-.022em" },
        H2 = new H2Typography { FontSize = "clamp(1.625rem, 1.375rem + 0.625vw, 2rem)", FontWeight = "600", LineHeight = "1.3", LetterSpacing = "-.017em" },
        H3 = new H3Typography { FontSize = "clamp(1.5rem, 1.333rem + 0.42vw, 1.75rem)", FontWeight = "600", LineHeight = "1.3", LetterSpacing = "-.014em" },
        H4 = new H4Typography { FontSize = "clamp(1.25rem, 1.083rem + 0.42vw, 1.5rem)", FontWeight = "600", LineHeight = "1.4" },
        H5 = new H5Typography { FontSize = "clamp(1.125rem, 1.042rem + 0.21vw, 1.25rem)", FontWeight = "600", LineHeight = "1.5" },
        H6 = new H6Typography { FontSize = "1.125rem", FontWeight = "600", LineHeight = "1.6" },
        Body1 = new Body1Typography { FontSize = ".9375rem", LineHeight = "1.6", LetterSpacing = "-.011em" },
        Body2 = new Body2Typography { FontSize = ".875rem", LineHeight = "1.5" },
        Button = new ButtonTypography { FontSize = ".875rem", FontWeight = "500", TextTransform = "none", LetterSpacing = "-.011em" },
        Caption = new CaptionTypography { FontSize = ".8125rem", LineHeight = "1.5" },
        Overline = new OverlineTypography { FontSize = ".75rem", FontWeight = "500", TextTransform = "uppercase", LetterSpacing = ".08em" }
    };

    public static MudTheme Create(ThemePreference preference, bool systemHighContrast)
    {
        ThemePreset preset = ResolvePreset(preference);

        bool highContrastLight = preference.ThemeMode == "lighthighcontrast"
            || (preference.ThemeMode == "system" && (systemHighContrast || preference.ThemeKey == "light-hc"));
        bool highContrastDark = preference.ThemeMode == "darkhighcontrast"
            || (preference.ThemeMode == "system" && (systemHighContrast || preference.ThemeKey == "dark-hc"));

        ThemePalette light = highContrastLight ? preset.LightHighContrastPalette : preset.LightPalette;
        ThemePalette dark = highContrastDark ? preset.DarkHighContrastPalette : preset.DarkPalette;

        return new MudTheme
        {
            PaletteLight = ComposeLight(light),
            PaletteDark = ComposeDark(dark),
            Typography = SharedTypography,
            LayoutProperties = new LayoutProperties
            {
                DefaultBorderRadius = "12px",
                AppbarHeight = "64px"
            }
        };
    }

    private static ThemePreset ResolvePreset(ThemePreference preference) =>
        preference.ThemeKey == ThemePresetCatalog.CustomThemeKey
            && HslColor.TryParseHex(preference.CustomNaturalHex, out _)
            && HslColor.TryParseHex(preference.CustomBrandHex, out _)
            ? ThemePaletteGenerator.CreateCustomPreset(naturalHex: preference.CustomNaturalHex, brandHex: preference.CustomBrandHex)
            : ThemePresetCatalog.GetPresetOrDefault(preference.ThemeKey);

    private static PaletteLight ComposeLight(ThemePalette palette) => new()
    {
        Primary = palette.Primary,
        PrimaryContrastText = palette.PrimaryContrastText,
        Secondary = palette.Secondary,
        SecondaryContrastText = palette.SecondaryContrastText,
        Black = "#09090B",
        Background = palette.Background,
        Surface = palette.Surface,
        GrayLight = "#D4D4D8",
        GrayLighter = "#FAFAFA",
        AppbarBackground = palette.AppbarBackground,
        AppbarText = palette.AppbarText,
        DrawerBackground = palette.DrawerBackground,
        DrawerText = palette.DrawerText,
        DrawerIcon = palette.DrawerIcon,
        ActionDefault = palette.TextSecondary,
        ActionDisabled = palette.TextSecondary,
        ActionDisabledBackground = "#E4E4E7",
        TextPrimary = palette.TextPrimary,
        TextSecondary = palette.TextSecondary,
        TextDisabled = palette.TextSecondary,
        Info = palette.Info,
        Success = palette.Success,
        Warning = palette.Warning,
        Error = palette.Error,
        LinesDefault = palette.LinesDefault,
        LinesInputs = palette.LinesDefault,
        TableLines = palette.Divider,
        Divider = palette.Divider,
        OverlayLight = "rgba(250,250,250,0.8)"
    };

    private static PaletteDark ComposeDark(ThemePalette palette) => new()
    {
        Primary = palette.Primary,
        PrimaryContrastText = palette.PrimaryContrastText,
        Secondary = palette.Secondary,
        SecondaryContrastText = palette.SecondaryContrastText,
        Background = palette.Background,
        Surface = palette.Surface,
        BackgroundGray = palette.Surface,
        GrayLight = "#3F3F46",
        GrayLighter = "#27272A",
        AppbarBackground = palette.AppbarBackground,
        AppbarText = palette.AppbarText,
        DrawerBackground = palette.DrawerBackground,
        DrawerText = palette.DrawerText,
        DrawerIcon = palette.DrawerIcon,
        ActionDefault = palette.TextSecondary,
        ActionDisabled = "#52525B",
        ActionDisabledBackground = "#27272A",
        TextPrimary = palette.TextPrimary,
        TextSecondary = palette.TextSecondary,
        TextDisabled = "#71717A",
        Info = palette.Info,
        Success = palette.Success,
        Warning = palette.Warning,
        Error = palette.Error,
        LinesDefault = palette.LinesDefault,
        LinesInputs = palette.LinesDefault,
        TableLines = palette.LinesDefault,
        Divider = palette.Divider,
        OverlayDark = "rgba(0,0,0,0.7)"
    };
}
