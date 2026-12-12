namespace Configurator.Presentation.Theming;

internal static class NeutralThemePresets
{
    internal static readonly ThemePreset PureWhite = new()
    {
        ThemeKey = "pure-white",
        DisplayName = "Pure White",
        Description = "Minimal clean theme with subtle neutral boundaries for maximum clarity.",
        LightPalette = new ThemePalette
        {
            Primary = "#3B82F6",
            PrimaryContrastText = "#0F172A",
            Secondary = "#52525B",
            SecondaryContrastText = "#FFFFFF",
            Background = "#F6F7F9",
            Surface = "#FFFFFF",
            AppbarBackground = "#FFFFFF",
            AppbarText = "#18181B",
            DrawerBackground = "#FFFFFF",
            DrawerText = "#18181B",
            DrawerIcon = "#52525B",
            TextPrimary = "#18181B",
            TextSecondary = "#52525B",
            Info = "#3B82F6",
            Success = "#10B981",
            Warning = "#F59E0B",
            Error = "#EF4444",
            LinesDefault = "#D4D4D8",
            Divider = "#E4E4E7"
        },
        DarkPalette = new ThemePalette
        {
            Primary = "#60A5FA",
            PrimaryContrastText = "#18181B",
            Secondary = "#A1A1AA",
            SecondaryContrastText = "#18181B",
            Background = "#121212",
            Surface = "#1E1E1E",
            AppbarBackground = "#121212",
            AppbarText = "#FAFAFA",
            DrawerBackground = "#121212",
            DrawerText = "#FAFAFA",
            DrawerIcon = "#71717A",
            TextPrimary = "#FAFAFA",
            TextSecondary = "#A1A1AA",
            Info = "#60A5FA",
            Success = "#34D399",
            Warning = "#FBBF24",
            Error = "#F87171",
            LinesDefault = "#3F3F46",
            Divider = "#3F3F46"
        },
        LightHighContrastPalette = ThemePaletteGenerator.GenerateHighContrastLightPalette(naturalHex: "#FFFFFF", brandHex: "#3B82F6"),
        DarkHighContrastPalette = ThemePaletteGenerator.GenerateHighContrastDarkPalette(naturalHex: "#121212", brandHex: "#60A5FA")
    };

    internal static readonly ThemePreset ClassicWhite = new()
    {
        ThemeKey = "classic-white",
        DisplayName = "White",
        Description = "Clean, bright theme with pure white surfaces and crisp blue accents.",
        LightPalette = new ThemePalette
        {
            Primary = "#2563EB",
            PrimaryContrastText = "#FFFFFF",
            Secondary = "#52525B",
            SecondaryContrastText = "#FFFFFF",
            Background = "#F6F7F9",
            Surface = "#FFFFFF",
            AppbarBackground = "#FFFFFF",
            AppbarText = "#18181B",
            DrawerBackground = "#FFFFFF",
            DrawerText = "#18181B",
            DrawerIcon = "#52525B",
            TextPrimary = "#18181B",
            TextSecondary = "#52525B",
            Info = "#2563EB",
            Success = "#16A34A",
            Warning = "#D97706",
            Error = "#DC2626",
            LinesDefault = "#D4D4D8",
            Divider = "#E4E4E7"
        },
        DarkPalette = new ThemePalette
        {
            Primary = "#60A5FA",
            PrimaryContrastText = "#18181B",
            Secondary = "#A1A1AA",
            SecondaryContrastText = "#18181B",
            Background = "#121212",
            Surface = "#1E1E1E",
            AppbarBackground = "rgba(18,18,18,0.92)",
            AppbarText = "#FAFAFA",
            DrawerBackground = "#121212",
            DrawerText = "#FAFAFA",
            DrawerIcon = "#A1A1AA",
            TextPrimary = "#FAFAFA",
            TextSecondary = "#A1A1AA",
            Info = "#60A5FA",
            Success = "#34D399",
            Warning = "#FBBF24",
            Error = "#F87171",
            LinesDefault = "#3F3F46",
            Divider = "#27272A"
        },
        LightHighContrastPalette = ThemePaletteGenerator.GenerateHighContrastLightPalette(naturalHex: "#FFFFFF", brandHex: "#2563EB"),
        DarkHighContrastPalette = ThemePaletteGenerator.GenerateHighContrastDarkPalette(naturalHex: "#121212", brandHex: "#60A5FA")
    };

    internal static readonly ThemePreset ClassicDark = new()
    {
        ThemeKey = "classic-dark",
        DisplayName = "Dark",
        Description = "Refined dark theme with deep charcoal surfaces and vibrant indigo accents.",
        LightPalette = new ThemePalette
        {
            Primary = "#2563EB",
            PrimaryContrastText = "#FFFFFF",
            Secondary = "#64748B",
            SecondaryContrastText = "#FFFFFF",
            Background = "#F8FAFC",
            Surface = "#FFFFFF",
            AppbarBackground = "#FFFFFF",
            AppbarText = "#0F172A",
            DrawerBackground = "#FFFFFF",
            DrawerText = "#0F172A",
            DrawerIcon = "#64748B",
            TextPrimary = "#0F172A",
            TextSecondary = "#475569",
            Info = "#2563EB",
            Success = "#16A34A",
            Warning = "#D97706",
            Error = "#DC2626",
            LinesDefault = "#E2E8F0",
            Divider = "#E2E8F0"
        },
        DarkPalette = new ThemePalette
        {
            Primary = "#818CF8",
            PrimaryContrastText = "#0F172A",
            Secondary = "#A1A1AA",
            SecondaryContrastText = "#0F172A",
            Background = "#09090B",
            Surface = "#18181B",
            AppbarBackground = "rgba(9,9,11,0.92)",
            AppbarText = "#FAFAFA",
            DrawerBackground = "#09090B",
            DrawerText = "#FAFAFA",
            DrawerIcon = "#A1A1AA",
            TextPrimary = "#FAFAFA",
            TextSecondary = "#A1A1AA",
            Info = "#60A5FA",
            Success = "#4ADE80",
            Warning = "#FACC15",
            Error = "#F87171",
            LinesDefault = "#27272A",
            Divider = "#27272A"
        },
        LightHighContrastPalette = ThemePaletteGenerator.GenerateHighContrastLightPalette(naturalHex: "#F8FAFC", brandHex: "#2563EB"),
        DarkHighContrastPalette = ThemePaletteGenerator.GenerateHighContrastDarkPalette(naturalHex: "#09090B", brandHex: "#818CF8")
    };
}
