namespace Configurator.Core.Definitions;

public sealed record DefinitionImportResult(bool Succeeded, AnswerSnapshot? Answers, string Code)
{
    public IReadOnlyList<DefinitionFieldId> ProvidedFields { get; init; } = [];
    public DefinitionDiagnostic? Diagnostic { get; init; }
    public IReadOnlyList<DefinitionDiagnostic> Warnings { get; internal init; } = [];
    public DefinitionImportSchemaLocation? Schema { get; init; }
    public override string ToString() => $"{nameof(DefinitionImportResult)}:{Code}";
}
