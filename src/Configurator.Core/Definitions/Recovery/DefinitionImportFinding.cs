namespace Configurator.Core.Definitions;

public sealed record DefinitionImportFinding(DefinitionImportFindingKind Kind, string Code,
    DefinitionImportSourceLocation? Source, DefinitionImportSchemaLocation? Schema);
