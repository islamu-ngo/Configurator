namespace Configurator.Core.Profiles;

using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;

/// <summary>Combines eligible fixed values with replacements and enforces the aggregate answer and omission budgets.</summary>
internal sealed class ProfileAnswerWriter(Utf8JsonWriter writer, IReadOnlySet<DefinitionPath> excluded,
    IReadOnlySet<DefinitionPath> omitted, CancellationToken cancellationToken)
{
    internal void Write(string name, JsonElement? old, JsonElement? supplied, DefinitionPath path)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (excluded.Any(retired => retired.IsPrefixOf(path)) ||
            omitted.Any(omission => omission.IsPrefixOf(path)))
            old = null;
        if (old is null && supplied is null) return;
        writer.WritePropertyName(name);
        if (old is { ValueKind: JsonValueKind.Object } previous &&
            (supplied is null || supplied.Value.ValueKind == JsonValueKind.Object))
            WriteObject(previous, supplied, path);
        else (supplied ?? old)!.Value.WriteTo(writer);
    }

    private void WriteObject(JsonElement previous, JsonElement? supplied, DefinitionPath path)
    {
        writer.WriteStartObject();
        foreach (string child in previous.EnumerateObject().Select(property => property.Name).Union(
            supplied?.EnumerateObject().Select(property => property.Name) ?? [], StringComparer.Ordinal))
        {
            JsonElement? oldChild = previous.TryGetProperty(child, out JsonElement oldValue) ? oldValue : null;
            JsonElement? newChild = supplied is { } next && next.TryGetProperty(child, out JsonElement newValue)
                ? newValue : null;
            Write(child, old: oldChild, supplied: newChild, DefinitionPath.FromSegments(path.Segments.Append(child)));
        }
        writer.WriteEndObject();
    }

    internal static byte[] Canonicalize(ArrayBufferWriter<byte> buffer, HashSet<DefinitionPath> omitted,
        CancellationToken cancellationToken)
    {
        if (buffer.WrittenCount > CompositionLimits.DefaultAggregateSourceBytes)
            throw new DefinitionException(DefinitionDiagnosticCodes.AnswerLimit);
        if (omitted.Count > CompositionLimits.DefaultSequenceEntries)
            throw new DefinitionException(DefinitionDiagnosticCodes.AnswerLimit);
        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory, ProfilePayloadCodec.DocumentOptions);
        var budget = new CompositionBudget(CompositionLimits.Default);
        byte[] canonical = DefinitionJson.Canonicalize(document.RootElement, budget, CompositionKeyPolicy.Exact);
        try
        {
            int bytes = canonical.Length;
            foreach (DefinitionPath path in omitted)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string pointer = path.ToPointer();
                budget.Scalar(pointer);
                byte[] encoded = JsonSerializer.SerializeToUtf8Bytes(pointer, CoreJsonContext.Default.String);
                try { bytes += encoded.Length + 1; }
                finally { CryptographicOperations.ZeroMemory(encoded); }
                if (bytes > CompositionLimits.DefaultAggregateSourceBytes)
                    throw new DefinitionException(DefinitionDiagnosticCodes.AnswerLimit);
            }
            return canonical;
        }
        catch
        {
            // Containment reason: Wipe the canonical answer bytes if omission accounting fails before the result is returned.
            CryptographicOperations.ZeroMemory(canonical);
            throw;
        }
    }
}
