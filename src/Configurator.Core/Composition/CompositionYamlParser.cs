namespace Configurator.Core.Composition;

using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

internal static partial class CompositionYamlParser
{
    [GeneratedRegex("^-?(0|[1-9][0-9]*)(\\.[0-9]+)?([eE][+-]?[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex JsonNumberPattern();
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    internal static CompositionMap Parse(
        ReadOnlyMemory<byte> bytes, CompositionLimits limits, CancellationToken cancellationToken,
        CompositionBudget? sharedBudget = null, CompositionKeyPolicy keyPolicy = CompositionKeyPolicy.CollisionSafe)
    {
        if (bytes.IsEmpty)
            throw new CompositionException(CompositionFailureCode.InvalidDocument, new CompositionSourceLocation(line: 1, column: 1, 0));
        if (bytes.Length > limits.AggregateSourceBytes)
            throw new CompositionException(CompositionFailureCode.LimitExceeded);

        ReadOnlySpan<byte> originalBytes = bytes.Span;
        int bomBytes = CompositionSourceLocation.Utf8BomLength(originalBytes);
        ReadOnlySpan<byte> contentSpan = bomBytes > 0 ? originalBytes[bomBytes..] : originalBytes;

        string text;
        try
        {
            text = StrictUtf8.GetString(contentSpan);
        }
        catch (DecoderFallbackException)
        {
            throw new CompositionException(
                CompositionFailureCode.InvalidDocument,
                CompositionSourceLocation.FromInvalidUtf8(originalBytes, bomBytes, standaloneCrBreaksLine: true));
        }

        try
        {
            int directiveIndex = FindDirectiveLineIndex(text);
            if (directiveIndex >= 0)
                throw new CompositionException(
                    CompositionFailureCode.UnsupportedYamlGrammar,
                    CompositionSourceLocation.FromTextCharIndex(text, bomBytes, directiveIndex));

            var budget = sharedBudget ?? new CompositionBudget(limits);
            var reader = new EventReader(new Parser(new StringReader(text)), budget, text, bomBytes, cancellationToken);
            return reader.ReadDocument(limits, keyPolicy);
        }
        catch (CompositionException) { throw; }
        catch (YamlException exception)
        {
            throw new CompositionException(
                CompositionFailureCode.InvalidDocument,
                CompositionSourceLocation.FromTextCharIndex(text, bomBytes, exception.Start.Index));
        }
    }

    private static int FindDirectiveLineIndex(string text)
    {
        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] == '%' && (index == 0 || text[index - 1] is '\n' or '\r'))
                return index;
        }
        return -1;
    }

    private static bool HasOnlyStandardTagDirectives(DocumentStart document)
    {
        if (document.Tags is null || document.Tags.Count != 2)
            return false;
        return document.Tags.Any(static tag => tag.Handle == "!" && tag.Prefix == "!")
            && document.Tags.Any(static tag => tag.Handle == "!!" && tag.Prefix == "tag:yaml.org,2002:");
    }

    private static void RejectNodeAuthority(NodeEvent node, string text, int bomBytes)
    {
        if (!node.Anchor.IsEmpty || !node.Tag.IsEmpty)
            throw new CompositionException(
                CompositionFailureCode.UnsupportedYamlGrammar,
                CompositionSourceLocation.FromTextCharIndex(text, bomBytes, node.Start.Index));
    }

    private static CompositionScalar ConvertScalar(Scalar scalar, CompositionBudget budget, string text, int bomBytes)
    {
        string value = scalar.Value;
        budget.Scalar(value);
        if (scalar.Style != ScalarStyle.Plain)
            return new CompositionScalar(CompositionScalarKind.String, value);

        if (value.Length == 0)
            throw new CompositionException(
                CompositionFailureCode.InvalidScalar,
                CompositionSourceLocation.FromTextCharIndex(text, bomBytes, scalar.Start.Index));

        if (value == "true" || value == "false")
            return new CompositionScalar(CompositionScalarKind.Boolean, value);
        if (value == "null")
            return new CompositionScalar(CompositionScalarKind.Null, null);
        if (JsonNumberPattern().IsMatch(value))
            return new CompositionScalar(CompositionScalarKind.JsonNumber, value);
        if (IsAmbiguousPlainScalar(value))
            throw new CompositionException(
                CompositionFailureCode.InvalidScalar,
                CompositionSourceLocation.FromTextCharIndex(text, bomBytes, scalar.Start.Index));
        return new CompositionScalar(CompositionScalarKind.String, value);
    }

    private static readonly string[] AmbiguousPlainWords =
        ["~", "true", "false", "null", "yes", "no", "on", "off", ".nan", ".inf", "+.inf", "-.inf"];

    private static bool IsAmbiguousPlainScalar(string value)
    {
        if (value.Length <= 5 && AmbiguousPlainWords.Contains(value, StringComparer.OrdinalIgnoreCase)) return true;
        if (value.Length == 0 || value[0] is not ('+' or '-' or '.' or >= '0' and <= '9')) return false;
        return value.All(static character => char.IsDigit(character) || "+-.,_:eExXoO".Contains(character, StringComparison.Ordinal));
    }

    private sealed class EventReader(IParser parser, CompositionBudget budget, string text, int bomBytes,
        CancellationToken cancellationToken)
    {
        private ParsingEvent? Current => parser.Current;

        internal CompositionMap ReadDocument(CompositionLimits limits, CompositionKeyPolicy keyPolicy)
        {
            Advance();
            Require<StreamStart>();
            Advance();
            DocumentStart document = Require<DocumentStart>();
            if (document.Version is not null || !HasOnlyStandardTagDirectives(document))
                throw Error(CompositionFailureCode.UnsupportedYamlGrammar, document.Start.Index);
            Advance();

            long rootStart = Current?.Start.Index ?? 0;
            var source = new CompositionSourceText(text);
            if (ReadNode(source, limits, 1, keyPolicy) is not CompositionMap map)
                throw Error(CompositionFailureCode.InvalidDocument, rootStart);
            Require<DocumentEnd>();
            Advance();
            Require<StreamEnd>();
            if (Advance()) throw Error(CompositionFailureCode.InvalidDocument, Current?.Start.Index ?? text.Length);
            return map;
        }

        private CompositionNode ReadNode(CompositionSourceText source, CompositionLimits limits, int depth,
            CompositionKeyPolicy keyPolicy)
        {
            cancellationToken.ThrowIfCancellationRequested();
            budget.Node(depth);
            long startIndex = Current!.Start.Index;
            int start = checked((int)startIndex);
            if (Current is NodeEvent node) RejectNodeAuthority(node, text, bomBytes);
            return Current switch
            {
                MappingStart => ReadMap(source, limits, depth: depth, start: start, keyPolicy),
                SequenceStart => ReadSequence(source, limits, depth: depth, start: start, keyPolicy),
                Scalar scalar => ReadScalar(scalar, source, start, keyPolicy),
                _ => throw Error(CompositionFailureCode.UnsupportedYamlGrammar, startIndex)
            };
        }

        private CompositionMap ReadMap(CompositionSourceText source, CompositionLimits limits, int depth, int start,
            CompositionKeyPolicy keyPolicy)
        {
            Advance();
            var entries = new SortedDictionary<string, CompositionNode>(StringComparer.Ordinal);
            var identities = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int count = 0;
            while (Current is not MappingEnd)
            {
                cancellationToken.ThrowIfCancellationRequested();
                long entryIndex = Current?.Start.Index ?? text.Length;
                if (checked(++count) > limits.MappingEntries)
                    throw Error(CompositionFailureCode.LimitExceeded, entryIndex);
                if (Current is not Scalar keyScalar) throw Error(CompositionFailureCode.InvalidKey, entryIndex);
                string key = ReadKey(keyScalar, keyPolicy);
                Advance();
                CompositionNode value = ReadNode(source, limits, checked(depth + 1), keyPolicy);
                CompositionNormalizer.AddKey(entries, identities, key, value, keyPolicy, text, bomBytes, keyScalar.Start.Index);
            }
            int end = checked((int)Current.End.Index);
            Advance();
            return new CompositionMap(entries) { SourceSpan = source.Span(start: start, end: end) };
        }

        private string ReadKey(Scalar scalar, CompositionKeyPolicy keyPolicy)
        {
            RejectNodeAuthority(scalar, text, bomBytes);
            string key = scalar.Value;
            if (key == "<<") throw Error(CompositionFailureCode.UnsupportedYamlGrammar, scalar.Start.Index);
            if (keyPolicy != CompositionKeyPolicy.Exact && string.IsNullOrEmpty(key)
                || ConvertScalar(scalar, budget, text, bomBytes).Kind != CompositionScalarKind.String)
                throw Error(CompositionFailureCode.InvalidKey, scalar.Start.Index);
            return key;
        }

        private CompositionSequence ReadSequence(CompositionSourceText source, CompositionLimits limits, int depth,
            int start, CompositionKeyPolicy keyPolicy)
        {
            Advance();
            var entries = new List<CompositionNode>();
            while (Current is not SequenceEnd)
            {
                if (checked(entries.Count + 1) > limits.SequenceEntries)
                    throw Error(CompositionFailureCode.LimitExceeded, Current?.Start.Index ?? text.Length);
                entries.Add(ReadNode(source, limits, checked(depth + 1), keyPolicy));
            }
            int end = checked((int)Current.End.Index);
            Advance();
            return new CompositionSequence(entries.AsReadOnly()) { SourceSpan = source.Span(start: start, end: end) };
        }

        private CompositionScalar ReadScalar(Scalar scalar, CompositionSourceText source, int start, CompositionKeyPolicy keyPolicy)
        {
            CompositionScalar result = ConvertScalar(scalar, budget, text, bomBytes);
            if (keyPolicy == CompositionKeyPolicy.Exact && result.Kind == CompositionScalarKind.String)
                CompositionNormalizer.ValidateExactText(result.Value!, text, bomBytes, scalar.Start.Index);
            Advance();
            return result with { SourceSpan = source.Span(start, checked((int)scalar.End.Index)) };
        }

        private bool Advance()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!parser.MoveNext()) return false;
            budget.ParserEvent();
            return true;
        }

        private T Require<T>() where T : ParsingEvent =>
            Current as T ?? throw Error(CompositionFailureCode.InvalidDocument, Current?.Start.Index ?? text.Length);

        private CompositionException Error(CompositionFailureCode code, long index) =>
            new(code, CompositionSourceLocation.FromTextCharIndex(text, bomBytes, index));
    }
}
