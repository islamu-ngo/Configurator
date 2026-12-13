namespace Configurator.Desktop.ViewModels.Shell;

using System.ComponentModel;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.ViewModels.Editors;
using Configurator.Presentation;

/// <summary>Forwards native theme changes and applies the default naming mode to the active form.</summary>
internal sealed class DesktopWorkspaceAppearance
{
    private readonly FormWorkspaceViewModel _workspace;
    private readonly Action<string?> _changed;
    private IDesktopAppearance? _theme;
    private WorkspaceNamingMode _defaultNamingMode = WorkspaceNamingMode.Humanized;

    internal DesktopWorkspaceAppearance(FormWorkspaceViewModel workspace, IDesktopAppearance? theme, Action<string?> changed)
    {
        _workspace = workspace;
        _changed = changed;
        _theme = theme;
        if (_theme is not null) _theme.PropertyChanged += OnAppearanceChanged;
    }

    internal int AppearanceIndex
    {
        get => _theme?.AppearanceIndex ?? 0;
        set { if (_theme is not null) _theme.AppearanceIndex = value; }
    }
    internal int AccentIndex
    {
        get => _theme?.AccentIndex ?? 0;
        set { if (_theme is not null) _theme.AccentIndex = value; }
    }

    internal WorkspaceNamingMode DefaultNamingMode
    {
        get => _defaultNamingMode;
        set
        {
            if (!Enum.IsDefined(value) || value == _defaultNamingMode) return;
            _defaultNamingMode = value;
            _workspace.DefaultNamingMode = value;
            _changed(nameof(DefaultNamingMode));
            _changed(nameof(DefaultNamingModeIndex));
        }
    }
    internal int DefaultNamingModeIndex
    {
        get => (int)_defaultNamingMode;
        set
        {
            if (value is >= 0 and <= 1) DefaultNamingMode = (WorkspaceNamingMode)value;
        }
    }

    private void OnAppearanceChanged(object? sender, PropertyChangedEventArgs args) => _changed(args.PropertyName);

    internal void Detach()
    {
        if (_theme is not null) _theme.PropertyChanged -= OnAppearanceChanged;
        _theme = null;
    }
}
