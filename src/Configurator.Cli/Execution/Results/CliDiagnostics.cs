using Configurator.Core.Definitions;

namespace Configurator.Cli.Execution.Results;

internal static class CliDiagnostics
{
    internal static CliMachineDiagnostic Sanitize(CliMachineDiagnostic diagnostic)
    {
        CliMachineSourceLocation? source = CliDiagnosticLocations.Source(diagnostic.Source);
        string? constraintId = ConstraintId(diagnostic);
        return diagnostic with
        {
            Code = Code(diagnostic.Code),
            Path = Pointer(diagnostic.Path),
            Severity = diagnostic.Severity is "error" or "warning" or "info" ? diagnostic.Severity : "error",
            Line = diagnostic.Line > 0 ? diagnostic.Line : null,
            Column = diagnostic.Column > 0 ? diagnostic.Column : null,
            ByteOffset = diagnostic.ByteOffset >= 0 ? diagnostic.ByteOffset : null,
            Source = source,
            Correction = source is null ? CliDiagnosticLocations.Correction(diagnostic.Correction) : null,
            ConstraintId = constraintId,
            Targets = constraintId is not null && source is null ? CliDiagnosticLocations.Targets(diagnostic) : null
        };
    }

    private static string Pointer(string pointer)
    {
        if (pointer.Length > 256 || pointer.Any(char.IsControl)) return "";
        try { return DefinitionPath.Parse(pointer).ToPointer(); }
        catch (DefinitionException) { return ""; }
    }

    private static string Code(string code) =>
        code.Length is > 0 and <= 96 && code.All(character => char.IsAsciiLetterOrDigit(character) || character == '-')
            ? code : "diagnostic-invalid";

    private static string? ConstraintId(CliMachineDiagnostic diagnostic) =>
        diagnostic.ConstraintId is { Length: > 0 and <= 64 } rule
        && char.IsAsciiLetter(rule[0]) && rule.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') ? rule : null;
}
