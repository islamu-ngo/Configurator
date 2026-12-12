namespace Configurator.Browser.Components.Configuration;

using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Presentation.Theming;

/// <summary>Owns one browser form at a time, starting each workspace without secret consent.</summary>
internal sealed class ConfigurationFormLifetime : IDisposable
{
    private DefinitionFormModel? _current;
    private EventHandler? _comparisonChanged;
    private bool _disposed;

    public DefinitionFormModel? Current => _current;

    public DefinitionFormModel Open(PreparationDefinition definition, string locale, string? entry,
        ThemePreference appearance, EventHandler comparisonChanged)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_current is not null) throw new InvalidOperationException();
        _current = new DefinitionFormModel(definition, DefinitionSessionPrivacy.BrowserNoSecrets,
            BrowserLaunchSelection.EditingCapabilities, definition.Presentation is null
                ? DefinitionEditorVisibilityPolicy.Direct : DefinitionEditorVisibilityPolicy.Authored);
        if (definition.Presentation is not null) _current.SetDisclosureOverride(FieldDisclosure.Essential);
        _current.SelectLocale(locale);
        if (entry is not null) _current.SelectOutput(entry);
        _current.SetWorkspaceDensity(appearance.ToWorkspaceDensity());
        _current.SetWorkspaceNamingMode(appearance.ToWorkspaceNamingMode());
        _comparisonChanged = comparisonChanged;
        _current.ImportComparisonChanged += comparisonChanged;
        return _current;
    }

    public void Retire()
    {
        if (_current is null) return;
        _current.ImportComparisonChanged -= _comparisonChanged;
        _comparisonChanged = null;
        _current.Dispose();
        _current = null;
    }

    public void Dispose()
    {
        _disposed = true;
        Retire();
    }
}
