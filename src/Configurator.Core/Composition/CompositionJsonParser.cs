namespace Configurator.Core.Composition;

using System.Text;
using System.Text.Json;

/// <summary>Reads one document while retaining the original bytes for value-free error coordinates.</summary>
internal ref struct CompositionJsonParser
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private readonly ReadOnlySpan<byte> _original;
    private readonly int _bomBytes;
    private readonly CompositionLimits _limits;
    private readonly CompositionBudget _budget;
    private readonly CompositionKeyPolicy _keyPolicy;
    private readonly CancellationToken _cancellationToken;
    private readonly CompositionSourceText _source;
    private Utf8JsonReader _reader;

    internal CompositionJsonParser(ReadOnlySpan<byte> original, int bomBytes, CompositionLimits limits,
        CompositionBudget? sharedBudget, CompositionKeyPolicy keyPolicy, CancellationToken cancellationToken)
    {
        _original = original;
        _bomBytes = bomBytes;
        _limits = limits;
        _keyPolicy = keyPolicy;
        _cancellationToken = cancellationToken;
        ReadOnlySpan<byte> content = original[bomBytes..];
        _ = StrictUtf8.GetCharCount(content);
        _reader = new Utf8JsonReader(content, new JsonReaderOptions
        {
            AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow,
            MaxDepth = limits.NestingDepth
        });
        _budget = sharedBudget ?? new CompositionBudget(limits);
        _source = new CompositionSourceText(StrictUtf8.GetString(content));
    }

    internal CompositionMap ReadDocument(ref long lastContentOffset)
    {
        if (!_reader.Read()) throw Error(CompositionFailureCode.InvalidDocument, _original.Length - _bomBytes);
        long rootStart = _reader.TokenStartIndex;
        lastContentOffset = rootStart;
        CompositionNode root = ReadNode(1);
        lastContentOffset = _reader.BytesConsumed;
        if (_reader.Read()) throw Error(CompositionFailureCode.InvalidDocument, _reader.TokenStartIndex);
        return root as CompositionMap ?? throw Error(CompositionFailureCode.InvalidDocument, rootStart);
    }

    private CompositionNode ReadNode(int depth)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        _budget.Node(depth);
        int start = _source.CharacterOffset(_original[_bomBytes..], checked((int)_reader.TokenStartIndex));
        CompositionNode result = _reader.TokenType switch
        {
            JsonTokenType.StartObject => ReadObject(depth),
            JsonTokenType.StartArray => ReadArray(depth),
            JsonTokenType.String => ReadScalar(CompositionScalarKind.String, _reader.GetString()!),
            JsonTokenType.Number => ReadScalar(CompositionScalarKind.JsonNumber, StrictUtf8.GetString(_reader.ValueSpan)),
            JsonTokenType.True => ReadScalar(CompositionScalarKind.Boolean, "true"),
            JsonTokenType.False => ReadScalar(CompositionScalarKind.Boolean, "false"),
            JsonTokenType.Null => new CompositionScalar(CompositionScalarKind.Null, null),
            _ => throw Error(CompositionFailureCode.InvalidDocument, _reader.TokenStartIndex)
        };
        int end = _source.CharacterOffset(_original[_bomBytes..], checked((int)_reader.BytesConsumed));
        return result with { SourceSpan = _source.Span(start: start, end: end) };
    }

    private CompositionMap ReadObject(int depth)
    {
        var entries = new SortedDictionary<string, CompositionNode>(StringComparer.Ordinal);
        var identities = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int count = 0;
        while (_reader.Read() && _reader.TokenType != JsonTokenType.EndObject)
        {
            long keyOffset = _reader.TokenStartIndex;
            if (_reader.TokenType != JsonTokenType.PropertyName)
                throw Error(CompositionFailureCode.InvalidDocument, keyOffset);
            if (checked(++count) > _limits.MappingEntries)
                throw Error(CompositionFailureCode.LimitExceeded, keyOffset);
            string name = _reader.GetString()!;
            if (_keyPolicy == CompositionKeyPolicy.Exact) _budget.Scalar(name);
            if (!_reader.Read()) throw Error(CompositionFailureCode.InvalidDocument, _reader.BytesConsumed);
            CompositionNode child = ReadNode(checked(depth + 1));
            AddKey(entries, identities, name, child, keyOffset);
        }
        if (_reader.TokenType != JsonTokenType.EndObject)
            throw Error(CompositionFailureCode.InvalidDocument, _reader.BytesConsumed);
        return new CompositionMap(entries);
    }

    private CompositionSequence ReadArray(int depth)
    {
        var entries = new List<CompositionNode>();
        while (_reader.Read() && _reader.TokenType != JsonTokenType.EndArray)
        {
            if (checked(entries.Count + 1) > _limits.SequenceEntries)
                throw Error(CompositionFailureCode.LimitExceeded, _reader.TokenStartIndex);
            entries.Add(ReadNode(checked(depth + 1)));
        }
        if (_reader.TokenType != JsonTokenType.EndArray)
            throw Error(CompositionFailureCode.InvalidDocument, _reader.BytesConsumed);
        return new CompositionSequence(entries.AsReadOnly());
    }

    private readonly CompositionScalar ReadScalar(CompositionScalarKind kind, string value)
    {
        _budget.Scalar(value);
        if (kind == CompositionScalarKind.String && _keyPolicy == CompositionKeyPolicy.Exact)
            ValidateExactText(value, _reader.TokenStartIndex);
        return new CompositionScalar(kind, value);
    }

    private readonly void AddKey(SortedDictionary<string, CompositionNode> entries, Dictionary<string, string> identities,
        string key, CompositionNode value, long offset)
    {
        if (_keyPolicy != CompositionKeyPolicy.Exact && string.IsNullOrEmpty(key))
            throw Error(CompositionFailureCode.InvalidKey, offset);
        if (entries.ContainsKey(key)) throw Error(CompositionFailureCode.DuplicateKey, offset);
        if (_keyPolicy == CompositionKeyPolicy.Exact)
        {
            ValidateExactText(key, offset);
        }
        else
        {
            string normalized = key.Normalize(NormalizationForm.FormC);
            if (!identities.TryAdd(key: normalized, value: key))
                throw Error(CompositionFailureCode.KeyCollision, offset);
        }
        entries.Add(key, value);
    }

    private readonly void ValidateExactText(string text, long offset)
    {
        try { _ = StrictUtf8.GetByteCount(text); }
        catch (EncoderFallbackException) { throw Error(CompositionFailureCode.InvalidScalar, offset); }
    }

    private readonly CompositionException Error(CompositionFailureCode code, long offset) =>
        new(code, CompositionSourceLocation.FromUtf8ByteOffset(_original, _bomBytes, offset, standaloneCrBreaksLine: false));
}
