namespace Configurator.Core.Definitions;

using System.Text.Json.Nodes;
using static DefinitionSchema;

internal static class DefinitionNodeSchema
{
    internal static JsonObject Create(bool source)
    {
        JsonObject properties = Properties(source);
        foreach (string name in new[] { "minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum" })
            properties[name] = new JsonObject { ["type"] = "number" };
        foreach (string name in new[] { "minLength", "maxLength", "minItems", "maxItems", "minProperties", "maxProperties" })
            properties[name] = new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = int.MaxValue };
        JsonObject node = Closed(properties);
        node["oneOf"] = JsonNode.Parse("""
            [{"required":["type"],"not":{"required":["$ref"]}},
             {"required":["$ref"],"not":{"required":["type"]}}]
            """);
        node["allOf"] = JsonNode.Parse("""
            [
              {
                "if":{"required":["type"],"properties":{"type":{"anyOf":[{"const":"object"},{"type":"array","contains":{"const":"object"}}]}}},
                "then":{"anyOf":[{"required":["additionalProperties"]},{"required":["oneOf"]}]},
                "else":{"not":{"anyOf":[{"required":["properties"]},{"required":["required"]},{"required":["additionalProperties"]}]}}
              },
              {
                "if":{"required":["type"],"properties":{"type":{"anyOf":[{"const":"array"},{"type":"array","contains":{"const":"array"}}]}}},
                "then":{"required":["items"]},
                "else":{"not":{"required":["items"]}}
              },
              {
                "if":{"required":["type","x-configurator"],"properties":{"x-configurator":{"anyOf":[{"required":["startsWith"]},{"required":["endsWith"]},{"required":["urlOptions"]}]}}},
                "then":{"properties":{"type":{"anyOf":[{"const":"string"},{"type":"array","contains":{"const":"string"}}]}}}
              },
              {
                "if":{"required":["type","x-configurator"],"properties":{"x-configurator":{"required":["urlOptions"]}}},
                "then":{"required":["format"],"properties":{"format":{"enum":["uri","http-url","https-url"]}}}
              },
              {
                "if":{"required":["type","x-configurator"],"properties":{"x-configurator":{"required":["urlOptions"],"properties":{"urlOptions":{"required":["allowNoHost"],"properties":{"allowNoHost":{"const":true}}}}}}},
                "then":{"properties":{"format":{"const":"uri"}}}
              }
            ]
            """);
        return node;
    }

    private static JsonObject Properties(bool source) => new()
    {
        ["type"] = FieldType(),
        ["title"] = Describe(Text(256), "Display title. When omitted, the key is humanized (`PUBLIC_BASE_URL` shows as `Public Base URL`)."),
        ["description"] = Describe(Text(4096), "Help text shown with the field."),
        ["format"] = source
            ? Describe(Choice(DefinitionFormatValidator.Formats.ToArray()), "Asserted lexical format. Every listed format is validated automatically in linear time.")
            : Describe(Text(256), "Lexical format. Asserted formats are validated automatically; other tokens are annotations."),
        ["properties"] = new JsonObject { ["type"] = "object", ["additionalProperties"] = Ref("node") },
        ["$defs"] = new JsonObject { ["type"] = "object", ["maxProperties"] = 1024, ["additionalProperties"] = Ref("node") },
        ["$ref"] = new JsonObject { ["type"] = "string", ["maxLength"] = 65536, ["pattern"] = "^#/" },
        ["oneOf"] = new JsonObject { ["type"] = "array", ["minItems"] = 2, ["maxItems"] = 16, ["items"] = Ref("node") },
        ["if"] = Condition(),
        ["then"] = RequiredAssertion(),
        ["else"] = RequiredAssertion(),
        ["dependentRequired"] = new JsonObject
        {
            ["type"] = "object",
            ["maxProperties"] = 1024,
            ["additionalProperties"] = Strings(maximum: 1024, length: 65536)
        },
        ["required"] = new JsonObject { ["type"] = "array", ["uniqueItems"] = true, ["items"] = new JsonObject { ["type"] = "string" } },
        ["additionalProperties"] = new JsonObject
        {
            ["oneOf"] = new JsonArray(new JsonObject { ["const"] = false }, Ref("node"))
        },
        ["items"] = Ref("node"),
        ["multipleOf"] = new JsonObject { ["type"] = "number", ["exclusiveMinimum"] = 0 },
        ["uniqueItems"] = new JsonObject { ["type"] = "boolean" },
        ["enum"] = new JsonObject
        {
            ["type"] = "array",
            ["minItems"] = 1,
            ["maxItems"] = 256,
            ["uniqueItems"] = true,
            ["items"] = new JsonObject { ["type"] = new JsonArray("string", "boolean", "integer", "number", "null") }
        },
        ["const"] = new JsonObject { ["type"] = new JsonArray("string", "boolean", "integer", "number", "null") },
        ["default"] = new JsonObject(),
        ["examples"] = new JsonObject { ["type"] = "array", ["maxItems"] = 256 },
        ["readOnly"] = new JsonObject { ["type"] = "boolean" },
        ["writeOnly"] = new JsonObject { ["type"] = "boolean" },
        ["deprecated"] = new JsonObject { ["type"] = "boolean" },
        ["x-configurator"] = Describe(DefinitionExtensionSchema.Create(source), "Configurator semantics: sensitivity, guidance, choices, ordering, widgets and applicability.")
    };

    private static JsonObject FieldType() => new()
    {
        ["oneOf"] = new JsonArray(Choice(DefinitionVocabulary.FieldTypes), new JsonObject
        {
            ["type"] = "array",
            ["minItems"] = 2,
            ["maxItems"] = 2,
            ["uniqueItems"] = true,
            ["items"] = Choice(DefinitionVocabulary.FieldTypes.Concat(["null"]).ToArray()),
            ["contains"] = new JsonObject { ["const"] = "null" }
        })
    };

    private static JsonObject Condition() => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["minProperties"] = 1,
        ["properties"] = new JsonObject
        {
            ["required"] = Strings(maximum: 1024, length: 65536),
            ["properties"] = new JsonObject
            {
                ["type"] = "object",
                ["maxProperties"] = 1024,
                ["additionalProperties"] = new JsonObject
                {
                    ["oneOf"] = new JsonArray(
                        Closed(new JsonObject { ["const"] = new JsonObject() }, "const"),
                        Closed(new JsonObject
                        {
                            ["enum"] = new JsonObject
                            {
                                ["type"] = "array",
                                ["minItems"] = 1,
                                ["maxItems"] = 256,
                                ["items"] = new JsonObject()
                            }
                        }, "enum"))
                }
            }
        }
    };

    private static JsonObject RequiredAssertion() => Closed(new JsonObject
    {
        ["required"] = Strings(maximum: 1024, length: 65536)
    }, "required");
}
