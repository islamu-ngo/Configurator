namespace Configurator.Core.Definitions;

using System.Text.Json;
using System.Text.Json.Nodes;

using static Configurator.Core.Definitions.DefinitionValidationElements;

internal static class DefinitionValidationGuards
{
    internal static ValueTask<bool?> EvaluateGuardAsync(JsonElement guard, JsonObject values, IReadOnlySet<string> unknown,
        DefinitionImportEvidence? observations = null, DefinitionImportWork? work = null,
        DefinitionPath? observationBase = null, IReadOnlySet<DefinitionPath>? invalidLocations = null) =>
        EvaluateGuardAsync(guard, GuardValues(values), unknown, observations, work, observationBase, invalidLocations);

    internal static bool? EvaluateGuard(JsonElement guard, JsonObject values, IReadOnlySet<string> unknown,
        DefinitionPath observationBase, IReadOnlySet<DefinitionPath> invalidLocations, DefinitionImportEvidence? observations,
        DefinitionImportWork? work) =>
        EvaluateGuard(guard, GuardValues(values), unknown, observationBase, invalidLocations, observations, work);

    private static Dictionary<string, JsonElement> GuardValues(JsonObject values) =>
        values.ToDictionary(property => property.Key, property => Element(property.Value), StringComparer.Ordinal);

    internal static bool? EvaluateGuard(JsonElement guard, IReadOnlyDictionary<string, JsonElement> values,
        IReadOnlySet<string> unknown, DefinitionPath? observationBase = null, IReadOnlySet<DefinitionPath>? invalidLocations = null,
        DefinitionImportEvidence? observations = null, DefinitionImportWork? work = null) =>
        DefinitionValidator.EvaluateCondition(BuildGuardCondition(guard), values, unknown, invalidLocations: invalidLocations, observationBase: observationBase,
            observations: observations, work: work);

    internal static ValueTask<bool?> EvaluateGuardAsync(JsonElement guard, IReadOnlyDictionary<string, JsonElement> values,
        IReadOnlySet<string> unknown, DefinitionImportEvidence? observations = null, DefinitionImportWork? work = null,
        DefinitionPath? observationBase = null, IReadOnlySet<DefinitionPath>? invalidLocations = null) =>
        DefinitionValidator.EvaluateConditionAsync(BuildGuardCondition(guard), values, unknown, observations: observations, work: work,
            observationBase: observationBase, invalidLocations: invalidLocations);

    private static JsonElement BuildGuardCondition(JsonElement guard)
    {
        var operands = new JsonArray();
        JsonObject Reference(string name) => new()
        {
            ["scope"] = "root",
            ["path"] = DefinitionPath.FromSegments([name]).ToPointer()
        };
        if (guard.TryGetProperty("required", out var required))
            foreach (JsonElement name in required.EnumerateArray())
                operands.Add((JsonNode)new JsonObject { ["op"] = "exists", ["reference"] = Reference(name.GetString()!) });
        if (guard.TryGetProperty("properties", out var properties))
            foreach (JsonProperty property in properties.EnumerateObject())
            {
                bool constant = property.Value.TryGetProperty("const", out var expected);
                var assertion = new JsonObject
                {
                    ["op"] = constant ? "equals" : "in",
                    ["reference"] = Reference(property.Name),
                    [constant ? "value" : "values"] = JsonNode.Parse(
                        (constant ? expected : property.Value.GetProperty("enum")).GetRawText())
                };
                operands.Add((JsonNode)new JsonObject
                {
                    ["op"] = "any",
                    ["operands"] = new JsonArray(
                    new JsonObject
                    {
                        ["op"] = "not",
                        ["operands"] = new JsonArray(
                        new JsonObject { ["op"] = "exists", ["reference"] = Reference(property.Name) })
                    }, assertion)
                });
            }
        return Element(new JsonObject { ["op"] = "all", ["operands"] = operands });
    }
}
