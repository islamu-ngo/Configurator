namespace Configurator.Core.Definitions;

internal sealed record DefinitionImportObservation
{
    internal required DefinitionImportObservationState State { get; init; }
    internal required bool CompleteSubtree { get; init; }
    internal required bool CompleteContainer { get; init; }
    internal required DefinitionImportSourceLocation? Source { get; init; }
    internal IReadOnlyList<string>? MapEntries { get; init; }
}
