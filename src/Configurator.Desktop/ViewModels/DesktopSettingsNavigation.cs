namespace Configurator.Desktop.ViewModels;

/// <summary>Retains the selected settings panel while updating its localized title and description.</summary>
internal sealed class DesktopSettingsNavigation
{
    private readonly FormWorkspaceViewModel _workspace;
    private readonly Action<string> _changed;
    private readonly Action<string> _changing;
    private DesktopSettingsSection[] _settingsSections;
    private DesktopSettingsSection? _selectedSettingsSection;

    internal DesktopSettingsNavigation(FormWorkspaceViewModel workspace, Action<string> changing, Action<string> changed)
    {
        _changed = changed;
        _changing = changing;
        _workspace = workspace;
        _settingsSections =
        [
            new(DesktopSettingsSectionId.Appearance, title: workspace.Strings.Read("SettingsAppearanceTitle"), description: workspace.Strings.Read("SettingsAppearanceDescription")),
            new(DesktopSettingsSectionId.LanguageAndDirection, title: workspace.Strings.Read("SettingsLanguageTitle"), description: workspace.Strings.Read("SettingsLanguageDescription")),
            new(DesktopSettingsSectionId.KeyboardAndDialogs, title: workspace.Strings.Read("SettingsKeyboardTitle"), description: workspace.Strings.Read("SettingsKeyboardDescription")),
            new(DesktopSettingsSectionId.PrivacyAndHost, title: workspace.Strings.Read("SettingsPrivacyTitle"), description: workspace.Strings.Read("SettingsPrivacyDescription"))
        ];
        _selectedSettingsSection = _settingsSections[0];
    }

    internal IReadOnlyList<DesktopSettingsSection> SettingsSections => _settingsSections;
    internal DesktopSettingsSection? SelectedSettingsSection
    {
        get => _selectedSettingsSection;
        set
        {
            if (value is null || !_settingsSections.Contains(value) ||
                ReferenceEquals(objA: value, objB: _selectedSettingsSection)) return;
            _changing(nameof(SelectedSettingsSection));
            _selectedSettingsSection = value;
            _changed(nameof(SelectedSettingsSection));
            _changed(nameof(IsAppearanceSettings));
            _changed(nameof(IsLanguageSettings));
            _changed(nameof(IsKeyboardSettings));
            _changed(nameof(IsPrivacySettings));
        }
    }
    internal bool IsAppearanceSettings => SelectedSettingsSection?.Id == DesktopSettingsSectionId.Appearance;
    internal bool IsLanguageSettings => SelectedSettingsSection?.Id == DesktopSettingsSectionId.LanguageAndDirection;
    internal bool IsKeyboardSettings => SelectedSettingsSection?.Id == DesktopSettingsSectionId.KeyboardAndDialogs;
    internal bool IsPrivacySettings => SelectedSettingsSection?.Id == DesktopSettingsSectionId.PrivacyAndHost;

    internal void Refresh()
    {
        if (_settingsSections.Length < 4) return;
        _settingsSections[0].Refresh(title: _workspace.Strings.Read("SettingsAppearanceTitle"), description: _workspace.Strings.Read("SettingsAppearanceDescription"));
        _settingsSections[1].Refresh(title: _workspace.Strings.Read("SettingsLanguageTitle"), description: _workspace.Strings.Read("SettingsLanguageDescription"));
        _settingsSections[2].Refresh(title: _workspace.Strings.Read("SettingsKeyboardTitle"), description: _workspace.Strings.Read("SettingsKeyboardDescription"));
        _settingsSections[3].Refresh(title: _workspace.Strings.Read("SettingsPrivacyTitle"), description: _workspace.Strings.Read("SettingsPrivacyDescription"));
    }

    internal void Clear()
    {
        _settingsSections = [];
        _selectedSettingsSection = null;
    }
}
