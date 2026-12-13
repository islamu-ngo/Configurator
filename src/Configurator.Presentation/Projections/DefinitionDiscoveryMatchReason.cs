namespace Configurator.Presentation;

public enum DefinitionDiscoveryMatchReason
{
    None = 0,
    All = 1,
    BindingKey,
    FieldId,
    Title,
    SearchTerm,
    Help,
    Metadata
}
