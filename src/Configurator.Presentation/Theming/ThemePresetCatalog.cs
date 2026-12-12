namespace Configurator.Presentation.Theming;

using System.Diagnostics.CodeAnalysis;

/// <summary>Authoritative catalog of the 8 ISLAMU Event theme presets and palette resolution.</summary>
public static class ThemePresetCatalog
{
    public const string DefaultThemeKey = "enterprise-blue";
    public const string CustomThemeKey = "custom";

    private static readonly ThemePalette LightHighContrastBasePalette = new()
    {
        Primary = "#0050D8",
        PrimaryContrastText = "#FFFFFF",
        Secondary = "#1E293B",
        SecondaryContrastText = "#FFFFFF",
        Background = "#FFFFFF",
        Surface = "#FFFFFF",
        AppbarBackground = "#FFFFFF",
        AppbarText = "#000000",
        DrawerBackground = "#FFFFFF",
        DrawerText = "#000000",
        DrawerIcon = "#000000",
        TextPrimary = "#000000",
        TextSecondary = "#1E293B",
        Info = "#0050D8",
        Success = "#006600",
        Warning = "#B45309",
        Error = "#B91C1C",
        LinesDefault = "#000000",
        Divider = "#000000"
    };

    private static readonly ThemePalette DarkHighContrastBasePalette = new()
    {
        Primary = "#93C5FD",
        PrimaryContrastText = "#000000",
        Secondary = "#F8FAFC",
        SecondaryContrastText = "#000000",
        Background = "#000000",
        Surface = "#0A0A0A",
        AppbarBackground = "#000000",
        AppbarText = "#FFFFFF",
        DrawerBackground = "#000000",
        DrawerText = "#FFFFFF",
        DrawerIcon = "#FFFFFF",
        TextPrimary = "#FFFFFF",
        TextSecondary = "#E2E8F0",
        Info = "#93C5FD",
        Success = "#6EE7B7",
        Warning = "#FCD34D",
        Error = "#FCA5A5",
        LinesDefault = "#FFFFFF",
        Divider = "#FFFFFF"
    };

    private static readonly ThemePreset LightHighContrast = new()
    {
        ThemeKey = "light-hc",
        DisplayName = "Light High Contrast",
        Description = "WCAG AAA-compliant light theme with maximum text contrast for accessibility.",
        LightPalette = LightHighContrastBasePalette,
        DarkPalette = DarkHighContrastBasePalette,
        LightHighContrastPalette = LightHighContrastBasePalette,
        DarkHighContrastPalette = DarkHighContrastBasePalette
    };

    private static readonly ThemePreset DarkHighContrast = new()
    {
        ThemeKey = "dark-hc",
        DisplayName = "Dark High Contrast",
        Description = "WCAG AAA-compliant dark theme with pure white text on black backgrounds.",
        LightPalette = LightHighContrastBasePalette,
        DarkPalette = DarkHighContrastBasePalette,
        LightHighContrastPalette = LightHighContrastBasePalette,
        DarkHighContrastPalette = DarkHighContrastBasePalette
    };

    private static readonly IReadOnlyList<ThemePreset> Presets = Array.AsReadOnly(new[]
    {
        BrandThemePresets.EnterpriseBlue,
        BrandThemePresets.EmeraldGreen,
        BrandThemePresets.AbyssalDark,
        NeutralThemePresets.PureWhite,
        NeutralThemePresets.ClassicWhite,
        NeutralThemePresets.ClassicDark,
        LightHighContrast,
        DarkHighContrast
    });

    private static readonly Dictionary<string, ThemePreset> ByKey = Presets.ToDictionary(
        static preset => preset.ThemeKey,
        StringComparer.Ordinal);

    public static IReadOnlyList<ThemePreset> All => Presets;

    public static ThemePreset DefaultPreset => BrandThemePresets.EnterpriseBlue;

    public static bool IsValidPresetKey(string? themeKey) =>
        themeKey is not null && ByKey.ContainsKey(themeKey);

    public static bool TryGetPreset(string? themeKey, [NotNullWhen(true)] out ThemePreset? preset)
    {
        if (themeKey is not null && ByKey.TryGetValue(themeKey, out ThemePreset? found))
        {
            preset = found;
            return true;
        }

        preset = null;
        return false;
    }

    public static ThemePreset GetPresetOrDefault(string? themeKey) =>
        TryGetPreset(themeKey, out ThemePreset? preset) ? preset : BrandThemePresets.EnterpriseBlue;

    public static bool IsDarkEffective(ThemePreference preference, bool systemDark)
    {
        ArgumentNullException.ThrowIfNull(preference);
        return preference.ThemeMode switch
        {
            "dark" or "darkhighcontrast" => true,
            "light" or "lighthighcontrast" => false,
            _ => systemDark
        };
    }

    public static bool IsHighContrastEffective(ThemePreference preference, bool systemHighContrast = false)
    {
        ArgumentNullException.ThrowIfNull(preference);
        return preference.ThemeMode is "lighthighcontrast" or "darkhighcontrast"
            || (preference.ThemeMode == "system" && (systemHighContrast || preference.ThemeKey is "light-hc" or "dark-hc"))
            || preference.ThemeKey is "light-hc" or "dark-hc";
    }

    public static ThemePalette ResolvePalette(ThemePreference preference, bool systemDark, bool systemHighContrast = false)
    {
        ArgumentNullException.ThrowIfNull(preference);
        ThemePreset preset = preference.ThemeKey == CustomThemeKey
            && HslColor.TryParseHex(preference.CustomNaturalHex, out _)
            && HslColor.TryParseHex(preference.CustomBrandHex, out _)
            ? ThemePaletteGenerator.CreateCustomPreset(naturalHex: preference.CustomNaturalHex, brandHex: preference.CustomBrandHex)
            : GetPresetOrDefault(preference.ThemeKey);

        return preference.ThemeMode switch
        {
            "lighthighcontrast" => preset.LightHighContrastPalette,
            "darkhighcontrast" => preset.DarkHighContrastPalette,
            "light" => preset.ThemeKey == "light-hc" ? preset.LightHighContrastPalette : preset.LightPalette,
            "dark" => preset.ThemeKey == "dark-hc" ? preset.DarkHighContrastPalette : preset.DarkPalette,
            _ => ResolveSystemPalette(preset, systemDark: systemDark, systemHighContrast: systemHighContrast)
        };
    }

    private static ThemePalette ResolveSystemPalette(ThemePreset preset, bool systemDark, bool systemHighContrast)
    {
        if (systemHighContrast || preset.ThemeKey is "light-hc" or "dark-hc")
        {
            if (preset.ThemeKey == "light-hc" && !systemHighContrast)
                return preset.LightHighContrastPalette;
            if (preset.ThemeKey == "dark-hc" && !systemHighContrast)
                return preset.DarkHighContrastPalette;
            return systemDark ? preset.DarkHighContrastPalette : preset.LightHighContrastPalette;
        }

        return systemDark ? preset.DarkPalette : preset.LightPalette;
    }
}
