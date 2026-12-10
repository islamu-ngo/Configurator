namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Configurator.Core.Composition;

public static class DefinitionCodec
{
    internal static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = CompositionLimits.DefaultNestingDepth,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    public static Definition ParseJson(ReadOnlyMemory<byte> bytes) => Parse(bytes, yaml: false);
    public static Definition ParseYaml(ReadOnlyMemory<byte> bytes) => Parse(bytes, yaml: true);

    private static Definition Parse(ReadOnlyMemory<byte> bytes, bool yaml)
    {
        DefinitionSourceMap sourceMap = DefinitionSourceMap.Empty;
        try
        {
            byte[] canonical = yaml ? DefinitionProfile.CanonicalizeYaml(bytes, out sourceMap)
                : DefinitionProfile.CanonicalizeJson(bytes, out sourceMap);
            using JsonDocument parsed = JsonDocument.Parse(canonical);
            DefinitionAdmission.ValidateEnvelope(parsed.RootElement);
            canonical = NormalizeConfiguration(canonical);
            using JsonDocument normalized = JsonDocument.Parse(canonical);
            JsonElement root = normalized.RootElement;
            PreparationDefinition preparation = DefinitionAdmission.AdmitSemantics(root, sourceMap);
            JsonElement declared = root.GetProperty("requiredCapabilities");
            if (declared.ValueKind != JsonValueKind.Array || !declared.EnumerateArray().Select(item => item.GetString())
                .SequenceEqual(preparation.RequiredCapabilities, StringComparer.Ordinal))
                throw new DefinitionException(DefinitionDiagnosticCodes.CapabilitiesInvalid);
            return new Definition(root, canonical, preparation);
        }
        catch (DefinitionException exception) { throw exception.WithLocation(sourceMap, ""); }
        catch (CompositionException) { throw new DefinitionException(DefinitionDiagnosticCodes.DefinitionLimit); }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException
            or FormatException or ArgumentException or OverflowException)
        {
            // Containment reason: Reject malformed runtime envelopes without propagating member values or parser details.
            throw new DefinitionException(DefinitionDiagnosticCodes.DefinitionInvalid);
        }
    }

    // Internal lowering boundary, not a public alternate release format. Never accept envelope metadata here.
    internal static PreparationDefinition AdmitLoweredJson(ReadOnlyMemory<byte> bytes)
    {
        DefinitionSourceMap map = DefinitionSourceMap.Empty;
        try
        {
            byte[] canonical = DefinitionProfile.CanonicalizeJson(bytes, out map);
            using JsonDocument doc = JsonDocument.Parse(NormalizeConfiguration(canonical));
            DefinitionAdmission.Only(doc.RootElement, "locales", "configuration", "artifacts", "presentation", "deployment", "localization");
            return DefinitionAdmission.AdmitSemantics(doc.RootElement, map);
        }
        catch (DefinitionException exception) { throw exception.WithLocation(map, ""); }
        catch (CompositionException) { throw new DefinitionException(DefinitionDiagnosticCodes.DefinitionLimit); }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException
            or FormatException or ArgumentException or OverflowException)
        {
            // Containment reason: Translate malformed lowered JSON to the runtime definition failure contract without leaking member values.
            throw new DefinitionException(DefinitionDiagnosticCodes.DefinitionInvalid);
        }
    }

    private static byte[] NormalizeConfiguration(byte[] canonical)
    {
        JsonObject runtime = JsonNode.Parse(canonical)!.AsObject();
        return runtime["configuration"] is JsonObject schema && DefinitionTags.Normalize(schema)
            ? DefinitionProfile.CanonicalizeJson(JsonSerializer.SerializeToUtf8Bytes(runtime, CoreJsonContext.Default.JsonObject)) : canonical;
    }

    internal static Definition AdmitCompiled(JsonObject runtime, DefinitionSourceMap sourceMap)
    {
        runtime["profile"] = DefinitionProfile.Id;
        runtime["requiredCapabilities"] = new JsonArray();
        byte[] bytes = NormalizeConfiguration(DefinitionProfile.CanonicalizeJson(JsonSerializer.SerializeToUtf8Bytes(runtime, CoreJsonContext.Default.JsonObject)));
        using JsonDocument document = JsonDocument.Parse(bytes);
        DefinitionAdmission.ValidateEnvelope(document.RootElement);
        PreparationDefinition preparation = DefinitionAdmission.AdmitSemantics(document.RootElement, sourceMap);
        JsonObject final = JsonNode.Parse(bytes)!.AsObject();
        final["requiredCapabilities"] = new JsonArray(preparation.RequiredCapabilities.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
        byte[] canonical = DefinitionProfile.CanonicalizeJson(JsonSerializer.SerializeToUtf8Bytes(final, CoreJsonContext.Default.JsonObject));
        using JsonDocument packed = JsonDocument.Parse(canonical);
        return new Definition(packed.RootElement, canonical, preparation);
    }
}
