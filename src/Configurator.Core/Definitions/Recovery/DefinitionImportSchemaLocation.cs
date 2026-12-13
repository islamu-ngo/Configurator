namespace Configurator.Core.Definitions;

/// <summary>Declared schema coordinates stop before dynamic entries; they grant no correction authority.</summary>
public sealed record DefinitionImportSchemaLocation
{
    internal DefinitionImportSchemaLocation(DefinitionFieldId fieldId, IEnumerable<string> relativePath)
    {
        FieldId = fieldId;
        RelativePath = Array.AsReadOnly(relativePath.ToArray());
    }
    public DefinitionFieldId FieldId { get; }
    public IReadOnlyList<string> RelativePath { get; }
}
