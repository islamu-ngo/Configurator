namespace Configurator.Core.Definitions.Authoring;

using Configurator.Core.Composition;
using Configurator.Core.Dotenv;
using static EnvSchemaReader;

/// <summary>Attaches file policies, descriptions and directives to scanned declarations in source order.</summary>
internal sealed class EnvSchemaScanner(string text, Work work, CancellationToken cancellation)
{
    private readonly EnvSchemaSyntax _syntax = new(text, work, cancellation);
    private int _ordinal;
    private bool _divider;
    private List<Directive> _pending = [];
    private string? _description;
    private readonly HashSet<string> _keys = new(StringComparer.Ordinal);
    internal List<Directive> Root { get; } = [];
    internal List<Item> Items { get; } = [];

    private void Error(string code, EnvSchemaPosition at) => work.Refusal(code, at);
    private void Event() => work.Budget.ParserEvent();
    internal void Read()
    {
        while (_syntax.Peek != '\0')
        {
            cancellation.ThrowIfCancellationRequested();
            _syntax.HSpace();
            if (_syntax.Peek is '\r' or '\n') BreakAttachment();
            else if (_syntax.Peek == '#') Comment();
            else if (_syntax.Peek != '\0') Declaration();
            _syntax.EndLine();
            _syntax.Take('\r');
            _syntax.Take('\n');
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
        _syntax.Step();
        _syntax.HSpace();
        int start = _syntax.Offset;
        if (_syntax.AtDivider)
        {
            _syntax.Step(); _syntax.Step(); _syntax.Step(); _syntax.HSpace();
            if (_syntax.Peek is '\0' or '\r' or '\n')
            {
                if (_divider || _ordinal != 0) Error("env-schema-attachment", _syntax.Mark());
                BreakAttachment();
                _divider = true;
                return;
            }
        }
        while (_syntax.Take('#')) _syntax.HSpace();
        if (_syntax.Peek == '@')
            Attach(ReadDirectives());
        else
        {
            _syntax.EndLine();
            _description = _syntax.Slice(start: start, end: _syntax.Offset).Trim();
        }
    }

    private void Attach(List<Directive> directives)
    {
        foreach (Directive d in directives)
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

    private void Declaration()
    {
        Event();
        if (++_ordinal > CompositionLimits.DefaultMappingEntries)
            throw new CompositionException(CompositionFailureCode.LimitExceeded);
        EnvSchemaPosition at = _syntax.Mark(_ordinal);
        string key = _syntax.Name();
        at = at with { EndColumn = _syntax.Column };
        _syntax.HSpace();
        if (key.Length == 0 || !_syntax.Take('=') || key.Length > DotenvCodec.MaximumKeyCharacters)
        {
            Error("env-schema-key", at);
            BreakAttachment();
            return;
        }
        if (Root.Count != 0 && !_divider) Error("env-schema-divider", at);
        if (!_keys.Add(key)) Error("env-schema-duplicate", at);
        _syntax.HSpace();
        var (literal, quoted, expression, formula) = _syntax.ReadAssignment(_syntax.Mark(_ordinal));
        ReadTrailingComment();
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

    private void ReadTrailingComment()
    {
        if (_syntax.Take('#'))
        {
            Event();
            _syntax.HSpace();
            while (_syntax.Take('#')) _syntax.HSpace();
            if (_syntax.Peek == '@') _pending.AddRange(ReadDirectives());
            else if (_description is null)
            {
                int start = _syntax.Offset;
                _syntax.EndLine();
                _description = _syntax.Slice(start: start, end: _syntax.Offset).Trim();
            }
        }
    }

    private List<Directive> ReadDirectives()
    {
        List<Directive> result = [];
        while (_syntax.Peek == '@')
        {
            Event();
            EnvSchemaPosition at = _syntax.Mark();
            _syntax.Step();
            string name = _syntax.Name();
            at = at with { EndColumn = _syntax.Column };
            int endName = _syntax.Offset;
            _syntax.HSpace();
            if (!TryReadArgument(name, endName, out Value? value))
            {
                Error("env-schema-syntax", at with { ItemOrdinal = _ordinal + 1 });
                break;
            }
            if (result.Count == 100) throw new CompositionException(CompositionFailureCode.LimitExceeded);
            result.Add(new(name, value, at));
            _syntax.HSpace();
            // A new comment prefix starts a new directive segment only
            // if its first non-prefix, non-space character is '@'.
            bool comment = false;
            while (_syntax.Take('#'))
            {
                comment = true;
                Event();
                _syntax.HSpace();
            }
            if (comment && _syntax.Peek != '@')
            {
                _syntax.EndLine();
                break;
            }
        }
        if (_syntax.Peek is not ('\0' or '\r' or '\n' or '#') && result.Count > 0)
            Error("env-schema-syntax", _syntax.Mark());
        return result;
    }

    private bool TryReadArgument(string name, int endName, out Value? value)
    {
        value = null;
        bool malformed = name.Length == 0;
        if (_syntax.Take('='))
        {
            _syntax.HSpace();
            value = _syntax.ReadValue(1);
            malformed |= value is null;
        }
        else if (_syntax.Peek == '(')
        {
            value = _syntax.Group(open: '(', close: ')', name, 1);
            malformed |= value is null;
        }
        if (_syntax.Peek is not (' ' or '\t' or '\0' or '\r' or '\n' or '#') &&
            (value is not null || _syntax.Offset == endName || _syntax.Peek != '@')) malformed = true;
        return !malformed;
    }
}
