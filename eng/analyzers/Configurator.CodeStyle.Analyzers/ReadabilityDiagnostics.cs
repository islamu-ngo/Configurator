using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Configurator.CodeStyle.Analyzers;

internal static class ReadabilityDiagnostics
{
    private const string Category = "Readability";

    internal static readonly DiagnosticDescriptor BooleanLiteral = Create(
        "CG0001", "Name ambiguous Boolean arguments", "Name the positional Boolean literal arguments");
    internal static readonly DiagnosticDescriptor NullOrDefaultRun = Create(
        "CG0002", "Name consecutive null or default arguments", "Name the consecutive positional null or default arguments");
    internal static readonly DiagnosticDescriptor SameTypeRun = Create(
        "CG0003", "Name adjacent arguments of the same type", "Name adjacent positional arguments with the same parameter type");
    internal static readonly DiagnosticDescriptor RedundantName = Create(
        "CG0004", "Remove redundant argument names", "Remove argument names that do not clarify the call or affect binding");
    internal static readonly DiagnosticDescriptor PositionalRecord = Create(
        "CG0005", "Prefer a nominal record for a complex parameter list", "Replace the positional record with a nominal record");
    internal static readonly DiagnosticDescriptor PossibleSwap = Create(
        "CG0006", "Check suspected swapped arguments", "Check the positional arguments: two identifiers match each other's parameter names",
        DiagnosticSeverity.Warning);

    internal static ImmutableArray<DiagnosticDescriptor> All { get; } =
        [BooleanLiteral, NullOrDefaultRun, SameTypeRun, RedundantName, PositionalRecord, PossibleSwap];

    private static DiagnosticDescriptor Create(string id, string title, string message,
        DiagnosticSeverity severity = DiagnosticSeverity.Info) =>
        new(id, title, message, Category, severity, isEnabledByDefault: true);
}
