namespace Configurator.Core.Definitions;

using System.Text.Json;

/// <summary>Admitted preparation semantics. No release identity, source bytes or publication authority.</summary>
public sealed class PreparationDefinition
{
    private readonly Lazy<DefinitionOutputReachIndex> _outputReach;
    public DefinitionOutputReachIndex OutputReach => _outputReach.Value;

    internal PreparationDefinition(DefinitionNode configuration, JsonElement artifacts, DefinitionSourceMap sourceMap,
        JsonElement locales, IEnumerable<string> capabilities, JsonElement? presentation, JsonElement? deployment,
        JsonElement? localization)
    {
        Configuration = configuration;
        SourceMap = sourceMap;
        FieldSensitivity inherited = FieldDefinition.SensitivityOf(configuration);
        Fields = Array.AsReadOnly(configuration.OrderedPropertyNames.Select(name => new FieldDefinition(
            name, configuration.Properties[name], configuration.Required.Contains(name, StringComparer.Ordinal), inherited)).ToArray());
        Artifacts = Array.AsReadOnly(artifacts.EnumerateArray().Select(item => new ArtifactDefinition(item, configuration)).ToArray());
        ScopeIndex = new DefinitionScopeIndex(Artifacts);
        _outputReach = new(() => new DefinitionOutputReachIndex(Artifacts));
        Locales = Array.AsReadOnly(locales.EnumerateArray().Select(item => item.GetString()!).ToArray());
        RequiredCapabilities = Array.AsReadOnly(capabilities.ToArray());
        Presentation = presentation is { } p ? new DefinitionPresentation(p) : null;
        Deployment = deployment is { } d ? new DefinitionDeployment(d) : null;
        Localization = new DefinitionLocalization(Locales, localization);
    }

    internal DefinitionScopeIndex ScopeIndex { get; }
    public DefinitionNode Configuration { get; }
    public DefinitionSourceMap SourceMap { get; }
    public IReadOnlyList<string> Locales { get; }
    public IReadOnlyList<string> RequiredCapabilities { get; }
    public IReadOnlyList<FieldDefinition> Fields { get; }
    public IReadOnlyList<ArtifactDefinition> Artifacts { get; }
    public DefinitionPresentation? Presentation { get; }
    public DefinitionDeployment? Deployment { get; }
    public DefinitionLocalization Localization { get; }
}
