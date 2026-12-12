namespace Configurator.Browser.Services;

using Configurator.Presentation.Theming;
using Microsoft.JSInterop;
using MudBlazor;

/// <summary>Local presentation preferences and shared ISLAMU Event theme resolution, isolated from workspace answers.</summary>
internal sealed class AppearanceThemeService(IJSRuntime javascript) : IAsyncDisposable
{
    private IJSObjectReference? _module;
    private DotNetObjectReference<AppearanceThemeService>? _reference;
    private bool _initialized;
    private bool _systemDark;
    private bool _systemHighContrast;
    private bool _automaticRtl;
    private bool _disposed;
    private long _generation;

    public ThemePreference Current { get; private set; } = new();

    public bool IsDark => Current.ThemeMode is "dark" or "darkhighcontrast"
        || (Current.ThemeMode == "system" && (Current.ThemeKey == "dark-hc" || (Current.ThemeKey != "light-hc" && _systemDark)));

    public bool IsHighContrast => Current.ThemeMode is "lighthighcontrast" or "darkhighcontrast"
        || (Current.ThemeMode == "system" && _systemHighContrast)
        || Current.ThemeKey is "light-hc" or "dark-hc";

    public bool IsRtl => Current.Direction == "rtl" || (Current.Direction == "auto" && _automaticRtl);

    public event EventHandler? Changed;

    public async ValueTask InitializeAsync()
    {
        if (_initialized || _disposed) return;
        _initialized = true;
        long generation = _generation;
        try
        {
            IJSObjectReference module = await javascript.InvokeAsync<IJSObjectReference>("import", "./js/browser-appearance.js").ConfigureAwait(continueOnCapturedContext: true);
            if (_disposed)
            {
                await module.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
                return;
            }

            _module = module;
            ThemePreference preference = ThemePreference.Parse(await _module.InvokeAsync<string?>("read").ConfigureAwait(continueOnCapturedContext: true));
            if (_disposed) return;
            if (generation == _generation) Current = preference;
            _reference = DotNetObjectReference.Create(this);
            await ApplyToDomAsync(Current).ConfigureAwait(continueOnCapturedContext: true);
            await _module.InvokeVoidAsync("watch", _reference).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (JSException)
        {
            // Storage and platform restrictions must not prevent local configuration work.
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public ValueTask SetDensityAsync(string density) =>
        ThemePreference.IsDensity(density)
            ? SetAsync(mode: Current.ThemeMode, direction: Current.Direction, density: density)
            : ValueTask.CompletedTask;

    public ValueTask SetNamingModeAsync(string namingMode) =>
        ThemePreference.IsNamingMode(namingMode)
            ? SetAsync(mode: Current.ThemeMode, direction: Current.Direction, namingMode: namingMode)
            : ValueTask.CompletedTask;

    public ValueTask SetToolbarLabelsAsync(string toolbarLabels) =>
        ThemePreference.IsToolbarLabels(toolbarLabels)
            ? SetAsync(mode: Current.ThemeMode, direction: Current.Direction, toolbarLabels: toolbarLabels)
            : ValueTask.CompletedTask;

    public ValueTask SetModeAsync(string mode) =>
        ThemePreference.IsThemeMode(mode)
            ? SetAsync(mode: mode, direction: Current.Direction)
            : ValueTask.CompletedTask;

    public ValueTask SetDirectionAsync(string direction) =>
        ThemePreference.IsDirection(direction)
            ? SetAsync(mode: Current.ThemeMode, direction: direction)
            : ValueTask.CompletedTask;

    public ValueTask SetThemePresetAsync(string themeKey) =>
        ThemePresetCatalog.IsValidPresetKey(themeKey)
            ? SetAsync(mode: Current.ThemeMode, direction: Current.Direction, themeKey: themeKey)
            : ValueTask.CompletedTask;

    public ValueTask SetCustomThemeAsync(string naturalHex, string brandHex, string? baseMode = null)
    {
        if (!HslColor.TryNormalizeHex(naturalHex, out string normalizedNatural)
            || !HslColor.TryNormalizeHex(brandHex, out string normalizedBrand))
        {
            return ValueTask.CompletedTask;
        }

        string targetMode = baseMode is not null && ThemePreference.IsThemeMode(baseMode) ? baseMode : Current.ThemeMode;
        return SetAsync(
            mode: targetMode,
            direction: Current.Direction,
            themeKey: ThemePresetCatalog.CustomThemeKey,
            customNaturalHex: normalizedNatural,
            customBrandHex: normalizedBrand);
    }

    public async ValueTask SetAsync(
        string mode,
        string direction,
        string? density = null,
        string? namingMode = null,
        string? themeKey = null,
        string? customNaturalHex = null,
        string? customBrandHex = null,
        string? toolbarLabels = null)
    {
        if (_disposed) return;
        ThemePreference? selection = Normalize(new ThemePreference
        {
            ThemeMode = mode,
            ThemeKey = themeKey ?? Current.ThemeKey,
            CustomNaturalHex = customNaturalHex ?? Current.CustomNaturalHex,
            CustomBrandHex = customBrandHex ?? Current.CustomBrandHex,
            Direction = direction,
            Density = density ?? Current.Density,
            NamingMode = namingMode ?? Current.NamingMode,
            ToolbarLabels = toolbarLabels ?? Current.ToolbarLabels
        });
        if (selection is null) return;

        long generation = ++_generation;
        Current = selection;
        Changed?.Invoke(this, EventArgs.Empty);
        await PersistSelectionAsync(generation).ConfigureAwait(continueOnCapturedContext: true);
    }

    private static ThemePreference? Normalize(ThemePreference selection)
    {
        if (!ThemePreference.IsThemeMode(selection.ThemeMode)
            || !ThemePreference.IsDirection(selection.Direction)
            || !ThemePreference.IsDensity(selection.Density)
            || !ThemePreference.IsNamingMode(selection.NamingMode)
            || !ThemePreference.IsThemeKey(selection.ThemeKey)
            || !ThemePreference.IsToolbarLabels(selection.ToolbarLabels)
            || !HslColor.TryNormalizeHex(selection.CustomNaturalHex, out string normalizedNatural)
            || !HslColor.TryNormalizeHex(selection.CustomBrandHex, out string normalizedBrand))
        {
            return null;
        }

        return selection with { CustomNaturalHex = normalizedNatural, CustomBrandHex = normalizedBrand };
    }

    private async ValueTask PersistSelectionAsync(long generation)
    {
        if (_module is null) return;
        try
        {
            string canonicalJson = Current.ToJson();
            await _module.InvokeVoidAsync("write", canonicalJson).ConfigureAwait(continueOnCapturedContext: true);
            if (_disposed || generation != _generation) return;
            await ApplyToDomAsync(Current).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (JSException)
        {
            // Retain the selected presentation for this tab when persistence is unavailable.
        }
    }

    [JSInvokable]
    public void SystemPreferencesChanged(bool dark, bool rtl) =>
        SystemPreferencesWithContrastChanged(dark: dark, rtl: rtl, highContrast: _systemHighContrast);

    [JSInvokable]
    public void SystemPreferencesWithContrastChanged(bool dark, bool rtl, bool highContrast)
    {
        if (_disposed) return;
        _systemDark = dark;
        _automaticRtl = rtl;
        _systemHighContrast = highContrast;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public MudTheme CreateTheme() => BrowserThemeFactory.Create(Current, _systemHighContrast);

    private ValueTask ApplyToDomAsync(ThemePreference state) =>
        _module is null
            ? ValueTask.CompletedTask
            : _module.InvokeVoidAsync("apply", state.ToJson());

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        if (_module is not null)
        {
            try
            {
                await _module.InvokeVoidAsync("unwatch").ConfigureAwait(continueOnCapturedContext: true);
                await _module.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
            }
            catch (JSDisconnectedException)
            {
            }
        }

        _reference?.Dispose();
        Changed = null;
    }
}
