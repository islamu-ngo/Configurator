namespace Configurator.Core.Definitions.Authoring;

using Configurator.Core.Composition;
using Configurator.Core.Dotenv;
using static EnvSchemaReader;

internal sealed class EnvSchemaSyntax(string text, Work work, CancellationToken cancellation)
{
    internal readonly record struct Assignment(string? Literal, bool Quoted, bool Expression, Value? Formula);
    internal int Offset => _i;
    internal int Column => _column;
    internal bool AtDivider => text.AsSpan(_i).StartsWith("---", StringComparison.Ordinal);
    private int _i, _line = 1, _column = 1, _scalars;
    internal char Peek => _i < text.Length ? text[_i] : '\0';
    internal EnvSchemaPosition Mark(int ordinal = 0) => new()
    {
        Line = _line,
        Column = _column,
        ItemOrdinal = ordinal,
        DocumentOrdinal = work.DocumentOrdinal
    };
    internal void Step()
    {
        char current = text[_i++];
        if (current == '\n') { _line++; _column = 1; }
        else if (!char.IsLowSurrogate(current)) _column++;
    }
    internal void HSpace() { while (Peek is ' ' or '\t') Step(); }
    internal bool Take(char c) { if (Peek != c) return false; Step(); return true; }
    internal void EndLine() { while (Peek is not ('\0' or '\r' or '\n')) Step(); }
    private static bool NameStart(char c) => char.IsAsciiLetter(c) || c == '_';
    private static bool NamePart(char c) => NameStart(c) || char.IsAsciiDigit(c);
    private void Event() => work.Budget.ParserEvent();
    internal string Slice(int start, int end)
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
    internal string Name()
    {
        int start = _i;
        if (NameStart(Peek)) { Step(); while (NamePart(Peek)) Step(); }
        return Slice(start: start, end: _i);
    }

    internal Assignment ReadAssignment(EnvSchemaPosition at)
    {
        if (Peek is '\'' or '"') return ReadQuotedAssignment(at);
        if (Peek is '#' or '\0' or '\r' or '\n') return default;
        Event();
        int start = _i;
        int end = ScanLiteral(out char quote);
        string literal = Slice(start: start, end: end);
        bool expression = Dynamic(literal) || literal.Contains('(', StringComparison.Ordinal) ||
            literal.StartsWith('$') && DotenvCodec.IsEnvironmentKey(literal[1..]);
        Value? formula = expression && quote == '\0'
            ? ReadFormula(start: start, end: end, column: at.Column) : null;
        if (quote != '\0') work.Refusal("env-schema-value", at);
        return new(literal, Quoted: false, Expression: expression, formula);
    }

    private Assignment ReadQuotedAssignment(EnvSchemaPosition at)
    {
        Event();
        char delimiter = Peek;
        string? literal = Quoted();
        if (literal is null) work.Refusal("env-schema-value", at);
        bool expression = literal is not null && delimiter == '"' && Dynamic(literal);
        HSpace();
        if (Peek is not ('#' or '\0' or '\r' or '\n')) work.Refusal("env-schema-value", at);
        return new(literal, Quoted: true, Expression: expression, null);
    }

    private int ScanLiteral(out char quote)
    {
        int end = _i;
        quote = '\0';
        while (!AtLiteralEnd(quote))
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
        return end;
    }

    private bool AtLiteralEnd(char quote) =>
        Peek is '\0' or '\n' or '\r' || (Peek == '#' && quote == '\0');

    private Value? ReadFormula(int start, int end, int column)
    {
        int saved = _i, savedColumn = _column;
        _i = start;
        _column = column;
        Value? formula = ReadValue(1, continuation: false);
        if (_i != end) formula = null;
        _i = saved;
        _column = savedColumn;
        return formula;
    }

    private static bool Dynamic(string value)
        => value.Contains('`', StringComparison.Ordinal) || value.Contains("$(", StringComparison.Ordinal) ||
            value.Contains("${", StringComparison.Ordinal);

    internal Value? ReadValue(int depth, bool continuation = true)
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

    internal Value? Group(char open, char close, string head, int depth, bool continuation = true)
    {
        Event();
        work.Budget.Node(depth);
        if (!Take(open)) return null;
        GroupSpace(continuation);
        List<Argument> members = [];
        if (Take(close)) return new(head, Form: open, Members: members);
        while (Peek != '\0')
        {
            if (members.Count == CompositionLimits.DefaultSequenceEntries)
                throw new CompositionException(CompositionFailureCode.LimitExceeded);
            if (ReadArgument(depth, continuation) is not { } member) return null;
            members.Add(member);
            if (Take(close)) return new(head, Form: open, Members: members);
            if (!Take(',')) return null;
            Event();
            GroupSpace(continuation);
        }
        return null;
    }

    private Argument? ReadArgument(int depth, bool continuation)
    {
        Value? first = ReadValue(depth + 1, continuation);
        if (first is null) return null;
        GroupSpace(continuation);
        if (!(Take('=') || Take(':'))) return new(null, first);
        if (first.Form != '\0') return null;
        GroupSpace(continuation);
        if (ReadValue(depth + 1, continuation) is not { } rhs) return null;
        GroupSpace(continuation);
        return new(first.Text, rhs);
    }

    private void GroupSpace(bool continuation)
    {
        HSpace();
        if (!continuation) return;
        while (Peek is '\r' or '\n' && HasContinuation())
        {
            Take('\r');
            Take('\n');
            HSpace();
            Take('#');
            HSpace();
            cancellation.ThrowIfCancellationRequested();
        }
    }

    private bool HasContinuation()
    {
        int next = _i + (Peek == '\r' ? 2 : 1);
        while (next < text.Length && text[next] is ' ' or '\t') next++;
        if (next >= text.Length || text[next++] != '#') return false;
        while (next < text.Length && text[next] is ' ' or '\t') next++;
        return next < text.Length && text[next] is not ('@' or '#');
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
