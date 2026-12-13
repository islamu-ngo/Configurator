namespace Configurator.Desktop.ViewModels.Panels;

using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Configurator.Core.Definitions;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Resources;
using Configurator.Desktop.ViewModels.Editors;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Presentation;

/// <summary>
/// Metadata-only contextual inspector displaying schema rules, validation bounds, and output bindings.
/// Never reads or displays answer snapshot values or draft inputs.
/// </summary>
internal sealed partial class DesktopInspectorViewModel : ObservableObject, IDisposable
{
    private readonly FormWorkspaceViewModel _workspace;
    private readonly ISecretClipboardService? _clipboard;
    private DefinitionFormModel? _form;
    private DefinitionPath? _inspectedPath;
    private bool _disposed;

    [ObservableProperty]
    private bool _hasSelection;
    [ObservableProperty]
    private string _title = string.Empty;
    [ObservableProperty]
    private string _pathDisplay = string.Empty;
    [ObservableProperty]
    private string _wireToken = string.Empty;
    [ObservableProperty]
    private string _typeDisplay = string.Empty;
    [ObservableProperty]
    private string _sensitivityBadge = string.Empty;
    [ObservableProperty]
    private string _description = string.Empty;
    [ObservableProperty]
    private string _instructions = string.Empty;
    [ObservableProperty]
    private string _units = string.Empty;
    [ObservableProperty]
    private string _defaultText = string.Empty;
    [ObservableProperty]
    private string _ifOmittedDisplay = string.Empty;
    [ObservableProperty]
    private string _constraintsSummary = string.Empty;
    [ObservableProperty]
    private bool _isDeprecated;
    [ObservableProperty]
    private string _deprecationGuidance = string.Empty;
    [ObservableProperty]
    private bool _isController;
    [ObservableProperty]
    private string _controllerImpact = string.Empty;
    [ObservableProperty]
    private string _controlledBySummary = string.Empty;
    [ObservableProperty]
    private IReadOnlyList<string> _outputBindings = [];
    [ObservableProperty]
    private IReadOnlyList<DefinitionGuidanceLink> _links = [];

    public DesktopInspectorViewModel(FormWorkspaceViewModel workspace, ISecretClipboardService? clipboard = null)
    {
        _workspace = workspace;
        _clipboard = clipboard;
        _workspace.PropertyChanged += WorkspacePropertyChanged;
        AttachForm(_workspace.Form);
    }

    public DesktopStrings Strings => _workspace.Strings;
    public bool HasWireToken => WireToken.Length > 0;
    public bool HasDescription => Description.Length > 0;
    public bool HasInstructions => Instructions.Length > 0;
    public bool HasUnits => Units.Length > 0;
    public bool HasDefaultText => DefaultText.Length > 0;
    public bool HasIfOmitted => IfOmittedDisplay.Length > 0;
    public bool HasConstraints => ConstraintsSummary.Length > 0;
    public bool HasControllerImpact => ControllerImpact.Length > 0;
    public bool HasControlledBy => ControlledBySummary.Length > 0;
    public bool HasOutputBindings => OutputBindings.Count > 0;

    [RelayCommand]
    private async Task CopyOutputBindingAsync(string binding)
    {
        if (!_disposed && _clipboard is not null && OutputBindings.Contains(binding, StringComparer.Ordinal))
            await _clipboard.CopyAsync(binding).ConfigureAwait(continueOnCapturedContext: true);
    }
    public bool HasLinks => Links.Count > 0;

    public void InspectField(FieldViewModel? field)
    {
        if (_disposed) return;
        InspectPath(field?.EditorPath);
    }

    public void InspectPath(DefinitionPath? path)
    {
        if (_disposed) return;
        _inspectedPath = path;
        Refresh();
    }

    public void Refresh()
    {
        if (_disposed || _form is null || _inspectedPath is null)
        {
            ClearSelection();
            return;
        }

        DefinitionEditorPresentation? presentation = _form.GetEditorPresentation(_inspectedPath);
        DefinitionFieldValidation validation = _form.GetFieldValidation(_inspectedPath);
        DefinitionDiscoveryEntry? metadata = _form.GetFieldMetadata(_inspectedPath);
        if (presentation is null && metadata is null)
        {
            ClearSelection();
            return;
        }

        HasSelection = true;
        UpdateIdentity(_inspectedPath, presentation, metadata, validation.RequiresMasking);
        UpdateHelp(presentation, metadata, validation.RequiresMasking);
        ConstraintsSummary = Constraints(presentation, validation, _form.Locale);
        UpdateRelationships(presentation, metadata);
        NotifyDerivedProperties();
    }

    private void UpdateIdentity(DefinitionPath path, DefinitionEditorPresentation? presentation,
        DefinitionDiscoveryEntry? metadata, bool masked)
    {
        Title = presentation?.Title ?? metadata?.Title ?? string.Empty;
        PathDisplay = "/" + string.Join("/", path.Segments);
        WireToken = masked ? string.Empty : (presentation?.WireToken ?? string.Empty);
        UpdateType(presentation, metadata, masked);
    }

    private void UpdateType(DefinitionEditorPresentation? presentation, DefinitionDiscoveryEntry? metadata, bool masked)
    {
        DefinitionNodeType? nodeType = presentation?.Schema.Type ?? metadata?.Type;
        TypeDisplay = nodeType?.ToString() ?? string.Empty;

        FieldSensitivity sensitivity = metadata?.Sensitivity ?? (masked ? FieldSensitivity.Secret : FieldSensitivity.Public);
        SensitivityBadge = Strings[sensitivity == FieldSensitivity.Public
            ? "ExplorerSensitivityPublic"
            : "ExplorerSensitivityPrivate"];
    }

    private void UpdateHelp(DefinitionEditorPresentation? presentation, DefinitionDiscoveryEntry? metadata, bool masked)
    {
        Description = presentation?.Description ?? metadata?.Help ?? string.Empty;
        Instructions = presentation?.Instructions ?? metadata?.Instructions ?? string.Empty;
        UpdateDefaults(presentation, masked);
    }

    private void UpdateDefaults(DefinitionEditorPresentation? presentation, bool masked)
    {
        Units = presentation?.Units ?? string.Empty;
        DefaultText = masked ? string.Empty : (presentation?.DefaultText ?? string.Empty);
        IfOmittedDisplay = presentation?.IfOmittedDisplay ?? string.Empty;
    }

    private static string Constraints(DefinitionEditorPresentation? presentation, DefinitionFieldValidation validation,
        string locale)
    {
        var bounds = validation.Bounds.Select(bound =>
            PresentationStrings.Format(key: "Field" + bound.Kind, locale: locale, bound.Value));
        string? format = presentation is not null &&
                         presentation.Schema.Keywords.TryGetProperty("format", out var formatEl) &&
                         formatEl.ValueKind == System.Text.Json.JsonValueKind.String
            ? formatEl.GetString()
            : null;
        string[] constraintParts = (format is not null ? new[] { format } : Array.Empty<string>())
            .Concat(bounds)
            .ToArray();
        return string.Join(" | ", constraintParts);
    }

    private void UpdateRelationships(DefinitionEditorPresentation? presentation, DefinitionDiscoveryEntry? metadata)
    {
        IsDeprecated = presentation?.IsDeprecated == true;
        DeprecationGuidance = presentation?.DeprecationGuidance ?? string.Empty;
        IsController = presentation?.IsController == true;
        ControllerImpact = presentation?.ControllerImpactSummary ?? string.Empty;
        ControlledBySummary = metadata is { ActiveControllerFields.Count: > 0 }
            ? string.Join(", ", metadata.ActiveControllerFields)
            : string.Empty;

        UpdateBindings(metadata);
        Links = presentation?.Links ?? [];
    }

    private void UpdateBindings(DefinitionDiscoveryEntry? metadata)
    {
        OutputBindings = metadata is null ? [] : Array.AsReadOnly(metadata.OutputArtifactIds
            .Concat(metadata.BindingKeys).Distinct(StringComparer.Ordinal).ToArray());
    }

    private void ClearSelection()
    {
        HasSelection = false;
        Title = string.Empty;
        PathDisplay = string.Empty;
        WireToken = string.Empty;
        TypeDisplay = string.Empty;
        SensitivityBadge = string.Empty;
        Description = string.Empty;
        Instructions = string.Empty;
        Units = string.Empty;
        DefaultText = string.Empty;
        IfOmittedDisplay = string.Empty;
        ConstraintsSummary = string.Empty;
        IsDeprecated = false;
        DeprecationGuidance = string.Empty;
        IsController = false;
        ControllerImpact = string.Empty;
        ControlledBySummary = string.Empty;
        OutputBindings = [];
        Links = [];
        NotifyDerivedProperties();
    }

    private void NotifyDerivedProperties()
    {
        OnPropertyChanged(nameof(HasWireToken));
        OnPropertyChanged(nameof(HasDescription));
        OnPropertyChanged(nameof(HasInstructions));
        OnPropertyChanged(nameof(HasUnits));
        OnPropertyChanged(nameof(HasDefaultText));
        OnPropertyChanged(nameof(HasIfOmitted));
        OnPropertyChanged(nameof(HasConstraints));
        OnPropertyChanged(nameof(HasControllerImpact));
        OnPropertyChanged(nameof(HasControlledBy));
        OnPropertyChanged(nameof(HasOutputBindings));
        OnPropertyChanged(nameof(HasLinks));
    }

    private void AttachForm(DefinitionFormModel? next)
    {
        if (ReferenceEquals(objA: _form, objB: next)) return;
        if (_form is not null) _form.ViewChanged -= FormViewChanged;
        _form = next;
        _inspectedPath = null;
        if (_form is not null) _form.ViewChanged += FormViewChanged;
        Refresh();
    }

    private void WorkspacePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_disposed) return;
        if (args.PropertyName == nameof(FormWorkspaceViewModel.Form)) AttachForm(_workspace.Form);
        else if (args.PropertyName is nameof(FormWorkspaceViewModel.Strings) or nameof(FormWorkspaceViewModel.NamingMode))
        {
            OnPropertyChanged(nameof(Strings));
            Refresh();
        }
    }

    private void FormViewChanged(object? sender, EventArgs args) => Refresh();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _workspace.PropertyChanged -= WorkspacePropertyChanged;
        if (_form is not null) _form.ViewChanged -= FormViewChanged;
    }
}
