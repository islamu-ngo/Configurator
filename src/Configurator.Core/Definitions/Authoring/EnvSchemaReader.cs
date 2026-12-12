namespace Configurator.Core.Definitions.Authoring;

using System.Buffers;
using System.Globalization;
using System.Text;
using Configurator.Core.Composition;

/// <summary>Reads one bounded static declaration document. No authority to acquire or evaluate input.</summary>
public static class EnvSchemaReader
{
    public static EnvSchemaImportResult Import(ReadOnlyMemory<byte> source, EnvSchemaImportOptions options,
        CancellationToken cancellationToken = default)
        => Read(source, options, new CompositionBudget(CompositionLimits.Default), project: false, cancellationToken);

    // The acquisition owner charges aggregate source bytes across its full closure before calling this seam.
    internal static EnvSchemaImportResult ImportFragment(ReadOnlyMemory<byte> source, EnvSchemaImportOptions options,
        CompositionBudget budget, CancellationToken cancellationToken = default)
        => Read(source, options, budget, project: true, cancellationToken);

    private static EnvSchemaImportResult Read(ReadOnlyMemory<byte> source, EnvSchemaImportOptions options,
        CompositionBudget budget, bool project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!Enum.IsDefined(options.Dialect) || !Enum.IsDefined(options.Metadata) || !Enum.IsDefined(options.Unsupported))
            throw new ArgumentOutOfRangeException(nameof(options));
        ArgumentOutOfRangeException.ThrowIfNegative(options.DocumentOrdinal);
        var work = new Work(budget, options.DocumentOrdinal);
        try
        {
            if (source.Length > CompositionLimits.DefaultAggregateSourceBytes)
                throw new CompositionException(CompositionFailureCode.LimitExceeded);
            cancellationToken.ThrowIfCancellationRequested();
            using var owned = MemoryPool<byte>.Shared.Rent(Math.Max(val1: 1, val2: source.Length));
            Span<byte> bytes = owned.Memory.Span[..source.Length];
            source.Span.CopyTo(bytes);
            try { return ImportOwned(bytes, options, work, project, cancellationToken); }
            finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (CompositionException)
        {
            return Refused("env-schema-limit", new() { Line = 1, Column = 1, DocumentOrdinal = options.DocumentOrdinal });
        }
    }

    private static EnvSchemaImportResult ImportOwned(ReadOnlySpan<byte> bytes, EnvSchemaImportOptions options,
        Work work, bool project, CancellationToken cancellationToken)
    {
        int line = 1, column = 1, offset = 0;
        ReadOnlySpan<byte> remaining = bytes;
        while (!remaining.IsEmpty)
        {
            if ((offset & 1023) < 4) cancellationToken.ThrowIfCancellationRequested();
            if (Rune.DecodeFromUtf8(remaining, out Rune rune, out int consumed) != OperationStatus.Done)
                return Refused("env-schema-utf8", new() { Line = line, Column = column, DocumentOrdinal = options.DocumentOrdinal });
            if (IsForbidden(rune, remaining))
                work.Refusal("env-schema-character", new() { Line = line, Column = column });
            if (rune.Value == '\n') { line++; column = 1; }
            else column++;
            remaining = remaining[consumed..];
            offset += consumed;
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (work.Errors.Count != 0) return work.Finish(null);
        var scanner = new EnvSchemaScanner(Encoding.UTF8.GetString(bytes), work, cancellationToken);
        scanner.Read();
        return EnvSchemaLowering.Lower(scanner.Root, scanner.Items, options, work, project, cancellationToken);
    }

    private static bool IsForbidden(Rune rune, ReadOnlySpan<byte> remaining) =>
        rune.Value == '\r' && (remaining.Length < 2 || remaining[1] != '\n')
        || Rune.GetUnicodeCategory(rune) == UnicodeCategory.Control && rune.Value is not ('\t' or '\r' or '\n')
        || rune.Value == 0xfeff;

    private static EnvSchemaImportResult Refused(string code, EnvSchemaPosition position)
        => new(null, [new(code, position)], []);

    internal sealed class Work(CompositionBudget budget, int documentOrdinal)
    {
        internal int DocumentOrdinal { get; } = documentOrdinal;
        internal readonly CompositionBudget Budget = budget;
        internal readonly List<EnvSchemaDiagnostic> Errors = [];
        internal readonly List<EnvSchemaTransformation> Ledger = [];
        internal EnvSchemaImportResult Finish(EnvSchemaCandidate? candidate)
            => new(Errors.Count == 0 ? candidate : null,
                [.. Errors.OrderBy(error => error.Path.Line).ThenBy(error => error.Path.Column)],
                [.. Ledger.OrderBy(row => row.Position.Line).ThenBy(row => row.Position.Column)]);
        internal void Error(string code, EnvSchemaPosition position)
        {
            if (Errors.Count == 100) throw new CompositionException(CompositionFailureCode.LimitExceeded);
            Errors.Add(new(code, position with { DocumentOrdinal = DocumentOrdinal }));
        }

        internal void Refusal(string code, EnvSchemaPosition position)
        {
            Error(code, position);
            Row(classification: "unsupported", code: code, position);
        }

        internal void Row(string classification, string code, EnvSchemaPosition position)
        {
            if (Ledger.Count == 4096) throw new CompositionException(CompositionFailureCode.LimitExceeded);
            position = position with { DocumentOrdinal = DocumentOrdinal };
            Ledger.Add(new(new(Classification: classification, Code: code, Location: FormattableString.Invariant(
                $"{position.Line}:{position.Column}-{Math.Max(val1: position.Column + 1, val2: position.EndColumn)}"), DocumentOrdinal), position));
        }
    }

    internal sealed record Directive(string Name, Value? Argument, EnvSchemaPosition At);
    internal sealed record Item
    {
        internal required string Key { get; init; }
        internal required string? Literal { get; init; }
        internal required bool Quoted { get; init; }
        internal required bool Expression { get; init; }
        internal required Value? Formula { get; init; }
        internal required string? Description { get; init; }
        internal required EnvSchemaPosition At { get; init; }
        internal required List<Directive> Directives { get; init; }
    }
    internal sealed record Value(string Text, bool Quoted = false, char Form = '\0', List<Argument>? Members = null);
    internal sealed record Argument(string? Name, Value Value);
}
