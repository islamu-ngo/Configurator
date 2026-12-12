namespace Configurator.Browser.Tests;

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bunit;
using Configurator.Browser.Layout;
using Configurator.Browser.Services;
using Configurator.Presentation.Theming;
using Microsoft.Extensions.DependencyInjection;

internal sealed class BrowserAppearanceTests
{
    [Test]
    [Arguments("{\"themeMode\":\"dark\",\"direction\":\"rtl\",\"answers\":\"synthetic-private-canary\"}")]
    [Arguments("{\"themeMode\":\"<script>synthetic</script>\",\"direction\":\"rtl\"}")]
    [Arguments("{\"themeMode\":\"dark\",\"direction\":\"rtl\",\"direction\":\"ltr\"}")]
    [Arguments("{\"themeMode\":\"dark\",\"direction\":\"unknown\"}")]
    [Arguments("{\"themeMode\":1,\"direction\":\"auto\"}")]
    [Arguments("{broken")]
    [Arguments("[]")]
    public async Task CorruptOrAnswerBearingPreferencesFallBackToSystem(string preference)
    {
        await Assert.That(ThemePreference.Parse(preference)).IsEqualTo(new ThemePreference());
    }

    [Test]
    public async Task OversizedPreferencesCannotBecomePersistentConfiguration()
    {
        await Assert.That(ThemePreference.Parse(new string('x', ThemePreference.MaximumJsonBytes + 1))).IsEqualTo(new ThemePreference());
    }

    [Test]
    [Arguments("system")]
    [Arguments("light")]
    [Arguments("dark")]
    [Arguments("lighthighcontrast")]
    [Arguments("darkhighcontrast")]
    public async Task SupportedAppearanceAndDirectionRoundTrip(string mode)
    {
        await Assert.That(ThemePreference.Parse($$"""{"themeMode":"{{mode}}","direction":"rtl"}"""))
            .IsEqualTo(new ThemePreference { ThemeMode = mode, Direction = "rtl" });
    }

    [Test]
    public async Task OnlyBoundedPreferencesCrossStorageInteropAndSystemChangesStayLocal()
    {
        using var context = new BunitContext();
        var module = context.JSInterop.SetupModule("./js/browser-appearance.js");
        module.Setup<string?>("read", _ => true).SetResult("""{"themeMode":"dark","direction":"rtl","answers":"synthetic-private-canary"}""");
        module.SetupVoid("watch", _ => true).SetVoidResult();
        module.SetupVoid("apply", _ => true).SetVoidResult();
        module.SetupVoid("write", _ => true).SetVoidResult();
        module.SetupVoid("unwatch", _ => true).SetVoidResult();
        var service = new AppearanceThemeService(context.JSInterop.JSRuntime);
        await using var serviceLifetime = service.ConfigureAwait(continueOnCapturedContext: true);
        await service.InitializeAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(service.Current).IsEqualTo(new ThemePreference());
        service.SystemPreferencesChanged(dark: true, rtl: true);
        await Assert.That(service.IsDark).IsTrue();
        await Assert.That(service.IsRtl).IsTrue();
        await service.SetAsync(mode: "lighthighcontrast", direction: "ltr").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(service.IsDark).IsFalse();
        await Assert.That(service.IsRtl).IsFalse();
        await service.SetAsync(mode: "synthetic-private-canary", direction: "ltr").ConfigureAwait(continueOnCapturedContext: true);
        ThemePreference expected = new() { ThemeMode = "lighthighcontrast", Direction = "ltr" };
        await Assert.That(service.Current).IsEqualTo(expected);
        var writes = module.Invocations.Where(call => call.Identifier == "write").ToArray();
        await Assert.That(writes.Length).IsEqualTo(1);
        await Assert.That(writes[0].Arguments.Count).IsEqualTo(1);
        await Assert.That(writes[0].Arguments[0]?.ToString()).IsEqualTo(expected.ToJson());
    }

    [Test]
    [Arguments("spacious", "humanized", "show")]
    [Arguments("comfortable", "humanized", "show")]
    [Arguments("compact", "technical", "icons-only")]
    [Arguments("dense", "technical", "icons-only")]
    public async Task SupportedDensityNamingAndToolbarLabelsRoundTripWithinByteBudget(string density, string namingMode, string toolbarLabels)
    {
        var state = new ThemePreference
        {
            ThemeMode = "dark",
            Direction = "rtl",
            Density = density,
            NamingMode = namingMode,
            ToolbarLabels = toolbarLabels
        };
        string json = state.ToJson();
        await Assert.That(Encoding.UTF8.GetByteCount(json) <= 256).IsTrue();
        using JsonDocument parsed = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 2 });
        await Assert.That(parsed.RootElement.ValueKind).IsEqualTo(JsonValueKind.Object);
        await Assert.That(ThemePreference.Parse(json)).IsEqualTo(state);
    }

    [Test]
    [Arguments("""{"themeMode":"dark","direction":"rtl","density":"microscopic","namingMode":"humanized"}""")]
    [Arguments("""{"themeMode":"dark","direction":"rtl","density":"compact","namingMode":"secret"}""")]
    [Arguments("""{"themeMode":"dark","direction":"rtl","density":"compact","density":"dense"}""")]
    [Arguments("""{"themeMode":"dark","direction":"rtl","density":{"nested":true}}""")]
    [Arguments("""{"themeMode":"dark","direction":"rtl","toolbarLabels":"hidden"}""")]
    [Arguments("""{"themeMode":"dark","direction":"rtl","density":"dense","namingMode":"technical","answers":"synthetic-canary"}""")]
    public async Task MalformedOrAnswerBearingDensityAndNamingFallBackToDefaults(string preference)
    {
        await Assert.That(ThemePreference.Parse(preference)).IsEqualTo(new ThemePreference());
    }

    [Test]
    public async Task DensityNamingAndToolbarLabelPreferencesPersistAsSingleCanonicalJsonAndSurviveOsContrastChange()
    {
        using var context = new BunitContext();
        var module = context.JSInterop.SetupModule("./js/browser-appearance.js");
        module.Setup<string?>("read", _ => true).SetResult("""{"themeMode":"light","direction":"ltr","density":"spacious","namingMode":"technical"}""");
        module.SetupVoid("watch", _ => true).SetVoidResult();
        module.SetupVoid("apply", _ => true).SetVoidResult();
        module.SetupVoid("write", _ => true).SetVoidResult();
        module.SetupVoid("unwatch", _ => true).SetVoidResult();
        var service = new AppearanceThemeService(context.JSInterop.JSRuntime);
        await using var serviceLifetime = service.ConfigureAwait(continueOnCapturedContext: true);
        await service.InitializeAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(service.Current).IsEqualTo(new ThemePreference
        {
            ThemeMode = "light",
            Direction = "ltr",
            Density = "spacious",
            NamingMode = "technical",
            ToolbarLabels = "show"
        });

        await service.SetDensityAsync("dense").ConfigureAwait(continueOnCapturedContext: true);
        await service.SetNamingModeAsync("humanized").ConfigureAwait(continueOnCapturedContext: true);
        await service.SetToolbarLabelsAsync("icons-only").ConfigureAwait(continueOnCapturedContext: true);
        await service.SetDensityAsync("invalid-density").ConfigureAwait(continueOnCapturedContext: true);
        await service.SetNamingModeAsync("invalid-naming").ConfigureAwait(continueOnCapturedContext: true);
        await service.SetToolbarLabelsAsync("invalid-toolbar-labels").ConfigureAwait(continueOnCapturedContext: true);

        service.SystemPreferencesWithContrastChanged(dark: true, rtl: false, highContrast: true);
        ThemePreference expected = new()
        {
            ThemeMode = "light",
            Direction = "ltr",
            Density = "dense",
            NamingMode = "humanized",
            ToolbarLabels = "icons-only"
        };
        await Assert.That(service.Current).IsEqualTo(expected);
        await Assert.That(service.Current.ToolbarLabels).IsEqualTo("icons-only");

        var writes = module.Invocations.Where(call => call.Identifier == "write").ToArray();
        await Assert.That(writes.Length).IsEqualTo(3);
        await Assert.That(writes[2].Arguments.Count).IsEqualTo(1);
        await Assert.That(writes[2].Arguments[0]?.ToString()).IsEqualTo(expected.ToJson());

        var applies = module.Invocations.Where(call => call.Identifier == "apply").ToArray();
        await Assert.That(applies.Length).IsGreaterThanOrEqualTo(1);
        await Assert.That(applies[^1].Arguments.Count).IsEqualTo(1);
        await Assert.That(applies[^1].Arguments[0]?.ToString()).IsEqualTo(expected.ToJson());
    }

    [Test]
    public async Task SettingsAppearanceSectionExposesToolbarLabelsRadiogroupAndTogglesServicePreference()
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        AppearanceThemeService service = context.Services.GetRequiredService<AppearanceThemeService>();
        IRenderedComponent<Configurator.Browser.Components.Settings.SettingsAppearanceSection> section =
            context.Render<Configurator.Browser.Components.Settings.SettingsAppearanceSection>();

        var showRadio = section.Find("[data-settings-toolbar-labels='show']");
        var iconsOnlyRadio = section.Find("[data-settings-toolbar-labels='icons-only']");
        await Assert.That(showRadio.GetAttribute("aria-checked")).IsEqualTo("true");
        await Assert.That(iconsOnlyRadio.GetAttribute("aria-checked")).IsEqualTo("false");

        await iconsOnlyRadio.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(service.Current.ToolbarLabels).IsEqualTo("icons-only");
        await Assert.That(section.Find("[data-settings-toolbar-labels='icons-only']").GetAttribute("aria-checked")).IsEqualTo("true");
        await Assert.That(section.Find("[data-settings-toolbar-labels='show']").GetAttribute("aria-checked")).IsEqualTo("false");
    }

    [Test]
    public async Task Material3ThemePalettesMeetContrastTargets()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var service = context.Services.GetRequiredService<AppearanceThemeService>();

        await service.SetAsync(mode: "light", direction: "ltr").ConfigureAwait(continueOnCapturedContext: true);
        var lightTheme = service.CreateTheme();
        await Assert.That(ContrastRatio(foreground: lightTheme.PaletteLight.TextPrimary, background: lightTheme.PaletteLight.Surface) >= 4.5).IsTrue();
        await Assert.That(ContrastRatio(foreground: lightTheme.PaletteLight.TextSecondary, background: lightTheme.PaletteLight.Surface) >= 4.5).IsTrue();
        await Assert.That(ContrastRatio(foreground: lightTheme.PaletteLight.TextSecondary, background: lightTheme.PaletteLight.Background) >= 4.5).IsTrue();
        await Assert.That(ContrastRatio(foreground: lightTheme.PaletteLight.PrimaryContrastText, background: lightTheme.PaletteLight.Primary) >= 4.5).IsTrue();

        await service.SetAsync(mode: "dark", direction: "ltr").ConfigureAwait(continueOnCapturedContext: true);
        var darkTheme = service.CreateTheme();
        await Assert.That(ContrastRatio(foreground: darkTheme.PaletteDark.TextPrimary, background: darkTheme.PaletteDark.Surface) >= 4.5).IsTrue();
        await Assert.That(ContrastRatio(foreground: darkTheme.PaletteDark.TextSecondary, background: darkTheme.PaletteDark.Surface) >= 4.5).IsTrue();
        await Assert.That(ContrastRatio(foreground: darkTheme.PaletteDark.TextSecondary, background: darkTheme.PaletteDark.Background) >= 4.5).IsTrue();
        await Assert.That(ContrastRatio(foreground: darkTheme.PaletteDark.PrimaryContrastText, background: darkTheme.PaletteDark.Primary) >= 4.5).IsTrue();

        await service.SetAsync(mode: "lighthighcontrast", direction: "ltr").ConfigureAwait(continueOnCapturedContext: true);
        var hcLightTheme = service.CreateTheme();
        await Assert.That(ContrastRatio(foreground: hcLightTheme.PaletteLight.TextPrimary, background: hcLightTheme.PaletteLight.Surface) >= 7.0).IsTrue();
        await Assert.That(ContrastRatio(foreground: hcLightTheme.PaletteLight.TextSecondary, background: hcLightTheme.PaletteLight.Surface) >= 7.0).IsTrue();

        await service.SetAsync(mode: "darkhighcontrast", direction: "ltr").ConfigureAwait(continueOnCapturedContext: true);
        var hcDarkTheme = service.CreateTheme();
        await Assert.That(ContrastRatio(foreground: hcDarkTheme.PaletteDark.TextPrimary, background: hcDarkTheme.PaletteDark.Surface) >= 7.0).IsTrue();
        await Assert.That(ContrastRatio(foreground: hcDarkTheme.PaletteDark.TextSecondary, background: hcDarkTheme.PaletteDark.Surface) >= 7.0).IsTrue();
    }

    [Test]
    public async Task TokensCssDefinesNonOverlappingMaterial3SurfacesAndFourStepDensityBounds()
    {
        string tokensPath = Path.Combine(RepositoryRoot(), "src", "Configurator.Browser", "wwwroot", "css", "tokens.css");
        string css = await File.ReadAllTextAsync(tokensPath).ConfigureAwait(continueOnCapturedContext: true);

        string[] m3Tokens =
        [
            "--isl-surface-container-lowest",
            "--isl-surface-container-low",
            "--isl-surface-container",
            "--isl-surface-container-high",
            "--isl-surface-container-highest"
        ];
        string darkBlock = ExtractCssBlock(css: css, selector: ".appearance--dark");
        await Assert.That(darkBlock).IsNotEmpty();
        foreach (string token in m3Tokens)
        {
            string lightValue = ExtractCssCustomProperty(cssOrBlock: css, scopeSelector: ":root", propertyName: token);
            string darkValue = ExtractCssCustomProperty(block: darkBlock, propertyName: token);
            await Assert.That(lightValue).IsNotEmpty();
            await Assert.That(darkValue).IsNotEmpty();
            await Assert.That(string.Equals(a: lightValue, b: darkValue, StringComparison.OrdinalIgnoreCase)).IsFalse();
        }
        await Assert.That(css).Contains("--isl-focus-ring-width:");
        await Assert.That(css).Contains("--isl-focus-ring-offset:");

        (string Name, double MinPx)[] densityChecks =
        [
            ("spacious", 44),
            ("comfortable", 44),
            ("compact", 32),
            ("dense", 24)
        ];
        foreach ((string name, double minPx) in densityChecks)
        {
            string block = ExtractCssBlock(css: css, selector: $"[data-density=\"{name}\"]");
            await Assert.That(block).IsNotEmpty();
            double rowHeight = ParseCssPx(ExtractCssCustomProperty(block: block, propertyName: "--density-row-height"));
            double controlMin = ParseCssPx(ExtractCssCustomProperty(block: block, propertyName: "--density-control-min-height"));
            await Assert.That(rowHeight >= minPx).IsTrue();
            await Assert.That(controlMin >= minPx).IsTrue();
        }
    }

    [Test]
    public async Task ThemeQuickSwitcherOffersEventPresetsModesAndSettingsActions()
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        AppearanceThemeService service = context.Services.GetRequiredService<AppearanceThemeService>();
        IRenderedComponent<ThemeQuickSwitcher> component = context.Render<ThemeQuickSwitcher>();
        IRenderedComponent<Microsoft.AspNetCore.Components.IComponent> surface = BrowserFixture.PopoverSurface(context, component);

        await component.Find("[data-action='toggle-theme-switcher']").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        string[] presetKeys = surface.FindAll("[data-theme-preset]").Select(item => item.GetAttribute("data-theme-preset") ?? "").ToArray();
        string[] modeKeys = surface.FindAll("[data-theme-mode]").Select(item => item.GetAttribute("data-theme-mode") ?? "").ToArray();
        await Assert.That(presetKeys).IsEquivalentTo(
            ["enterprise-blue", "emerald-green", "abyssal-dark", "pure-white", "classic-white", "classic-dark", "light-hc", "dark-hc"]);
        await Assert.That(modeKeys).IsEquivalentTo(["system", "light", "dark", "lighthighcontrast", "darkhighcontrast"]);
        await Assert.That(surface.FindAll("[data-action='open-custom-theme']")).Count().IsEqualTo(1);
        await Assert.That(surface.FindAll("[data-action='open-full-settings']")).Count().IsEqualTo(1);

        await surface.Find("[data-theme-preset='emerald-green']").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("[data-action='toggle-theme-switcher']").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await surface.Find("[data-theme-mode='dark']").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(service.Current.ThemeKey).IsEqualTo("emerald-green");
        await Assert.That(service.Current.ThemeMode).IsEqualTo("dark");
        await Assert.That(service.IsDark).IsTrue();
    }

    [Test]
    public async Task PresetAndCustomThemePalettesResolveDistinctContrastSafeMudThemes()
    {
        BunitContext context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        AppearanceThemeService service = context.Services.GetRequiredService<AppearanceThemeService>();

        await service.SetThemePresetAsync("emerald-green").ConfigureAwait(continueOnCapturedContext: true);
        await service.SetModeAsync("light").ConfigureAwait(continueOnCapturedContext: true);
        MudBlazor.MudTheme emerald = service.CreateTheme();
        await Assert.That(emerald.PaletteLight.Primary.Value).IsEqualTo("#16a34aff");
        await Assert.That(ContrastRatio(foreground: emerald.PaletteLight.PrimaryContrastText, background: emerald.PaletteLight.Primary) >= 4.5).IsTrue();

        await service.SetCustomThemeAsync(naturalHex: "#475569", brandHex: "#0D9488").ConfigureAwait(continueOnCapturedContext: true);
        await service.SetModeAsync("light").ConfigureAwait(continueOnCapturedContext: true);
        MudBlazor.MudTheme custom = service.CreateTheme();
        await Assert.That(custom.PaletteLight.Primary.Value).IsEqualTo("#0d9488ff");
        await Assert.That(ContrastRatio(foreground: custom.PaletteLight.PrimaryContrastText, background: custom.PaletteLight.Primary) >= 4.5).IsTrue();
        await Assert.That(ContrastRatio(foreground: custom.PaletteDark.TextPrimary, background: custom.PaletteDark.Surface) >= 4.5).IsTrue();
    }

    private static string RepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(path1: current.FullName, path2: "Configurator.slnx")))
            current = current.Parent;
        return current?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static string ExtractCssBlock(string css, string selector)
    {
        int start = css.IndexOf(selector, StringComparison.Ordinal);
        if (start < 0) return string.Empty;
        int open = css.IndexOf('{', start);
        int close = css.IndexOf('}', open + 1);
        return open >= 0 && close > open ? css[(open + 1)..close] : string.Empty;
    }

    private static string ExtractCssCustomProperty(string cssOrBlock, string scopeSelector, string propertyName) =>
        ExtractCssCustomProperty(block: ExtractCssBlock(css: cssOrBlock, selector: scopeSelector), propertyName: propertyName);

    private static string ExtractCssCustomProperty(string block, string propertyName)
    {
        Match match = Regex.Match(input: block, pattern: $@"{Regex.Escape(propertyName)}\s*:\s*([^;]+);");
        return match.Success ? match.Groups[1].Value.Trim() : string.Empty;
    }

    private static double ParseCssPx(string value)
    {
        if (value.EndsWith("px", StringComparison.OrdinalIgnoreCase) &&
            double.TryParse(value[..^2].Trim(), CultureInfo.InvariantCulture, out double px))
            return px;
        if (value.EndsWith("rem", StringComparison.OrdinalIgnoreCase) &&
            double.TryParse(value[..^3].Trim(), CultureInfo.InvariantCulture, out double rem))
            return rem * 16.0;
        return 0;
    }

    private static double ContrastRatio(MudBlazor.Utilities.MudColor foreground, MudBlazor.Utilities.MudColor background)
    {
        double l1 = RelativeLuminance(foreground);
        double l2 = RelativeLuminance(background);
        double lighter = Math.Max(val1: l1, val2: l2);
        double darker = Math.Min(val1: l1, val2: l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(MudBlazor.Utilities.MudColor color) =>
        0.2126 * Linearize(color.R / 255.0) + 0.7152 * Linearize(color.G / 255.0) + 0.0722 * Linearize(color.B / 255.0);

    private static double Linearize(double channel) =>
        channel <= 0.03928 ? channel / 12.92 : Math.Pow(x: (channel + 0.055) / 1.055, y: 2.4);

    [Test]
    public async Task LatePreferenceReadCannotReplaceTheUsersCurrentChoice()
    {
        using var context = new BunitContext();
        var module = context.JSInterop.SetupModule("./js/browser-appearance.js");
        var read = module.Setup<string?>("read", _ => true);
        module.SetupVoid("watch", _ => true).SetVoidResult();
        module.SetupVoid("apply", _ => true).SetVoidResult();
        module.SetupVoid("write", _ => true).SetVoidResult();
        module.SetupVoid("unwatch", _ => true).SetVoidResult();
        var service = new AppearanceThemeService(context.JSInterop.JSRuntime);
        await using var serviceLifetime = service.ConfigureAwait(continueOnCapturedContext: true);
        ValueTask initialization = service.InitializeAsync();
        await service.SetAsync(mode: "dark", direction: "rtl").ConfigureAwait(continueOnCapturedContext: true);
        read.SetResult("""{"themeMode":"light","direction":"ltr"}""");
        await initialization.ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(service.Current).IsEqualTo(new ThemePreference { ThemeMode = "dark", Direction = "rtl" });
    }
}
