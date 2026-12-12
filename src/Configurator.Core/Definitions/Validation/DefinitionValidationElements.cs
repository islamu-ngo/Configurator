namespace Configurator.Core.Definitions;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;

internal static class DefinitionValidationElements
{
    internal static async ValueTask<JsonElement> ElementAsync(JsonNode? value, DefinitionImportWork? work)
    {
        if (work?.CooperativeYield is not { } cooperativeYield) return Element(value, work);
        CancellationToken cancellationToken = work.CancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        if (value is not (JsonObject or JsonArray)) return Element(value);
        int materializedNodes = 0;
        using var buffer = new ZeroingByteBufferWriter();
        using (var writer = new Utf8JsonWriter(buffer))
        using (var nodes = WriteElementSteps(writer, value, cancellationToken))
            while (nodes.MoveNext())
                // Materialization is scheduling work, not another semantic evaluation.
                if (++materializedNodes % 1024 == 0)
                {
                    await cooperativeYield(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
                    cancellationToken.ThrowIfCancellationRequested();
                }
        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }

    internal static JsonElement Element(JsonNode? value, DefinitionImportWork? work)
    {
        if (work is null) return Element(value);
        CancellationToken cancellationToken = work.CancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        if (value is not (JsonObject or JsonArray)) return Element(value);
        using var buffer = new ZeroingByteBufferWriter();
        using (var writer = new Utf8JsonWriter(buffer))
        using (var nodes = WriteElementSteps(writer, value, cancellationToken))
            while (nodes.MoveNext()) { }
        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }

    private static IEnumerator<bool> WriteElementSteps(Utf8JsonWriter writer, JsonNode? node, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        yield return true;
        switch (node)
        {
            case JsonObject mapping:
                writer.WriteStartObject();
                foreach ((string name, JsonNode? child) in mapping)
                {
                    writer.WritePropertyName(name);
                    using var nodes = WriteElementSteps(writer, child, cancellationToken);
                    while (nodes.MoveNext()) yield return nodes.Current;
                }
                writer.WriteEndObject();
                break;
            case JsonArray sequence:
                writer.WriteStartArray();
                foreach (JsonNode? child in sequence)
                {
                    using var nodes = WriteElementSteps(writer, child, cancellationToken);
                    while (nodes.MoveNext()) yield return nodes.Current;
                }
                writer.WriteEndArray();
                break;
            case null: writer.WriteNullValue(); break;
            default: node.WriteTo(writer); break;
        }
    }

    internal static JsonElement Element(JsonNode? value)
    {
        using JsonDocument document = JsonDocument.Parse(value?.ToJsonString() ?? "null");
        return document.RootElement.Clone();
    }
}
