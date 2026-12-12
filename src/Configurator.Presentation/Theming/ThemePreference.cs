namespace Configurator.Presentation.Theming;

using System.Text;
using System.Text.Json;
using Configurator.Presentation;

/// <summary>Bounded non-sensitive presentation preferences shared across Browser and Desktop adapters.</summary>
public sealed record ThemePreference
{
    public string ThemeMode { get; init; } = "system";
    public string ThemeKey { get; init; } = ThemePresetCatalog.DefaultThemeKey;
    public string CustomNaturalHex { get; init; } = ThemePreference.DefaultNaturalHex;
    public string CustomBrandHex { get; init; } = ThemePreference.DefaultBrandHex;
    public string Direction { get; init; } = "auto";
    public string Density { get; init; } = "comfortable";
    public string NamingMode { get; init; } = "humanized";
    public string ToolbarLabels { get; init; } = "show";

    public const int MaximumJsonBytes = 512;
    public const string DefaultNaturalHex = "#475569";
    public const string DefaultBrandHex = "#3B82F6";

    public static ThemePreference Parse(string? preference)
    {
        if (string.IsNullOrEmpty(preference)
            || preference.Length > MaximumJsonBytes
            || Encoding.UTF8.GetByteCount(preference) > MaximumJsonBytes)
        {
            return new();
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(preference, new JsonDocumentOptions { MaxDepth = 2 });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return new();

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.String) return new();
                string value = property.Value.GetString()!;
                if (!IsPreferenceName(property.Name) || !values.TryAdd(key: property.Name, value: value))
                    return new();
            }
            return ParseValues(values);
        }
        catch (JsonException)
        {
            return new();
        }
    }

    private static bool IsPreferenceName(string name) =>
        name is "themeMode" or "themeKey" or "customNaturalHex" or "customBrandHex"
            or "direction" or "density" or "namingMode" or "toolbarLabels";

    private static ThemePreference ParseValues(Dictionary<string, string> values)
    {
        string? mode = values.GetValueOrDefault("themeMode");
        string? direction = values.GetValueOrDefault("direction");
        string themeKey = values.GetValueOrDefault(key: "themeKey", defaultValue: ThemePresetCatalog.DefaultThemeKey);
        string density = values.GetValueOrDefault(key: "density", defaultValue: "comfortable");
        string namingMode = values.GetValueOrDefault(key: "namingMode", defaultValue: "humanized");
        string toolbarLabels = values.GetValueOrDefault(key: "toolbarLabels", defaultValue: "show");

        if (!IsThemeMode(mode) || !IsDirection(direction) || !IsThemeKey(themeKey)
            || !IsDensity(density) || !IsNamingMode(namingMode) || !IsToolbarLabels(toolbarLabels))
            return new();

        string? natural = values.GetValueOrDefault("customNaturalHex");
        string? brand = values.GetValueOrDefault("customBrandHex");
        if (!TryResolveColors(themeKey: themeKey, natural: natural, brand: brand,
            normalizedNatural: out string normalizedNatural, normalizedBrand: out string normalizedBrand))
            return new();

        return new ThemePreference
        {
            ThemeMode = mode!,
            ThemeKey = themeKey,
            CustomNaturalHex = normalizedNatural,
            CustomBrandHex = normalizedBrand,
            Direction = direction!,
            Density = density,
            NamingMode = namingMode,
            ToolbarLabels = toolbarLabels
        };
    }

    private static bool TryResolveColors(string themeKey, string? natural, string? brand,
        out string normalizedNatural, out string normalizedBrand)
    {
        normalizedNatural = DefaultNaturalHex;
        normalizedBrand = DefaultBrandHex;
        if (themeKey == ThemePresetCatalog.CustomThemeKey && (natural is null || brand is null))
            return false;
        return (natural is null || HslColor.TryNormalizeHex(natural, out normalizedNatural))
            && (brand is null || HslColor.TryNormalizeHex(brand, out normalizedBrand));
    }

    public string ToJson()
    {
        string mode = IsThemeMode(ThemeMode) ? ThemeMode : "system";
        string themeKey = IsThemeKey(ThemeKey) ? ThemeKey : ThemePresetCatalog.DefaultThemeKey;
        string naturalHex = HslColor.TryNormalizeHex(CustomNaturalHex, out string normalizedNatural)
            ? normalizedNatural
            : DefaultNaturalHex;
        string brandHex = HslColor.TryNormalizeHex(CustomBrandHex, out string normalizedBrand)
            ? normalizedBrand
            : DefaultBrandHex;
        string direction = IsDirection(Direction) ? Direction : "auto";
        string density = IsDensity(Density) ? Density : "comfortable";
        string namingMode = IsNamingMode(NamingMode) ? NamingMode : "humanized";
        string toolbarLabels = IsToolbarLabels(ToolbarLabels) ? ToolbarLabels : "show";

        return $$"""{"themeMode":"{{mode}}","themeKey":"{{themeKey}}","customNaturalHex":"{{naturalHex}}","customBrandHex":"{{brandHex}}","direction":"{{direction}}","density":"{{density}}","namingMode":"{{namingMode}}","toolbarLabels":"{{toolbarLabels}}"}""";
    }

    public WorkspaceDensity ToWorkspaceDensity() => Density switch
    {
        "spacious" => WorkspaceDensity.Spacious,
        "compact" => WorkspaceDensity.Compact,
        "dense" => WorkspaceDensity.Dense,
        _ => WorkspaceDensity.Comfortable
    };

    public WorkspaceNamingMode ToWorkspaceNamingMode() => NamingMode == "technical"
        ? WorkspaceNamingMode.Technical
        : WorkspaceNamingMode.Humanized;

    public static string FromWorkspaceDensity(WorkspaceDensity density) => density switch
    {
        WorkspaceDensity.Spacious => "spacious",
        WorkspaceDensity.Compact => "compact",
        WorkspaceDensity.Dense => "dense",
        _ => "comfortable"
    };

    public static string FromWorkspaceNamingMode(WorkspaceNamingMode mode) => mode == WorkspaceNamingMode.Technical
        ? "technical"
        : "humanized";

    public static bool IsThemeMode(string? mode) =>
        mode is "system" or "light" or "dark" or "lighthighcontrast" or "darkhighcontrast";

    public static bool IsThemeKey(string? themeKey) =>
        themeKey == ThemePresetCatalog.CustomThemeKey || ThemePresetCatalog.IsValidPresetKey(themeKey);

    public static bool IsDirection(string? direction) =>
        direction is "auto" or "ltr" or "rtl";

    public static bool IsDensity(string? density) =>
        density is "spacious" or "comfortable" or "compact" or "dense";

    public static bool IsNamingMode(string? namingMode) =>
        namingMode is "humanized" or "technical";

    public static bool IsToolbarLabels(string? toolbarLabels) =>
        toolbarLabels is "show" or "icons-only";
}
