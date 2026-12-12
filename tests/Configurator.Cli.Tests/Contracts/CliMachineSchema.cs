using System.Text.Json.Nodes;
using static Configurator.Cli.Tests.CliMachineObjectRules;

namespace Configurator.Cli.Tests;

internal static class CliMachineSchema
{
    private static readonly string[] ForbiddenPublicNames =
    [
        "secret", "value", "message", "body", "content", "token", "password", "credential",
        "connection", "host", "url", "user", "tenant-target", "live", "apply", "exception"
    ];

    internal static JsonObject ParseSchema(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes[0] == 0xEF || bytes[^1] != (byte)'\n' || bytes.Contains((byte)'\r'))
        {
            throw new InvalidDataException("schema-bytes-not-deterministic");
        }
        return JsonNode.Parse(bytes)?.AsObject() ?? throw new InvalidDataException("schema-object-required");
    }

    internal static IReadOnlyList<string> InspectSchema(JsonObject schema)
    {
        var errors = new List<string>();
        if (schema["$id"]?.GetValue<string>() != "urn:islamu:configurator:cli:v0.0.1")
        {
            errors.Add("schema-id");
        }
        if (schema["_metadata"]?["generatedBy"]?.GetValue<string>() != "Configurator.CommandSchemaGenerator")
        {
            errors.Add("schema-metadata");
        }

        InspectNode(schema, "$", errors, new HashSet<JsonNode>(ReferenceEqualityComparer.Instance));
        InspectSchemaObjects(schema, errors);
        if (schema["properties"]!["schemaVersion"]!["const"]!.GetValue<string>() != "islamu-configurator-command/v0.0.1"
            || schema["properties"]!["diagnostics"]!["maxItems"]!.GetValue<int>() != 16
            || schema["$defs"]!["detail"]!["properties"]!["diagnostics"]!["maxItems"]!.GetValue<int>() != 32
            || schema["$defs"]!["detail"]!["properties"]!["coverage"]!["maxItems"]!.GetValue<int>() != 32
            || schema["$defs"]!["detail"]!["properties"]!["findings"]!["maxItems"]!.GetValue<int>() != 32
            || schema["$defs"]!["detail"]!["properties"]!["offset"]!["maximum"]!.GetValue<int>() != 4096)
            errors.Add("schema-response-bounds");
        if (!JsonNode.DeepEquals(node1: schema["$defs"]!["assessment"]!["oneOf"], node2: JsonNode.Parse("""
            [{"properties":{"inventory":{"const":"complete"}},"required":["total"]},
             {"properties":{"inventory":{"const":"stopped"}},"not":{"required":["total"]}}]
            """))
            || !JsonNode.DeepEquals(node1: schema["$defs"]!["detail"]!["oneOf"], node2: JsonNode.Parse("""
            [{"properties":{"terminal":{"const":true},"nextOffset":{"type":"null"}}},
             {"properties":{"terminal":{"const":false},"nextOffset":{"type":"integer","minimum":1,"maximum":4096},
               "returnedCount":{"type":"integer","minimum":1,"maximum":32}}}]
            """)))
            errors.Add("schema-inventory-continuation");
        InspectStructuredFields(schema, errors);
        if (!schema["properties"]!["exitCode"]!["enum"]!.AsArray().Select(node => node!.GetValue<int>()).ToHashSet()
            .SetEquals(CliContractSpecification.ExitCodes.Values))
            errors.Add("schema-exit-vocabulary");
        JsonObject artifactProperties = schema["$defs"]!["artifact"]!["properties"]!.AsObject();
        if (artifactProperties["installation"]?["enum"] is not JsonArray installationValues
            || !installationValues.Select(node => node!.GetValue<string>())
                .ToHashSet(StringComparer.Ordinal).SetEquals(CliContractSpecification.InstallationStates)
            || artifactProperties["verification"]?["enum"] is not JsonArray verificationValues
            || !verificationValues.Select(node => node!.GetValue<string>())
                .ToHashSet(StringComparer.Ordinal).SetEquals(CliContractSpecification.VerificationStates))
            errors.Add("schema-publication-vocabulary");
        JsonObject help = schema["$defs"]!["help"]!["properties"]!.AsObject();
        JsonObject helpOption = schema["$defs"]!["helpOption"]!["properties"]!.AsObject();
        if (schema["properties"]!["help"]?["$ref"]?.GetValue<string>() != "#/$defs/help"
            || help["commandPath"]?["maxItems"]?.GetValue<int>() != 2
            || help["commands"]?["maxItems"]?.GetValue<int>() != 32
            || help["options"]?["maxItems"]?.GetValue<int>() != 64
            || help["options"]?["items"]?["$ref"]?.GetValue<string>() != "#/$defs/helpOption"
            || helpOption["name"]?["maxLength"]?.GetValue<int>() != 64
            || helpOption["requiresValue"]?["type"]?.GetValue<string>() != "boolean"
            || helpOption["repeatable"]?["type"]?.GetValue<string>() != "boolean")
            errors.Add("schema-help-contract");
        if (!schema["$defs"]!["invocation"]!["properties"]!["commandFamily"]!["enum"]!.AsArray()
                .Select(node => node!.GetValue<string>()).ToHashSet(StringComparer.Ordinal)
                .SetEquals(CliContractSpecification.Operations.Keys.Append("cli"))
            || !schema["$defs"]!["invocation"]!["properties"]!["operation"]!["enum"]!.AsArray()
                .Select(node => node!.GetValue<string>()).ToHashSet(StringComparer.Ordinal)
                .SetEquals(CliContractSpecification.Operations.Values.SelectMany(value => value).Append("help").Append("version")))
            errors.Add("schema-invocation-vocabulary");
        JsonArray commands = schema["_metadata"]!["commands"]!.AsArray();
        if (!commands.Select(command => command!["name"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal)
            .SetEquals(CliContractSpecification.Operations.Keys))
            errors.Add("schema-family-vocabulary");
        foreach (JsonNode? command in commands)
        {
            string family = command!["name"]!.GetValue<string>();
            if (!CliContractSpecification.Operations.TryGetValue(family, out IReadOnlySet<string>? expected)
                || !expected.SetEquals(command["operations"]!.AsArray()
                    .Select(operation => operation!["name"]!.GetValue<string>())))
                errors.Add("schema-operation-vocabulary");
        }
        return errors;
    }

    private static void InspectStructuredFields(JsonObject schema, List<string> errors)
    {
        JsonNode definitions = schema["$defs"]!;
        JsonNode source = definitions["source"]!["properties"]!;
        JsonNode correction = definitions["correction"]!["properties"]!;
        JsonNode segment = definitions["correctionSegment"]!["properties"]!;
        JsonNode discovery = definitions["schema"]!["properties"]!;
        if (source["schemaPath"]?["type"]?.GetValue<string>() != "string"
            || source["schemaPath"]?["maxLength"]?.GetValue<int>() != 256
            || source["schemaPath"]?["pattern"]?.GetValue<string>() != "^(?:/(?:[^~/\\x00-\\x1F\\x7F]|~[01])*)*$"
            || source["documentIndex"]?["type"]?.GetValue<string>() != "integer"
            || source["documentIndex"]?["minimum"]?.GetValue<int>() != 0
            || source["documentIndex"]?["maximum"]?.GetValue<int>() != int.MaxValue
            || SourceCoordinates.Any(name =>
                source[name]?["type"]?.GetValue<string>() != "integer"
                || source[name]?["minimum"]?.GetValue<int>() != 1
                || source[name]?["maximum"]?.GetValue<int>() != int.MaxValue)
            || definitions["diagnostic"]?["properties"]?["source"]?["$ref"]?.GetValue<string>() != "#/$defs/source"
            || !JsonNode.DeepEquals(node1: definitions["diagnostic"]?["not"], node2: JsonNode.Parse("""{"required":["source","correction"]}""")))
            errors.Add("schema-source-contract");
        if (definitions["diagnostic"]?["properties"]?["correction"]?["$ref"]?.GetValue<string>() != "#/$defs/correction"
            || correction["inputRevision"]?["type"]?.GetValue<string>() != "integer"
            || correction["inputRevision"]?["minimum"]?.GetValue<long>() != 0
            || correction["inputRevision"]?["maximum"]?.GetValue<long>() != long.MaxValue
            || correction["fieldId"]?["maxLength"]?.GetValue<int>() != 128
            || correction["fieldId"]?["type"]?.GetValue<string>() != "string"
            || correction["fieldId"]?["pattern"]?.GetValue<string>() != "^(?:[A-Za-z][A-Za-z0-9._-]*)?$"
            || correction["segments"]?["type"]?.GetValue<string>() != "array"
            || correction["segments"]?["maxItems"]?.GetValue<int>() != 32
            || correction["segments"]?["items"]?["$ref"]?.GetValue<string>() != "#/$defs/correctionSegment"
            || segment["propertyName"]?["maxLength"]?.GetValue<int>() != 65536
            || segment["propertyName"]?["type"]?.GetValue<string>() != "string"
            || segment["index"]?["type"]?.GetValue<string>() != "integer"
            || segment["index"]?["minimum"]?.GetValue<int>() != 0 || segment["index"]?["maximum"]?.GetValue<int>() != 4095
            || segment["kind"]?["enum"] is not JsonArray kinds
            || !kinds.Select(item => item!.GetValue<string>()).ToHashSet(StringComparer.Ordinal).SetEquals(["property", "arrayRow", "mapEntry"])
            || !JsonNode.DeepEquals(node1: definitions["correctionSegment"]?["oneOf"], node2: JsonNode.Parse("""
                [{"properties":{"kind":{"const":"property"}},"required":["propertyName"],"not":{"required":["index"]}},
                 {"properties":{"kind":{"enum":["arrayRow","mapEntry"]}},"required":["index"],"not":{"required":["propertyName"]}}]
                """)))
            errors.Add("schema-correction-contract");
        if (schema["properties"]?["schema"]?["$ref"]?.GetValue<string>() != "#/$defs/schema"
            || schema["properties"]?["authoringContractVersion"]?["const"]?.GetValue<string>() != "0.0.1"
            || schema["properties"]?["runtimeSchemaVersion"]?["const"]?.GetValue<string>() != "0.0.1"
            || discovery["profile"]?["const"]?.GetValue<string>() != "bounded-v0.0.1"
            || discovery["authoringContractVersion"]?["const"]?.GetValue<string>() != "0.0.1"
            || discovery["runtimeSchemaVersion"]?["const"]?.GetValue<string>() != "0.0.1"
            || discovery["answerContractVersion"]?["const"]?.GetValue<string>() != "0.0.1"
            || discovery["digest"]?["pattern"]?.GetValue<string>() != "^[0-9a-f]{64}$"
            || discovery["kind"]?["enum"] is not JsonArray schemaKinds
            || !schemaKinds.Select(item => item!.GetValue<string>()).ToHashSet(StringComparer.Ordinal).SetEquals(CliContractSpecification.SchemaIds.Keys)
            || discovery["id"]?["enum"] is not JsonArray ids
            || !ids.Select(item => item!.GetValue<string>()).ToHashSet(StringComparer.Ordinal).SetEquals(CliContractSpecification.SchemaIds.Values)
            || discovery["capabilities"]?["maxItems"]?.GetValue<int>() != 64
            || discovery["capabilities"]?["type"]?.GetValue<string>() != "array"
            || discovery["capabilities"]?["uniqueItems"]?.GetValue<bool>() != true
            || discovery["capabilities"]?["items"]?["enum"] is not JsonArray capabilities
            || !capabilities.Select(item => item!.GetValue<string>()).ToHashSet(StringComparer.Ordinal).SetEquals(CliContractSpecification.Capabilities)
            || discovery["document"]?["type"]?.GetValue<string>() != "object"
            || discovery["document"]?["$ref"]?.GetValue<string>() != "https://json-schema.org/draft/2020-12/schema")
            errors.Add("schema-discovery-contract");
        if (definitions["schema"]?["oneOf"] is not JsonArray identities || identities.Count != 6
            || identities.Any(identity => identity?["properties"]?["kind"]?["const"]?.GetValue<string>() is not { } kind
                || !CliContractSpecification.SchemaIds.TryGetValue(kind, out string? id)
                || identity["properties"]?["id"]?["const"]?.GetValue<string>() != id)
            || identities.Select(identity => identity!["properties"]!["kind"]!["const"]!.GetValue<string>())
                .Distinct(StringComparer.Ordinal).Count() != 6
            || schema["allOf"] is not JsonArray { Count: 13 })
            errors.Add("schema-discovery-operation");
        if (schema["allOf"] is not JsonArray gates || !gates.Any(gate => JsonNode.DeepEquals(node1: gate, node2: JsonNode.Parse("""
            {"if":{"required":["envSchemaReport"]},"then":{"properties":{
                "invocation":{"properties":{"commandFamily":{"const":"definition"},"operation":{"const":"init"}}}},
                "not":{"required":["help"]}}}
            """))))
            errors.Add("schema-env-schema-report-operation");
    }

    private static void InspectNode(JsonNode node, string path, List<string> errors, HashSet<JsonNode> visited)
    {
        if (!visited.Add(node))
        {
            return;
        }
        if (node is JsonObject obj)
        {
            bool objectSchema = obj["type"]?.GetValue<string>() == "object";
            if (objectSchema && path != "$/$defs/schema.document" && obj["additionalProperties"]?.GetValue<bool>() != false)
            {
                errors.Add("schema-open-object:" + path);
            }
            bool arraySchema = obj["type"]?.GetValue<string>() == "array";
            if (arraySchema && obj["maxItems"] is null)
            {
                errors.Add("schema-unbounded-array:" + path);
            }
            bool stringSchema = obj["type"]?.GetValue<string>() == "string";
            if (stringSchema && obj["maxLength"] is null && obj["pattern"] is null && obj["enum"] is null && obj["const"] is null)
            {
                errors.Add("schema-unbounded-string:" + path);
            }
            if (obj["properties"] is JsonObject properties)
            {
                foreach ((string name, JsonNode? child) in properties)
                {
                    if (!(path == "$/$defs/helpOption" && name == "requiresValue")
                        && ForbiddenPublicNames.Any(forbidden => forbidden == "live" ? name.Equals(forbidden, StringComparison.OrdinalIgnoreCase)
                        : name.Contains(forbidden, StringComparison.OrdinalIgnoreCase)))
                    {
                        errors.Add("schema-forbidden-name:" + name);
                    }
                    if (child is not null)
                    {
                        InspectNode(child, path + "." + name, errors, visited);
                    }
                }
            }
            foreach ((string name, JsonNode? child) in obj)
            {
                if (name != "properties" && child is not null)
                {
                    InspectNode(child, path + "/" + name, errors, visited);
                }
            }
        }
        else if (node is JsonArray array)
        {
            foreach (JsonNode? child in array)
            {
                if (child is not null)
                {
                    InspectNode(child, path + "[]", errors, visited);
                }
            }
        }
    }
}
