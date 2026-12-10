namespace Configurator.Desktop.ViewModels;

using System.Text.Json;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Configurator.Core.Definitions;
using Configurator.Desktop.Resources;

/// <summary>Read-only preview of an admitted definition without creating an answer workspace.</summary>
public sealed partial class DefinitionExplorerViewModel : ObservableObject
{
    public sealed record FieldItem(
        string Id,
        string Title,
        string WireKey,
        string TypeLabel,
        bool IsRequired,
        string SensitivityLabel,
        string OutputReachLabel,
        FlowDirection OutputReachFlowDirection,
        string? Units,
        string? IfOmittedDisplay,
        string? DeprecationGuidance);

    public sealed record SectionItem(
        string Id,
        string Title,
        string? Description,
        IReadOnlyList<FieldItem> Fields);

    public sealed record OutputItem(
        string Id,
        string FileName,
        string Format);

    private readonly Action<Definition> _configureCallback;
    private Definition? _definition;

    [ObservableProperty]
    private bool _isOpen;
    [ObservableProperty]
    private string _title = string.Empty;
    [ObservableProperty]
    private string _applicationId = string.Empty;
    [ObservableProperty]
    private string _softwareVersion = string.Empty;
    [ObservableProperty]
    private bool _development;
    [ObservableProperty]
    private string _digest = string.Empty;
    [ObservableProperty]
    private IReadOnlyList<SectionItem> _sections = [];
    [ObservableProperty]
    private IReadOnlyList<OutputItem> _outputs = [];

    public DefinitionExplorerViewModel(Action<Definition> configureCallback)
    {
        _configureCallback = configureCallback;
        CloseCommand = new RelayCommand(Close);
        ConfigureCommand = new RelayCommand(() =>
        {
            if (_definition is { } definition)
            {
                Close();
                _configureCallback(definition);
            }
        }, () => _definition is not null);
    }

    public IRelayCommand CloseCommand { get; }
    public IRelayCommand ConfigureCommand { get; }

    public void Show(Definition definition, DesktopStrings strings, bool development = false)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(strings);
        _definition = definition;
        Title = definition.Title;
        ApplicationId = definition.ApplicationId;
        SoftwareVersion = definition.ApplicationVersions[0];
        Development = development;
        Digest = definition.Digest.ToString();

        var sectionList = new List<SectionItem>();
        if (definition.Preparation.Presentation is { Sections.Count: > 0 } presentation)
        {
            foreach (DefinitionSection section in presentation.Sections)
            {
                var items = section.Fields
                    .Distinct(StringComparer.Ordinal)
                    .Select(id => definition.Preparation.Fields.FirstOrDefault(field => string.Equals(a: field.Id, b: id, StringComparison.Ordinal)))
                    .Where(field => field is not null)
                    .Select(field => CreateFieldItem(field!, definition.Preparation.OutputReach, strings))
                    .ToArray();
                sectionList.Add(new SectionItem(Id: section.Id, Title: section.Title, Description: section.Description, items));
            }
        }
        else
        {
            var items = definition.Preparation.Fields.Select(field => CreateFieldItem(field, definition.Preparation.OutputReach, strings)).ToArray();
            sectionList.Add(new SectionItem(Id: "configuration", Title: strings["Configure"], Description: null, items));
        }

        Sections = Array.AsReadOnly(sectionList.ToArray());
        Outputs = Array.AsReadOnly(definition.Preparation.Artifacts
            .Select(artifact => new OutputItem(Id: artifact.Id, FileName: artifact.FileName, Format: artifact.Format.ToString()))
            .ToArray());
        IsOpen = true;
        ConfigureCommand.NotifyCanExecuteChanged();
    }

    public void Close()
    {
        IsOpen = false;
        _definition = null;
        Sections = [];
        Outputs = [];
        Title = string.Empty;
        ApplicationId = string.Empty;
        Digest = string.Empty;
        SoftwareVersion = string.Empty;
        Development = false;
        ConfigureCommand.NotifyCanExecuteChanged();
    }

    private static FieldItem CreateFieldItem(FieldDefinition field, DefinitionOutputReachIndex outputReach, DesktopStrings strings)
    {
        bool isPrivate = DefinitionSensitivityPolicy.SensitivityOf(field.Node) != FieldSensitivity.Public;
        DefinitionFieldPresentationMetadata meta = field.Node.PresentationMetadata;
        string title = field.Node.Keywords.TryGetProperty("title", out JsonElement t) && t.ValueKind == JsonValueKind.String
            ? t.GetString()! : field.Title;
        string? defaultText = meta.DefaultText;
        string reachLabel = outputReach.GetReach(DefinitionPath.FromSegments([field.Name])) switch
        {
            DefinitionOutputReach.Never => strings["OutputReachNever"],
            DefinitionOutputReach.Conditional => strings["OutputReachConditional"],
            DefinitionOutputReach.Always => strings["OutputReachAlways"],
            _ => throw new InvalidOperationException("Unknown output reach.")
        };
        return new FieldItem(
            Id: field.Id,
            Title: title,
            WireKey: field.Name,
            TypeLabel: field.Node.Type.ToString(),
            field.Required,
            SensitivityLabel: strings[isPrivate ? "ExplorerSensitivityPrivate" : "ExplorerSensitivityPublic"],
            OutputReachLabel: reachLabel,
            strings.Culture.TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            Units: meta.Units,
            IfOmittedDisplay: string.IsNullOrEmpty(defaultText) ? null : defaultText,
            DeprecationGuidance: meta.DeprecationGuidance);
    }
}
