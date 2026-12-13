using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Cli.Execution.Handlers;

internal static class CliDefinitionScaffold
{
    internal static JsonObject Create(DefinitionInitRequest command, JsonNode? configuration, JsonNode? outputs) => new()
    {
        ["$schema"] = DefinitionAuthoringCodec.SchemaId,
        ["identity"] = new JsonObject { ["familyId"] = Guid.NewGuid().ToString("D"), ["revision"] = 1 },
        ["project"] = new JsonObject { ["id"] = command.ProjectId, ["name"] = command.ProjectName },
        ["applicationVersions"] = new JsonArray(command.ApplicationVersion),
        ["configuration"] = configuration,
        ["outputs"] = outputs
    };

    internal static byte[] Serialize(JsonObject source, bool yaml, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!yaml) return Encoding.UTF8.GetBytes(source.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        using JsonDocument document = JsonDocument.Parse(source.ToJsonString());
        var text = new StringBuilder();
        WriteYaml(document.RootElement, text, 0, cancellationToken);
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static void WriteYaml(JsonElement value, StringBuilder text, int indentation, CancellationToken cancellationToken)
    {
        foreach (JsonProperty property in value.EnumerateObject())
        {
            cancellationToken.ThrowIfCancellationRequested();
            text.Append(' ', indentation).Append(JsonSerializer.Serialize(property.Name)).Append(':');
            if (property.Value.ValueKind == JsonValueKind.Object && property.Value.EnumerateObject().Any())
            {
                text.Append('\n');
                WriteYaml(property.Value, text, indentation + 2, cancellationToken);
            }
            else text.Append(' ').Append(property.Value.GetRawText()).Append('\n');
        }
    }
}
