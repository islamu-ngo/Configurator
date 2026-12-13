namespace Configurator.Core.Definitions;

using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Core.Composition;

/// <summary>Admits one private value tree and explicit omissions without retaining its source bytes.</summary>
public static class AnswerSnapshotCodec
{
    public const string ContractVersion = ConfiguratorVersion.Current;

    /// <summary>Returns caller-owned restricted bytes. Callers retain publication authority and cleanup ownership.</summary>
    public static byte[] Serialize(AnswerSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var buffer = new ArrayBufferWriter<byte>();
        try
        {
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString(propertyName: "answerContractVersion", value: ContractVersion);
                writer.WriteStartObject("values");
                foreach ((string name, JsonElement value) in snapshot.Values.OrderBy(member => member.Key, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(name);
                    value.WriteTo(writer);
                }
                writer.WriteEndObject();
                writer.WriteStartArray("omitted");
                foreach (DefinitionPath path in snapshot.Omitted.OrderBy(path => path.ToPointer(), StringComparer.Ordinal))
                    writer.WriteStringValue(path.ToPointer());
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            if (buffer.WrittenCount > CompositionLimits.DefaultAggregateSourceBytes)
                throw new DefinitionException(DefinitionDiagnosticCodes.AnswerLimit);
            return buffer.WrittenSpan.ToArray();
        }
        finally { buffer.Clear(); }
    }

    public static AnswerSnapshot ParseJson(ReadOnlyMemory<byte> bytes, long inputRevision = 0)
    {
        byte[] canonical = DefinitionProfile.CanonicalizeJson(bytes);
        try
        {
            using JsonDocument document = JsonDocument.Parse(canonical);
            JsonElement root = document.RootElement;
            if (root.EnumerateObject().Any(member => member.Name is not ("answerContractVersion" or "values" or "omitted"))
                || root.GetProperty("answerContractVersion").ValueKind != JsonValueKind.String
                || root.GetProperty("answerContractVersion").GetString() != ContractVersion)
                throw new DefinitionException(DefinitionDiagnosticCodes.AnswerContract);
            JsonElement values = root.GetProperty("values");
            // "omitted" is optional: an absent list means no deliberate omissions.
            bool hasOmissions = root.TryGetProperty("omitted", out JsonElement omitted);
            if (values.ValueKind != JsonValueKind.Object || hasOmissions && omitted.ValueKind != JsonValueKind.Array)
                throw new DefinitionException(DefinitionDiagnosticCodes.AnswerInvalid);
            return new AnswerSnapshot(inputRevision, values.EnumerateObject().ToDictionary(
                member => member.Name, member => member.Value, StringComparer.Ordinal),
                hasOmissions ? omitted.EnumerateArray().Select(item => DefinitionPath.Parse(item.GetString()!)) : []);
        }
        catch (DefinitionException) { throw; }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException
            or KeyNotFoundException or ArgumentException or FormatException or OverflowException)
        {
            // Containment reason: Reject malformed snapshot values and omission paths without exposing parser messages or values.
            throw new DefinitionException(DefinitionDiagnosticCodes.AnswerInvalid);
        }
        finally { CryptographicOperations.ZeroMemory(canonical); }
    }
}
