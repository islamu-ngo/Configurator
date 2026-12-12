namespace Configurator.Core.Composition;

using System.Buffers;
using System.Text;
using System.Text.Json;

internal static class CompositionNormalizer
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    internal static CompositionMap ParseJson(
        ReadOnlyMemory<byte> bytes, CompositionLimits limits, CancellationToken cancellationToken,
        CompositionBudget? sharedBudget = null, CompositionKeyPolicy keyPolicy = CompositionKeyPolicy.CollisionSafe)
    {
        if (bytes.IsEmpty)
            throw new CompositionException(CompositionFailureCode.InvalidDocument, new CompositionSourceLocation(line: 1, column: 1, 0));
        if (bytes.Length > limits.AggregateSourceBytes)
            throw new CompositionException(CompositionFailureCode.LimitExceeded);

        ReadOnlySpan<byte> originalBytes = bytes.Span;
        int bomBytes = CompositionSourceLocation.Utf8BomLength(originalBytes);
        long lastContentOffset = 0;
        try
        {
            var parser = new CompositionJsonParser(originalBytes, bomBytes, limits, sharedBudget, keyPolicy, cancellationToken);
            return parser.ReadDocument(ref lastContentOffset);
        }
        catch (CompositionException) { throw; }
        catch (JsonException exception)
        {
            throw new CompositionException(
                CompositionFailureCode.InvalidDocument,
                CompositionSourceLocation.FromJsonLineAndBytePosition(
                    originalBytes, bomBytes, zeroBasedLine: exception.LineNumber, zeroBasedBytePositionInLine: exception.BytePositionInLine, lastContentOffset));
        }
        catch (DecoderFallbackException)
        {
            throw new CompositionException(
                CompositionFailureCode.InvalidDocument,
                CompositionSourceLocation.FromInvalidUtf8(originalBytes, bomBytes, standaloneCrBreaksLine: false));
        }
    }

    internal static CompositionMap Merge(
        IEnumerable<CompositionMap> fragments, CompositionLimits limits,
        CancellationToken cancellationToken)
    {
        var merged = new SortedDictionary<string, CompositionNode>(StringComparer.Ordinal);
        var identities = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (CompositionMap fragment in fragments)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MergeInto(merged, identities, fragment.Entries, limits, cancellationToken);
        }
        return new CompositionMap(merged);
    }

    internal static byte[] WriteJson(CompositionMap root, CancellationToken cancellationToken)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
        {
            WriteNode(writer, root, cancellationToken);
        }
        return buffer.WrittenSpan.ToArray();
    }

    internal static void AddKey(
        SortedDictionary<string, CompositionNode> entries, Dictionary<string, string> identities,
        string key, CompositionNode value, CompositionKeyPolicy keyPolicy = CompositionKeyPolicy.CollisionSafe,
        string? yamlText = null, int bomBytes = 0, long yamlCharIndex = -1)
    {
        if (keyPolicy != CompositionKeyPolicy.Exact && string.IsNullOrEmpty(key))
            throw new CompositionException(CompositionFailureCode.InvalidKey, ResolveYamlLocation(yamlText, bomBytes, yamlCharIndex));
        if (entries.ContainsKey(key))
            throw new CompositionException(CompositionFailureCode.DuplicateKey, ResolveYamlLocation(yamlText, bomBytes, yamlCharIndex));
        if (keyPolicy == CompositionKeyPolicy.Exact)
        {
            ValidateExactText(text: key, yamlText: yamlText, bomBytes, yamlCharIndex);
            entries.Add(key, value);
            return;
        }

        string normalized = key.Normalize(NormalizationForm.FormC);
        if (identities.TryGetValue(normalized, out _))
            throw new CompositionException(CompositionFailureCode.KeyCollision, ResolveYamlLocation(yamlText, bomBytes, yamlCharIndex));
        identities.Add(key: normalized, value: key);
        entries.Add(key, value);
    }

    internal static void ValidateExactText(string text, string? yamlText = null, int bomBytes = 0, long yamlCharIndex = -1)
    {
        try { _ = StrictUtf8.GetByteCount(text); }
        catch (EncoderFallbackException)
        {
            throw new CompositionException(CompositionFailureCode.InvalidScalar, ResolveYamlLocation(yamlText, bomBytes, yamlCharIndex));
        }
    }

    private static CompositionSourceLocation? ResolveYamlLocation(string? yamlText, int bomBytes, long yamlCharIndex) =>
        yamlText is not null && yamlCharIndex >= 0
            ? CompositionSourceLocation.FromTextCharIndex(yamlText, bomBytes, yamlCharIndex)
            : null;

    private static void MergeInto(
        SortedDictionary<string, CompositionNode> target, Dictionary<string, string> identities,
        IReadOnlyDictionary<string, CompositionNode> source, CompositionLimits limits,
        CancellationToken cancellationToken)
    {
        foreach ((string key, CompositionNode incoming) in source)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!target.TryGetValue(key, out CompositionNode? existing))
            {
                AddKey(target, identities, key, incoming);
                continue;
            }

            if (existing is CompositionMap existingMap && incoming is CompositionMap incomingMap)
            {
                var nested = new SortedDictionary<string, CompositionNode>(StringComparer.Ordinal);
                foreach ((string nestedKey, CompositionNode nestedValue) in existingMap.Entries)
                    nested.Add(nestedKey, nestedValue);
                var nestedIdentities = nested.Keys.ToDictionary(
                    keySelector: static key => key.Normalize(NormalizationForm.FormC), elementSelector: static key => key,
                    StringComparer.OrdinalIgnoreCase);
                MergeInto(nested, nestedIdentities, incomingMap.Entries, limits, cancellationToken);
                if (nested.Count > limits.MappingEntries)
                    throw new CompositionException(CompositionFailureCode.LimitExceeded);
                target[key] = new CompositionMap(nested);
                continue;
            }

            throw new CompositionException(CompositionFailureCode.SourceConflict);
        }
    }

    private static void WriteNode(Utf8JsonWriter writer, CompositionNode node, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        switch (node)
        {
            case CompositionMap map:
                writer.WriteStartObject();
                foreach ((string key, CompositionNode value) in map.Entries)
                {
                    writer.WritePropertyName(key);
                    WriteNode(writer, value, cancellationToken);
                }
                writer.WriteEndObject();
                break;
            case CompositionSequence sequence:
                writer.WriteStartArray();
                foreach (CompositionNode value in sequence.Entries)
                    WriteNode(writer, value, cancellationToken);
                writer.WriteEndArray();
                break;
            case CompositionScalar { Kind: CompositionScalarKind.String } scalar:
                writer.WriteStringValue(scalar.Value);
                break;
            case CompositionScalar { Kind: CompositionScalarKind.Integer or CompositionScalarKind.JsonNumber } scalar:
                writer.WriteRawValue(scalar.Value!, skipInputValidation: false);
                break;
            case CompositionScalar { Kind: CompositionScalarKind.Boolean } scalar:
                writer.WriteBooleanValue(string.Equals(a: scalar.Value, b: "true", StringComparison.Ordinal));
                break;
            case CompositionScalar { Kind: CompositionScalarKind.Null }:
                writer.WriteNullValue();
                break;
            default:
                throw new CompositionException(CompositionFailureCode.InvalidDocument);
        }
    }
}
