namespace Configurator.Core.Dotenv;

using Configurator.Core.Environment;
using static DotenvCodec;

internal sealed class DotenvParser(DotenvPurpose purpose, EnvironmentDestinationDialect? dialect)
{
    private readonly List<EnvironmentDiagnostic> _diagnostics = [];
    private readonly List<DotenvEntry> _entries = [];
    private readonly List<DotenvSourceLocation> _locations = [];
    private readonly HashSet<string> _exactKeys = new(StringComparer.Ordinal);
    private readonly HashSet<string> _foldedKeys = new(StringComparer.OrdinalIgnoreCase);
    private bool _truncated;

    internal DotenvParseResult Parse(string text, CancellationToken cancellationToken)
    {
        int start = 0;
        int lineNumber = 1;
        while (start <= text.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int newline = text.IndexOf('\n', start);
            int end = newline < 0 ? text.Length : newline;
            ReadLine(text.AsSpan(start: start, length: end - start), lineNumber, text, newline);
            LimitDiagnostics();
            if (newline < 0) break;
            start = newline + 1;
            lineNumber++;
        }
        if (_entries.Count > MaximumEntryCount)
            Add(_diagnostics, code: "dotenv-count-exceeded", path: "$.document");
        LimitDiagnostics();
        return _diagnostics.Count == 0
            ? new DotenvParseResult(new DotenvDocument(_entries), [], _locations)
            : new DotenvParseResult(null, Ordered(_diagnostics), diagnosticsTruncated: _truncated);
    }

    private void LimitDiagnostics()
    {
        if (purpose != DotenvPurpose.EditableValues || _diagnostics.Count <= MaximumEditableDiagnostics) return;
        _diagnostics.RemoveRange(index: MaximumEditableDiagnostics, count: _diagnostics.Count - MaximumEditableDiagnostics);
        _truncated = true;
    }

    private void ReadLine(ReadOnlySpan<char> line, int lineNumber, string text, int newline)
    {
        int sourceLineBytes = ByteCount(line);
        if (purpose == DotenvPurpose.EditableValues && newline >= 0 && line.EndsWith("\r", StringComparison.Ordinal))
            line = line[..^1];
        string path = $"$.lines[{lineNumber}]";
        if (line.IndexOf('\r') >= 0)
            Add(_diagnostics, code: "dotenv-carriage-return-forbidden", path: path);
        else if (HasControl(line))
            Add(_diagnostics, code: "dotenv-control-character", path: path);
        else if (sourceLineBytes > MaximumLineUtf8Bytes)
            Add(_diagnostics, code: "dotenv-line-too-large", path: path);
        else if (!line.IsEmpty && line[0] != '#')
        {
            int equals = line.IndexOf('=');
            if (QuoteContinues(line, equals, text, newline))
                Add(_diagnostics, code: "dotenv-multiline-forbidden", path: path);
            else
                ParseAssignment(line, path, equals: equals, lineNumber: lineNumber);
        }
    }

    private bool QuoteContinues(ReadOnlySpan<char> line, int equals, string text, int newline) =>
        dialect != EnvironmentDestinationDialect.DockerRun && newline >= 0 && equals >= 0
        && line[(equals + 1)..].StartsWith("\"", StringComparison.Ordinal)
        && !line[(equals + 2)..].Contains('"') && text.AsSpan(newline + 1).IndexOf('"') >= 0;

    private void ParseAssignment(ReadOnlySpan<char> line, string path, int equals, int lineNumber)
    {
        if (line.StartsWith("export ", StringComparison.Ordinal))
        {
            Add(_diagnostics, code: "dotenv-export-forbidden", path: path);
            return;
        }
        if (char.IsWhiteSpace(line[0]))
        {
            Add(_diagnostics, code: "dotenv-whitespace-forbidden", path: path);
            return;
        }
        if (equals < 0)
        {
            Add(_diagnostics, code: "dotenv-equals-missing", path: path);
            return;
        }
        string key = line[..equals].ToString();
        if (key.Length > 0 && char.IsWhiteSpace(key[^1]))
            Add(_diagnostics, code: "dotenv-whitespace-forbidden", path: path, key: key);
        bool validKey = RegisterKey(key: key, path: path, exactKeys: _exactKeys, foldedKeys: _foldedKeys, _diagnostics, dialect);
        if (!ReadValue(line[(equals + 1)..], path, out string value)) return;
        if (ByteCount(value) > MaximumValueUtf8Bytes)
        {
            Add(_diagnostics, code: "dotenv-value-too-large", path: path, key: key);
            return;
        }
        if (validKey)
        {
            AddEntry(key: key, value: value);
            _locations.Add(new(Line: lineNumber, Column: equals + 2));
        }
    }

    private bool ReadValue(ReadOnlySpan<char> source, string path, out string value)
    {
        if (dialect == EnvironmentDestinationDialect.DockerRun)
        {
            value = source.ToString();
            return true;
        }
        if (dialect != EnvironmentDestinationDialect.Compose)
            return DotenvLiteralParser.TryParseValue(source, path, _diagnostics, out value);
        if (DotenvLiteralParser.TryParseComposeValue(source, out value)) return true;
        Add(_diagnostics, code: "dotenv-literal-syntax", path: path);
        return false;
    }

    private void AddEntry(string key, string value)
    {
        bool placeholder = value.Length == 0 && purpose == DotenvPurpose.TemplatePlaceholders;
        _entries.Add(new DotenvEntry(key: key, value: placeholder ? null : value,
            placeholder ? DotenvEntryKind.EmptyPlaceholder : DotenvEntryKind.LocalHumanValue,
            isSecret: false, DotenvProvenance.UserInput));
    }
}
