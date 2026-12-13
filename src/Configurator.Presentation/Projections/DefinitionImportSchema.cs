namespace Configurator.Presentation;

using Configurator.Core.Definitions;

public sealed record DefinitionImportSchemaExplanation(
    string FieldId, string Title, string? Help, IReadOnlyList<string> Path)
{
    internal static DefinitionImportSchemaExplanation? Resolve(PreparationDefinition definition,
        DefinitionImportSchemaLocation location)
    {
        FieldDefinition? field = definition.Fields.FirstOrDefault(item => item.Id == location.FieldId);
        if (field is null) return null;
        DefinitionNode schema = field.Node;
        var path = new List<string> { field.Id.ToString() };
        foreach (string name in location.RelativePath)
        {
            if (schema.Type != DefinitionNodeType.Mapping || !schema.Properties.TryGetValue(name, out DefinitionNode? child))
                break;
            path.Add(name);
            schema = child;
        }
        return new(FieldId: field.Id.ToString(), Title: field.Title, Help: field.Help, path.AsReadOnly());
    }
}
