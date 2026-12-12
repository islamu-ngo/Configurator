namespace Configurator.Presentation.Theming;

internal static class BrandThemePresets
{
    internal static readonly ThemePreset EnterpriseBlue = new()
    {
        ThemeKey = "enterprise-blue",
        DisplayName = "Enterprise Blue",
        Description = "Default professional theme with a clean monochrome chrome palette.",
        LightPalette = new ThemePalette
        {
            Primary = "#18181B",
            PrimaryContrastText = "#FFFFFF",
            Secondary = "#52525B",
            SecondaryContrastText = "#FFFFFF",
            Background = "#F5F5F7",
            Surface = "#FFFFFF",
            AppbarBackground = "#FFFFFF",
            AppbarText = "#18181B",
            DrawerBackground = "#FFFFFF",
            DrawerText = "#18181B",
            DrawerIcon = "#52525B",
            TextPrimary = "#18181B",
            TextSecondary = "#404040",
            Info = "#52525B",
            Success = "#16A34A",
            Warning = "#D97706",
            Error = "#DC2626",
            LinesDefault = "#A1A1AA",
            Divider = "#E4E4E7"
        },
        DarkPalette = new ThemePalette
        {
            Primary = "#FAFAFA",
            PrimaryContrastText = "#1A1A1A",
            Secondary = "#A1A1AA",
            SecondaryContrastText = "#1A1A1A",
            Background = "#1A1A1A",
            Surface = "#242424",
            AppbarBackground = "rgba(26,26,26,0.92)",
            AppbarText = "#FAFAFA",
            DrawerBackground = "#1A1A1A",
            DrawerText = "#FAFAFA",
            DrawerIcon = "#A1A1AA",
            TextPrimary = "#FAFAFA",
            TextSecondary = "#A1A1AA",
            Info = "#A1A1AA",
            Success = "#34D399",
            Warning = "#FBBF24",
            Error = "#F87171",
            LinesDefault = "#3F3F46",
            Divider = "#2E2E2E"
        },
        LightHighContrastPalette = ThemePaletteGenerator.GenerateHighContrastLightPalette(naturalHex: "#F5F5F7", brandHex: "#18181B"),
        DarkHighContrastPalette = ThemePaletteGenerator.GenerateHighContrastDarkPalette(naturalHex: "#1A1A1A", brandHex: "#93C5FD")
    };

    internal static readonly ThemePreset EmeraldGreen = new()
    {
        ThemeKey = "emerald-green",
        DisplayName = "Emerald Green",
        Description = "Fresh and natural theme with green accents, suited to ISLAMU community branding.",
        LightPalette = new ThemePalette
        {
            Primary = "#16A34A",
            PrimaryContrastText = "#0F172A",
            Secondary = "#52525B",
            SecondaryContrastText = "#FFFFFF",
            Background = "#F5F5F7",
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
            Primary = "#22C55E",
            PrimaryContrastText = "#18181B",
            Secondary = "#E4E4E7",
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
            Success = "#22C55E",
            Warning = "#FBBF24",
            Error = "#F87171",
            LinesDefault = "#3F3F46",
            Divider = "#27272A"
        },
        LightHighContrastPalette = ThemePaletteGenerator.GenerateHighContrastLightPalette(naturalHex: "#F5F5F7", brandHex: "#16A34A"),
        DarkHighContrastPalette = ThemePaletteGenerator.GenerateHighContrastDarkPalette(naturalHex: "#121212", brandHex: "#22C55E")
    };

    internal static readonly ThemePreset AbyssalDark = new()
    {
        ThemeKey = "abyssal-dark",
        DisplayName = "Abyssal Dark",
        Description = "Deep charcoal surfaces with crisp blue accents.",
        LightPalette = new ThemePalette
        {
            Primary = "#0F62FE",
            PrimaryContrastText = "#FFFFFF",
            Secondary = "#52525B",
            SecondaryContrastText = "#FFFFFF",
            Background = "#F5F5F7",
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
            Background = "#09090B",
            Surface = "#18181B",
            AppbarBackground = "rgba(9,9,11,0.95)",
            AppbarText = "#FAFAFA",
            DrawerBackground = "#09090B",
            DrawerText = "#FAFAFA",
            DrawerIcon = "#71717A",
            TextPrimary = "#FAFAFA",
            TextSecondary = "#A1A1AA",
            Info = "#60A5FA",
            Success = "#34D399",
            Warning = "#FBBF24",
            Error = "#F87171",
            LinesDefault = "#27272A",
            Divider = "#27272A"
        },
        LightHighContrastPalette = ThemePaletteGenerator.GenerateHighContrastLightPalette(naturalHex: "#F5F5F7", brandHex: "#0F62FE"),
        DarkHighContrastPalette = ThemePaletteGenerator.GenerateHighContrastDarkPalette(naturalHex: "#09090B", brandHex: "#60A5FA")
    };
}
