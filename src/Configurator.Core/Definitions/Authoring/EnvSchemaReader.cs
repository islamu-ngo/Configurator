namespace Configurator.Core.Definitions.Authoring;

using System.Buffers;
using System.Globalization;
using System.Text;
using Configurator.Core.Composition;
using Configurator.Core.Dotenv;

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
            try { return ImportOwned(bytes); }
            finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (CompositionException) { return Refused("env-schema-limit", new(Line: 1, Column: 1, DocumentOrdinal: options.DocumentOrdinal)); }

        EnvSchemaImportResult ImportOwned(ReadOnlySpan<byte> bytes)
        {
            int line = 1, column = 1, offset = 0;
            ReadOnlySpan<byte> remaining = bytes;
            while (!remaining.IsEmpty)
            {
                if ((offset & 1023) < 4) cancellationToken.ThrowIfCancellationRequested();
                if (Rune.DecodeFromUtf8(remaining, out Rune rune, out int consumed) != OperationStatus.Done)
                    return Refused("env-schema-utf8", new(Line: line, Column: column, DocumentOrdinal: options.DocumentOrdinal));
                if (rune.Value == '\r' && (remaining.Length < 2 || remaining[1] != '\n')
                    || Rune.GetUnicodeCategory(rune) == UnicodeCategory.Control && rune.Value is not ('\t' or '\r' or '\n')
                    || rune.Value == 0xfeff)
                    work.Refusal("env-schema-character", new(Line: line, Column: column));
                if (rune.Value == '\n') { line++; column = 1; }
                else column++;
                remaining = remaining[consumed..];
                offset += consumed;
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (work.Errors.Count != 0) return work.Finish(null);
            var scanner = new Scanner(Encoding.UTF8.GetString(bytes), work, cancellationToken);
            scanner.Read();
            return EnvSchemaLowering.Lower(scanner.Root, scanner.Items, options, work, project, cancellationToken);
        }
    }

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

    private sealed class Scanner(string text, Work work, CancellationToken cancellation)
    {
        private int _i, _line = 1, _column = 1, _ordinal, _scalars;
        private bool _divider;
        private List<Directive> _pending = [];
        private string? _description;
        private readonly HashSet<string> _keys = new(StringComparer.Ordinal);
        internal List<Directive> Root { get; } = [];
        internal List<Item> Items { get; } = [];

        private char Peek => _i < text.Length ? text[_i] : '\0';
        private EnvSchemaPosition Mark(int ordinal = 0) => new(Line: _line, Column: _column, ItemOrdinal: ordinal, DocumentOrdinal: work.DocumentOrdinal);
        private void Step()
        {
            char current = text[_i++];
            if (current == '\n') { _line++; _column = 1; }
            else if (!char.IsLowSurrogate(current)) _column++;
        }
        private void HSpace() { while (Peek is ' ' or '\t') Step(); }
        private void Space() { while (Peek is ' ' or '\t' or '\r' or '\n') Step(); }
        private bool Take(char c) { if (Peek != c) return false; Step(); return true; }
        private void EndLine() { while (Peek is not ('\0' or '\r' or '\n')) Step(); }
        private static bool NameStart(char c) => char.IsAsciiLetter(c) || c == '_';
        private static bool NamePart(char c) => NameStart(c) || char.IsAsciiDigit(c);
        private void Error(string code, EnvSchemaPosition at) => work.Refusal(code, at);
        private void Event() => work.Budget.ParserEvent();
        private string Slice(int start, int end)
        {
            int length = end - start;
            if (length > CompositionLimits.DefaultScalarCharacters ||
                length > CompositionLimits.DefaultAggregateScalarCharacters - _scalars)
                throw new CompositionException(CompositionFailureCode.LimitExceeded);
            _scalars += length;
            string value = text[start..end];
            work.Budget.Scalar(value);
            return value;
        }
        private string Name()
        {
            int start = _i;
            if (NameStart(Peek)) { Step(); while (NamePart(Peek)) Step(); }
            return Slice(start: start, end: _i);
        }

        internal void Read()
        {
            while (Peek != '\0')
            {
                cancellation.ThrowIfCancellationRequested();
                HSpace();
                if (Peek is '\r' or '\n') BreakAttachment();
                else if (Peek == '#') Comment();
                else if (Peek != '\0') Declaration();
                EndLine();
                Take('\r');
                Take('\n');
            }
            BreakAttachment();
        }

        private void BreakAttachment()
        {
            foreach (Directive directive in _pending)
                Error(directive.Name == "import" ? "env-schema-import" : "env-schema-attachment", directive.At);
            _pending.Clear();
            _description = null;
        }

        private void Comment()
        {
            Event();
            Step();
            HSpace();
            int start = _i;
            if (text.AsSpan(_i).StartsWith("---", StringComparison.Ordinal))
            {
                Step(); Step(); Step(); HSpace();
                if (Peek is '\0' or '\r' or '\n')
                {
                    if (_divider || _ordinal != 0) Error("env-schema-attachment", Mark());
                    BreakAttachment();
                    _divider = true;
                    return;
                }
            }
            while (Take('#')) HSpace();
            if (Peek == '@')
            {
                List<Directive> found = ReadDirectives();
                foreach (Directive d in found)
                {
                    if (d.Name is "defaultRequired" or "defaultSensitive" or "currentEnv" && !_divider && _ordinal == 0)
                    {
                        if (_pending.Count != 0) Error("env-schema-attachment", d.At);
                        Root.Add(d);
                    }
                    else
                    {
                        if (_pending.Count == 100) throw new CompositionException(CompositionFailureCode.LimitExceeded);
                        _pending.Add(d);
                    }
                }
            }
            else
            {
                EndLine();
                _description = Slice(start: start, end: _i).Trim();
            }
        }

        private void Declaration()
        {
            Event();
            if (++_ordinal > CompositionLimits.DefaultMappingEntries)
                throw new CompositionException(CompositionFailureCode.LimitExceeded);
            EnvSchemaPosition at = Mark(_ordinal);
            string key = Name();
            at = at with { EndColumn = _column };
            HSpace();
            if (key.Length == 0 || !Take('=') || key.Length > DotenvCodec.MaximumKeyCharacters)
            {
                Error("env-schema-key", at);
                BreakAttachment();
                return;
            }
            if (Root.Count != 0 && !_divider) Error("env-schema-divider", at);
            if (!_keys.Add(key)) Error("env-schema-duplicate", at);
            HSpace();
            string? literal = null;
            bool quoted = false, expression = false;
            Value? formula = null;
            EnvSchemaPosition valueAt = Mark(_ordinal);
            if (Peek is '\'' or '"')
            {
                Event();
                quoted = true;
                char delimiter = Peek;
                literal = Quoted();
                if (literal is null) Error("env-schema-value", valueAt);
                else if (delimiter == '"' && Dynamic(literal)) expression = true;
                HSpace();
                if (Peek is not ('#' or '\0' or '\r' or '\n')) Error("env-schema-value", valueAt);
            }
            else if (Peek is not ('#' or '\0' or '\r' or '\n'))
            {
                Event();
                int start = _i, end = _i;
                char quote = '\0';
                while (Peek is not ('\0' or '\n' or '\r') && (Peek != '#' || quote != '\0'))
                {
                    if (Peek is '\'' or '"')
                    {
                        if (quote == '\0') quote = Peek;
                        else if (quote == Peek) quote = '\0';
                    }
                    if (Peek == '\\' && quote != '\0')
                    {
                        Step();
                        if (Peek is '\0' or '\n' or '\r') break;
                    }
                    if (Peek is not (' ' or '\t')) end = _i + 1;
                    Step();
                }
                literal = Slice(start: start, end: end);
                expression = Dynamic(literal) || literal.Contains('(', StringComparison.Ordinal) ||
                    literal.StartsWith('$') && DotenvCodec.IsEnvironmentKey(literal[1..]);
                if (expression && quote == '\0')
                {
                    int saved = _i, column = _column;
                    _i = start;
                    _column = valueAt.Column;
                    formula = ReadValue(1, continuation: false);
                    if (_i != end) formula = null;
                    _i = saved;
                    _column = column;
                }
                if (quote != '\0') Error("env-schema-value", valueAt);
            }
            if (Take('#'))
            {
                Event();
                HSpace();
                while (Take('#')) HSpace();
                if (Peek == '@') _pending.AddRange(ReadDirectives());
                else if (_description is null)
                {
                    int start = _i;
                    EndLine();
                    _description = Slice(start: start, end: _i).Trim();
                }
            }
            for (int j = 0; j < _pending.Count; j++)
                _pending[j] = _pending[j] with { At = _pending[j].At with { ItemOrdinal = _ordinal } };
            work.Budget.Node(1);
            Items.Add(new()
            {
                Key = key,
                Literal = literal,
                Quoted = quoted,
                Expression = expression,
                Formula = formula,
                Description = _description,
                At = at,
                Directives = _pending
            });
            _description = null;
            _pending = [];
        }

        private static bool Dynamic(string value)
            => value.Contains('`', StringComparison.Ordinal) || value.Contains("$(", StringComparison.Ordinal) ||
                value.Contains("${", StringComparison.Ordinal);

        private List<Directive> ReadDirectives()
        {
            List<Directive> result = [];
            while (Peek == '@')
            {
                Event();
                EnvSchemaPosition at = Mark();
                Step();
                string name = Name();
                at = at with { EndColumn = _column };
                int endName = _i;
                HSpace();
                Value? value = null;
                bool malformed = name.Length == 0;
                if (Take('='))
                {
                    HSpace();
                    value = ReadValue(1);
                    malformed |= value is null;
                }
                else if (Peek == '(')
                {
                    value = Group(open: '(', close: ')', name, 1);
                    malformed |= value is null;
                }
                if (Peek is not (' ' or '\t' or '\0' or '\r' or '\n' or '#') &&
                    (value is not null || _i == endName || Peek != '@')) malformed = true;
                if (malformed)
                {
                    Error("env-schema-syntax", at with { ItemOrdinal = _ordinal + 1 });
                    break;
                }
                if (result.Count == 100) throw new CompositionException(CompositionFailureCode.LimitExceeded);
                result.Add(new(name, value, at));
                HSpace();
                // A new comment prefix starts a new directive segment only
                // if its first non-prefix, non-space character is '@'.
                bool comment = false;
                while (Take('#'))
                {
                    comment = true;
                    Event();
                    HSpace();
                }
                if (comment && Peek != '@')
                {
                    EndLine();
                    break;
                }
            }
            if (Peek is not ('\0' or '\r' or '\n' or '#') && result.Count > 0)
                Error("env-schema-syntax", Mark());
            return result;
        }

        private Value? ReadValue(int depth, bool continuation = true)
        {
            Event();
            work.Budget.Node(depth);
            if (Peek is '\'' or '"') return Quoted() is { } word ? new(word, Quoted: true) : null;
            if (Peek == '[') return Group(open: '[', close: ']', "", depth, continuation);
            if (Peek == '{') return Group(open: '{', close: '}', "", depth, continuation);
            int start = _i;
            while (Peek is not ('\0' or ' ' or '\t' or '\r' or '\n' or ',' or ')' or ']' or '}' or '(' or '=' or ':' or '#' or '@' or '[' or '{' or '"' or '\''))
                Step();
            if (_i == start) return null;
            string atom = Slice(start: start, end: _i);
            return Peek == '(' ? Group(open: '(', close: ')', atom, depth, continuation) : new(atom);
        }

        private Value? Group(char open, char close, string head, int depth, bool continuation = true)
        {
            Event();
            work.Budget.Node(depth);
            if (!Take(open)) return null;
            GroupSpace();
            List<Argument> members = [];
            if (Take(close)) return new(head, Form: open, Members: members);
            while (Peek != '\0')
            {
                if (members.Count == CompositionLimits.DefaultSequenceEntries)
                    throw new CompositionException(CompositionFailureCode.LimitExceeded);
                Value? first = ReadValue(depth + 1, continuation);
                if (first is null) return null;
                GroupSpace();
                if (Take('=') || Take(':'))
                {
                    if (first.Form != '\0') return null;
                    GroupSpace();
                    if (ReadValue(depth + 1, continuation) is not { } rhs) return null;
                    GroupSpace();
                    members.Add(new(first.Text, rhs));
                }
                else members.Add(new(null, first));
                if (Take(close)) return new(head, Form: open, Members: members);
                if (!Take(',')) return null;
                Event();
                GroupSpace();
            }
            return null;

            void GroupSpace()
            {
                HSpace();
                if (!continuation) return;
                while (Peek is '\r' or '\n')
                {
                    int next = _i + (Peek == '\r' ? 2 : 1);
                    while (next < text.Length && text[next] is ' ' or '\t') next++;
                    if (next >= text.Length || text[next++] != '#') return;
                    while (next < text.Length && text[next] is ' ' or '\t') next++;
                    if (next >= text.Length || text[next] is '@' or '#') return;
                    Take('\r');
                    Take('\n');
                    HSpace();
                    Take('#');
                    HSpace();
                    cancellation.ThrowIfCancellationRequested();
                }
            }
        }

        private string? Quoted()
        {
            char quote = Peek;
            Step();
            int start = _i;
            bool encoded = false;
            while (Peek is not ('\0' or '\n' or '\r') && Peek != quote)
            {
                if (Peek == '\\' && quote == '"')
                {
                    encoded = true;
                    Step();
                    if (Peek is '\0' or '\n' or '\r') return null;
                }
                Step();
            }
            if (Peek != quote) return null;
            string raw = Slice(start: start, end: _i);
            Step();
            if (!encoded) return raw;
            try
            {
                string? value = System.Text.Json.JsonSerializer.Deserialize<string>("\"" + raw + "\"");
                return value?.IndexOfAny(['\r', '\n', '\0']) >= 0 ? null : value;
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
            {
                // Containment reason: Signal an invalid quoted scalar to the reader instead of returning partial text or decoder details.
                return null;
            }
        }
    }
}
