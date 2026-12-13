namespace Configurator.Core.Definitions;

using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Configurator.Core.Composition;

/// <summary>
/// Owned byte buffer writer that cryptographically zeros superseded backing arrays on growth and on disposal.
/// </summary>
internal sealed class ZeroingByteBufferWriter : IBufferWriter<byte>, IDisposable
{
    private byte[] _buffer;
    private int _index;
    private bool _disposed;

    internal ZeroingByteBufferWriter(int initialCapacity = 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(initialCapacity);
        _buffer = new byte[initialCapacity];
    }

    internal int WrittenCount => _index;
    internal ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(start: 0, length: _index);
    internal ReadOnlyMemory<byte> WrittenMemory => _buffer.AsMemory(start: 0, length: _index);

    public void Advance(int count)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (count < 0 || _index + count > _buffer.Length)
            throw new ArgumentOutOfRangeException(nameof(count));
        _index += count;
    }

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        EnsureCapacity(sizeHint);
        return _buffer.AsMemory(_index);
    }

    public Span<byte> GetSpan(int sizeHint = 0)
    {
        EnsureCapacity(sizeHint);
        return _buffer.AsSpan(_index);
    }

    private void EnsureCapacity(int sizeHint)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(sizeHint);
        if (sizeHint == 0) sizeHint = 1;
        int available = _buffer.Length - _index;
        if (sizeHint <= available) return;

        int required = checked(_index + sizeHint);
        int nextSize = _buffer.Length;
        while (nextSize < required)
        {
            nextSize = nextSize > int.MaxValue / 2 ? required : nextSize * 2;
        }

        byte[] next = new byte[nextSize];
        _buffer.AsSpan(start: 0, length: _index).CopyTo(next);
        CryptographicOperations.ZeroMemory(_buffer.AsSpan(start: 0, length: _index));
        _buffer = next;
    }

    public void Dispose()
    {
        if (_disposed) return;
        CryptographicOperations.ZeroMemory(_buffer.AsSpan(start: 0, length: _index));
        _index = 0;
        _disposed = true;
    }
}

internal static class DefinitionJson
{
    private const int CheckpointInterval = 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    internal static byte[] Canonicalize(JsonElement value, CompositionBudget? budget = null,
        CompositionKeyPolicy keyPolicy = CompositionKeyPolicy.CollisionSafe, int initialDepth = 1)
    {
        using var buffer = new ZeroingByteBufferWriter();
        using (var writer = new Utf8JsonWriter(buffer))
        using (var checkpoints = WriteCheckpoints(writer, value, budget, keyPolicy, initialDepth, CancellationToken.None))
            while (checkpoints.MoveNext())
            {
                // Synchronous callers continue at each checkpoint without suspending.
            }
        return CopyCanonicalBytes(buffer);
    }

    internal static ValueTask<byte[]> CanonicalizeAsync(JsonElement value,
        Func<CancellationToken, ValueTask> cooperativeYield, CompositionBudget? budget = null,
        CompositionKeyPolicy keyPolicy = CompositionKeyPolicy.CollisionSafe, int initialDepth = 1,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cooperativeYield);
        return WriteCooperativelyAsync(value, cooperativeYield, budget, keyPolicy, initialDepth, cancellationToken);
    }

    private static async ValueTask<byte[]> WriteCooperativelyAsync(JsonElement value,
        Func<CancellationToken, ValueTask> cooperativeYield, CompositionBudget? budget,
        CompositionKeyPolicy keyPolicy, int initialDepth, CancellationToken cancellationToken)
    {
        using var buffer = new ZeroingByteBufferWriter();
        using (var writer = new Utf8JsonWriter(buffer))
        using (var checkpoints = WriteCheckpoints(writer, value, budget, keyPolicy, initialDepth, cancellationToken))
            while (checkpoints.MoveNext())
            {
                await cooperativeYield(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
                cancellationToken.ThrowIfCancellationRequested();
            }
        return CopyCanonicalBytes(buffer);
    }

    private static byte[] CopyCanonicalBytes(ZeroingByteBufferWriter buffer)
    {
        if (buffer.WrittenCount > CompositionLimits.DefaultAggregateSourceBytes)
            throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
        return buffer.WrittenSpan.ToArray();
    }

    private static IEnumerator<int> WriteCheckpoints(Utf8JsonWriter writer, JsonElement value,
        CompositionBudget? budget, CompositionKeyPolicy keyPolicy, int initialDepth, CancellationToken cancellationToken)
    {
        budget ??= new CompositionBudget(CompositionLimits.Default);
        var containers = new Stack<IEnumerator<JsonElement>>();
        int normalizedNodes = 0;
        try
        {
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                try { budget.Node(initialDepth + containers.Count); }
                catch (CompositionException) { throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit); }
                if (++normalizedNodes % CheckpointInterval == 0)
                    yield return normalizedNodes;
                if (WriteValue(writer, value, budget, keyPolicy) is { } children)
                    containers.Push(children);
            } while (TryReadChild(containers, out value));
        }
        finally
        {
            while (containers.Count > 0) containers.Pop().Dispose();
        }
    }

    private static bool TryReadChild(Stack<IEnumerator<JsonElement>> containers, out JsonElement value)
    {
        while (containers.Count > 0)
        {
            IEnumerator<JsonElement> children = containers.Peek();
            if (children.MoveNext())
            {
                value = children.Current;
                return true;
            }
            containers.Pop().Dispose();
        }
        value = default;
        return false;
    }

    private static IEnumerator<JsonElement>? WriteValue(Utf8JsonWriter writer, JsonElement element,
        CompositionBudget budget, CompositionKeyPolicy keyPolicy)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object: return WriteObject(writer, element, budget, keyPolicy);
            case JsonValueKind.Array: return WriteArray(writer, element);
            case JsonValueKind.String:
                string text = element.GetString()!;
                Scalar(text, budget);
                writer.WriteStringValue(text);
                break;
            case JsonValueKind.Number:
                writer.WriteRawValue(CanonicalizeNumber(element, keyPolicy));
                break;
            case JsonValueKind.True: writer.WriteBooleanValue(value: true); break;
            case JsonValueKind.False: writer.WriteBooleanValue(value: false); break;
            case JsonValueKind.Null: writer.WriteNullValue(); break;
            default: throw new DefinitionException(DefinitionDiagnosticCodes.ValueInvalid);
        }
        return null;
    }

    private static IEnumerator<JsonElement> WriteObject(Utf8JsonWriter writer, JsonElement element,
        CompositionBudget budget, CompositionKeyPolicy keyPolicy)
    {
        if (keyPolicy == CompositionKeyPolicy.Exact && IsStrictlyOrdinalSorted(element, out int propertyCount))
        {
            if (propertyCount > CompositionLimits.DefaultMappingEntries)
                throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
            writer.WriteStartObject();
            foreach (JsonProperty property in element.EnumerateObject())
            {
                Scalar(property.Name, budget);
                writer.WritePropertyName(property.Name);
                yield return property.Value;
            }
        }
        else
        {
            JsonProperty[] properties = element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).ToArray();
            if (properties.Length > CompositionLimits.DefaultMappingEntries)
                throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
            var keys = new HashSet<string>(keyPolicy == CompositionKeyPolicy.Exact
                ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
            writer.WriteStartObject();
            foreach (JsonProperty property in properties)
            {
                if (!keys.Add(keyPolicy == CompositionKeyPolicy.Exact
                    ? property.Name : property.Name.Normalize(NormalizationForm.FormC)))
                    throw new DefinitionException(DefinitionDiagnosticCodes.DuplicateMember);
                Scalar(property.Name, budget);
                writer.WritePropertyName(property.Name);
                yield return property.Value;
            }
        }
        writer.WriteEndObject();
    }

    private static IEnumerator<JsonElement> WriteArray(Utf8JsonWriter writer, JsonElement element)
    {
        if (element.GetArrayLength() > CompositionLimits.DefaultSequenceEntries)
            throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
        writer.WriteStartArray();
        foreach (JsonElement item in element.EnumerateArray()) yield return item;
        writer.WriteEndArray();
    }

    internal static bool IsStrictlyOrdinalSorted(JsonElement objectElement, out int count)
    {
        count = 0;
        string? previous = null;
        foreach (JsonProperty property in objectElement.EnumerateObject())
        {
            count++;
            if (previous is not null && string.CompareOrdinal(strA: previous, strB: property.Name) >= 0)
                return false;
            previous = property.Name;
        }
        return true;
    }

    internal static string CanonicalizeNumber(JsonElement value, CompositionKeyPolicy keyPolicy)
    {
        string text = value.GetRawText();
        string[] parts = text.Split(['e', 'E']);
        string digits = parts[0].Replace(oldValue: ".", newValue: "", StringComparison.Ordinal).TrimStart('-').TrimStart('0').TrimEnd('0');
        if (digits.Length > 28) throw new DefinitionException(DefinitionDiagnosticCodes.NumberRange);
        int power = ReadExponent(parts);
        if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number))
            throw new DefinitionException(DefinitionDiagnosticCodes.NumberRange);
        // Refuse precision loss at the decimal scale boundary, including underflow.
        int decimalPoint = parts[0].IndexOf('.', StringComparison.Ordinal);
        int scale = decimalPoint < 0 ? 0 : parts[0].TrimEnd('0').Length - decimalPoint - 1;
        if (scale - power > 28 && digits.Length > 0)
            throw new DefinitionException(DefinitionDiagnosticCodes.NumberRange);
        return number == 0 ? "0" : number.ToString(keyPolicy == CompositionKeyPolicy.Exact
            ? "0.############################" : "G29", CultureInfo.InvariantCulture);
    }

    private static int ReadExponent(string[] parts)
    {
        if (parts.Length == 1) return 0;
        if (!int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int exponent)
            || exponent is < -28 or > 28)
            throw new DefinitionException(DefinitionDiagnosticCodes.NumberRange);
        return exponent;
    }

    internal static void ValidateUtf8Scalar(string text)
    {
        try
        {
            _ = StrictUtf8.GetByteCount(text);
        }
        catch (EncoderFallbackException)
        {
            throw new DefinitionException(DefinitionDiagnosticCodes.ScalarInvalid);
        }
    }

    private static void Scalar(string text, CompositionBudget budget)
    {
        try
        {
            _ = StrictUtf8.GetByteCount(text);
            budget.Scalar(text);
        }
        catch (Exception exception) when (exception is EncoderFallbackException or CompositionException)
        {
            // Containment reason: Report scalars that cannot be counted or encoded with one code rather than echoing the scalar.
            throw new DefinitionException(DefinitionDiagnosticCodes.ScalarInvalid);
        }
    }
}
