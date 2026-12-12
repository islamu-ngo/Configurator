namespace Configurator.Core.Dotenv;

using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;

/// <summary>Converts one explicitly bound compound value, after or before dialect-level escaping.</summary>
internal static class DotenvCompoundValue
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    internal const int MaximumSeparatorBytes = 16;

    internal static bool IsEncoded(JsonElement projection) =>
        projection.TryGetProperty("encoding", out _);

    internal static bool IsSeparator(string? separator) =>
        separator is { Length: > 0 and <= MaximumSeparatorBytes }
        && !separator.Any(char.IsControl) && StrictUtf8.GetByteCount(separator) <= MaximumSeparatorBytes;

    internal static string Encode(JsonElement projection, DefinitionNode schema, JsonElement value,
        CompositionBudget budget, CancellationToken cancellationToken)
    {
        if (value.ValueKind != ExpectedKind(schema)) throw Invalid();
        if (projection.GetProperty("encoding").GetString() == "json")
        {
            ReadOnlySpan<byte> raw = JsonMarshal.GetRawUtf8Value(value);
            ScanJson(raw, value.ValueKind, budget, cancellationToken);
            return StrictUtf8.GetString(raw);
        }

        string separator = projection.GetProperty("separator").GetString()!;
        int separatorBytes = StrictUtf8.GetByteCount(separator);
        var joined = new StringBuilder();
        var tokens = new List<string>();
        int bytes = 0;
        if (value.GetArrayLength() is 0 or > CompositionLimits.DefaultSequenceEntries) throw Invalid();
        budget.Node(1);
        foreach (JsonElement item in value.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            budget.ParserEvent();
            budget.Node(2);
            string token = EncodeToken(item, schema, separator, budget);
            bytes += StrictUtf8.GetByteCount(token) + (tokens.Count == 0 ? 0 : separatorBytes);
            CheckLength(bytes);
            if (tokens.Count != 0) joined.Append(separator);
            joined.Append(token);
            tokens.Add(token);
        }
        string text = joined.ToString();
        VerifyTokenBoundaries(text: text, separator: separator, tokens, budget, cancellationToken);
        return text;
    }

    private static string EncodeToken(JsonElement item, DefinitionNode schema, string separator, CompositionBudget budget)
    {
        CheckLength(JsonMarshal.GetRawUtf8Value(item).Length, allowJsonEscapeExpansion: true);
        string token = item.ValueKind == JsonValueKind.String ? item.GetString()! : item.GetRawText();
        budget.Scalar(token);
        if (token.Length == 0 || token.Contains(separator, StringComparison.Ordinal) || HasControl(token)
            || !DefinitionImport.TryDotenvValue(schema.Items!, token, out JsonElement decoded)
            || !JsonElement.DeepEquals(element1: item, element2: decoded)) throw Invalid();
        return token;
    }

    private static void VerifyTokenBoundaries(string text, string separator, List<string> tokens,
        CompositionBudget budget, CancellationToken cancellationToken)
    {
        // A multi-character separator can also start inside a token and end at a join boundary.
        ReadOnlySpan<char> remaining = text.AsSpan();
        for (int index = 0; index < tokens.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            budget.ParserEvent();
            bool more = ReadToken(ref remaining, separator, out ReadOnlySpan<char> part);
            if (more != (index + 1 < tokens.Count) || !part.SequenceEqual(tokens[index]))
                throw Invalid();
        }
        if (!remaining.IsEmpty) throw Invalid();
    }

    internal static JsonElement Decode(JsonElement projection, DefinitionNode schema, string text,
        CompositionBudget budget, CancellationToken cancellationToken)
    {
        if (text.Length == 0) throw Invalid();
        CheckLength(text.Length);
        int bytes = StrictUtf8.GetByteCount(text);
        CheckLength(bytes);
        if (HasControl(text)) throw Invalid();
        if (projection.GetProperty("encoding").GetString() == "json")
        {
            using var buffer = new ZeroingByteBufferWriter(bytes);
            StrictUtf8.GetBytes(text.AsSpan(), buffer.GetSpan(bytes));
            buffer.Advance(bytes);
            ScanJson(buffer.WrittenSpan, ExpectedKind(schema), budget, cancellationToken);
            using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory,
                new JsonDocumentOptions { MaxDepth = CompositionLimits.DefaultNestingDepth, AllowDuplicateProperties = false });
            return document.RootElement.Clone();
        }

        string separator = projection.GetProperty("separator").GetString()!;
        ReadOnlySpan<char> remaining = text.AsSpan();
        var items = new List<JsonElement>();
        budget.Node(1);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            budget.ParserEvent();
            budget.Node(2);
            if (items.Count == CompositionLimits.DefaultSequenceEntries) throw Invalid();
            bool more = ReadToken(ref remaining, separator, out ReadOnlySpan<char> part);
            if (part.IsEmpty) throw Invalid();
            string token = part.ToString();
            budget.Scalar(token);
            if (!DefinitionImport.TryDotenvValue(schema.Items!, token, out JsonElement item)) throw Invalid();
            items.Add(item);
            if (!more) break;
        }
        return JsonSerializer.SerializeToElement(items, CoreJsonContext.Default.ListJsonElement);
    }

    private static void ScanJson(ReadOnlySpan<byte> raw, JsonValueKind expected, CompositionBudget budget,
        CancellationToken cancellationToken)
    {
        CheckLength(raw.Length);
        var reader = new Utf8JsonReader(raw, new JsonReaderOptions { MaxDepth = CompositionLimits.DefaultNestingDepth });
        if (!reader.Read() || reader.TokenType != (expected == JsonValueKind.Array
            ? JsonTokenType.StartArray : JsonTokenType.StartObject)) throw Invalid();
        var stack = new Stack<Container>();
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            budget.ParserEvent();
            switch (reader.TokenType)
            {
                case JsonTokenType.PropertyName:
                    ScanProperty(ref reader, stack.Peek(), budget);
                    break;
                case JsonTokenType.EndObject:
                case JsonTokenType.EndArray:
                    stack.Pop();
                    break;
                default:
                    ScanValue(ref reader, stack, budget);
                    break;
            }
        } while (reader.Read());
    }

    private static void ScanProperty(ref Utf8JsonReader reader, Container map, CompositionBudget budget)
    {
        if (map.Names!.Count == CompositionLimits.DefaultMappingEntries) throw Invalid();
        string name = reader.GetString()!;
        budget.Scalar(name);
        if (HasControl(name) || !map.Names.Add(name)) throw Invalid();
    }

    private static void ScanValue(ref Utf8JsonReader reader, Stack<Container> stack, CompositionBudget budget)
    {
        budget.Node(stack.Count + 1);
        if (stack.TryPeek(out Container? parent) && parent.Names is null
            && ++parent.Items > CompositionLimits.DefaultSequenceEntries) throw Invalid();
        if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
            stack.Push(new Container(reader.TokenType == JsonTokenType.StartObject));
        else if (reader.TokenType == JsonTokenType.String)
        {
            string value = reader.GetString()!;
            budget.Scalar(value);
            if (HasControl(value)) throw Invalid();
        }
        else budget.ScalarLength(reader.ValueSpan.Length);
    }

    // Returns whether the token was followed by a separator; a final empty token is significant.
    private static bool ReadToken(ref ReadOnlySpan<char> remaining, string separator, out ReadOnlySpan<char> token)
    {
        int offset = remaining.IndexOf(separator, StringComparison.Ordinal);
        token = offset < 0 ? remaining : remaining[..offset];
        remaining = offset < 0 ? default : remaining[(offset + separator.Length)..];
        return offset >= 0;
    }

    private static JsonValueKind ExpectedKind(DefinitionNode schema) =>
        schema.Type == DefinitionNodeType.Sequence ? JsonValueKind.Array : JsonValueKind.Object;

    private static void CheckLength(int count, bool allowJsonEscapeExpansion = false)
    {
        if (count > DotenvCodec.MaximumValueUtf8Bytes * (allowJsonEscapeExpansion ? 6 : 1) + (allowJsonEscapeExpansion ? 2 : 0))
            throw Invalid();
    }

    private static bool HasControl(string text) => text.Any(char.IsControl);
    private static DefinitionException Invalid() => new(DefinitionDiagnosticCodes.DotenvValue);

    private sealed class Container(bool map)
    {
        internal HashSet<string>? Names { get; } = map ? new(StringComparer.Ordinal) : null;
        internal int Items { get; set; }
    }
}
