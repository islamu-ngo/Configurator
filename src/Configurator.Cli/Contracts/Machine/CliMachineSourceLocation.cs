using Configurator.Core.Definitions;

namespace Configurator.Cli.Contracts.Machine;

internal sealed record CliMachineSourceLocation
{
    public required string SchemaPath { get; init; }
    public required int DocumentIndex { get; init; }
    public required int StartLine { get; init; }
    public required int StartColumn { get; init; }
    public required int EndLine { get; init; }
    public required int EndColumn { get; init; }

    internal static CliMachineSourceLocation FromSpan(string path, DefinitionSourceSpan span) => new()
    {
        SchemaPath = path,
        DocumentIndex = span.DocumentIndex,
        StartLine = span.StartLine,
        StartColumn = span.StartColumn,
        EndLine = span.EndLine,
        EndColumn = span.EndColumn
    };
}
