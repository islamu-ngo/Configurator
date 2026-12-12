namespace Configurator.Core.Definitions;

using System.Text.Json;
using System.Text.Json.Nodes;

internal static class DefinitionNodeReference
{
    internal static JsonObject Expand(JsonElement schemaRoot, string pointer, JsonElement schema)
    {
        JsonElement target = Resolve(schemaRoot, pointer);
        JsonObject merged = JsonNode.Parse(target.GetRawText())!.AsObject();
        foreach (JsonProperty annotation in schema.EnumerateObject())
        {
            if (annotation.Name is "$ref" or "$defs") continue;
            if (annotation.Name == "writeOnly" && merged["writeOnly"]?.GetValue<bool>() == true) continue;
            if (annotation.Name == "x-configurator") MergeExtension(merged, annotation.Value);
            else merged[annotation.Name] = JsonNode.Parse(annotation.Value.GetRawText());
        }
        return merged;
    }

    private static JsonElement Resolve(JsonElement schemaRoot, string pointer)
    {
        JsonElement target = schemaRoot;
        DefinitionPath path = DefinitionPath.Parse(pointer[1..]);
        for (int index = 0; index < path.Segments.Count; index++)
        {
            if (target.ValueKind == JsonValueKind.Object && target.TryGetProperty(path.Segments[index], out target)) continue;
            if (target.ValueKind == JsonValueKind.Array && path.TryGetArrayIndex(index, out int position) &&
                position < target.GetArrayLength()) { target = target[position]; continue; }
            throw new DefinitionException(DefinitionDiagnosticCodes.SchemaReference);
        }
        return target;
    }

    private static void MergeExtension(JsonObject merged, JsonElement annotation)
    {
        JsonObject incoming = JsonNode.Parse(annotation.GetRawText())!.AsObject();
        JsonObject previous = merged["x-configurator"] as JsonObject ?? new();
        string oldSensitivity = previous.ContainsKey("secret") || merged["writeOnly"]?.GetValue<bool>() == true
            ? "secret" : previous["sensitivity"]?.GetValue<string>() ?? "sensitive";
        string newSensitivity = incoming["sensitivity"]?.GetValue<string>() ?? oldSensitivity;
        ValidateSensitivity(incoming, oldSensitivity: oldSensitivity, newSensitivity: newSensitivity);
        ValidateSecretPolicy(previous: previous, incoming: incoming);
        if (incoming.ContainsKey("secret")) newSensitivity = "secret";
        MergeAssertions(previous: previous, incoming: incoming);
        previous["sensitivity"] = StrongerSensitivity(oldSensitivity: oldSensitivity, newSensitivity: newSensitivity);
        merged["x-configurator"] = previous;
    }

    private static void ValidateSensitivity(JsonObject incoming, string oldSensitivity, string newSensitivity)
    {
        if (incoming.ContainsKey("sensitivity") && incoming["sensitivity"] is null)
            throw new DefinitionException(DefinitionDiagnosticCodes.SensitivityInvalid);
        if (incoming.ContainsKey("sensitivity") && newSensitivity is not ("public" or "sensitive" or "secret"))
            throw new DefinitionException(DefinitionDiagnosticCodes.SensitivityInvalid);
        if (incoming.ContainsKey("secret") && incoming["sensitivity"]?.GetValue<string>() == "public")
            throw new DefinitionException(DefinitionDiagnosticCodes.SecretPolicyInvalid);
        if (incoming.ContainsKey("sensitivity") && Rank(newSensitivity) < Rank(oldSensitivity))
            throw new DefinitionException(DefinitionDiagnosticCodes.SensitivityDowngrade);
    }

    private static int Rank(string value) => value switch { "public" => 0, "sensitive" => 1, "secret" => 2, _ => -1 };

    private static void ValidateSecretPolicy(JsonObject previous, JsonObject incoming)
    {
        if (previous.ContainsKey("secret") && incoming.ContainsKey("secret")
            && !JsonNode.DeepEquals(node1: previous["secret"], node2: incoming["secret"]))
            throw new DefinitionException(DefinitionDiagnosticCodes.SecretPolicyConflict);
    }

    private static void MergeAssertions(JsonObject previous, JsonObject incoming)
    {
        foreach ((string name, JsonNode? value) in incoming)
            if (name != "sensitivity")
            {
                // Reference overlays cannot replace inherited lexical assertions.
                if ((name is "startsWith" or "endsWith" or "urlOptions")
                    && previous.TryGetPropertyValue(name, out var existing)
                    && !JsonNode.DeepEquals(node1: existing, node2: value))
                    throw new DefinitionException(DefinitionDiagnosticCodes.ConstraintConflict);
                previous[name] = name == "constraints" && previous.TryGetPropertyValue(name, out var inherited)
                    ? DefinitionConstraintReader.Merge(template: inherited, site: value) : value?.DeepClone();
            }
    }

    private static string StrongerSensitivity(string oldSensitivity, string newSensitivity) =>
        oldSensitivity == "secret" || newSensitivity == "secret" ? "secret"
            : oldSensitivity == "sensitive" || newSensitivity == "sensitive" ? "sensitive" : "public";
}
