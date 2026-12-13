using System.Text.Json.Nodes;
using static Configurator.Cli.CliCommandSchemaMetadata;

namespace Configurator.Cli.Contracts.Schema;

internal static class CliAssessmentSchema
{
    internal static void AddTo(JsonObject definitions)
    {
        AddCoverage(definitions);
        AddAssessment(definitions);
        AddDetail(definitions);
        AddWorkflow(definitions);
        ConstrainPages(definitions);
    }

    private static void AddCoverage(JsonObject definitions)
    {
        definitions["coverage"] = ObjectSchema(["coveredCount", "missingCount", "detailDigest"], new()
        {
            ["coveredCount"] = Integer(minimum: 0, maximum: 4096),
            ["missingCount"] = Integer(minimum: 0, maximum: 4096),
            ["detailDigest"] = String(minimum: null, maximum: null, "^[0-9a-f]{64}$")
        });
        definitions["readiness"] = ObjectSchema(["state", "missingCount", "blockedCount"], new()
        {
            ["state"] = Enum(["ready", "incomplete", "blocked", "unassessed"]),
            ["missingCount"] = Integer(minimum: 0, maximum: 4096),
            ["blockedCount"] = Integer(minimum: 0, maximum: 4096)
        });
        definitions["coverageEntry"] = ObjectSchema(["id", "state"], new()
        {
            ["id"] = String(minimum: 1, maximum: 128, "^[A-Za-z][A-Za-z0-9._-]*$"),
            ["state"] = Enum(["covered", "missing"])
        });
    }

    private static void AddAssessment(JsonObject definitions)
    {
        definitions["assessment"] = ObjectSchema(["definitionDigest", "artifactId", "compatibility", "coverage", "inventory",
            "autofill", "retainedCount"], new()
            {
                ["definitionDigest"] = String(minimum: null, maximum: null, "^[0-9a-f]{64}$"),
                ["artifactId"] = String(minimum: 1, maximum: 128, "^[A-Za-z][A-Za-z0-9._-]*$"),
                ["compatibility"] = Enum(["compatible", "changes-required", "incomplete", "unsupported", "invalid-input"]),
                ["coverage"] = Enum(["complete", "incomplete"]),
                ["inventory"] = Enum(["complete", "stopped"]),
                ["autofill"] = Enum(["eligible", "ineligible"]),
                ["retainedCount"] = Integer(minimum: 0, maximum: 4096),
                ["total"] = Integer(minimum: 0, maximum: 4096)
            });
        definitions["finding"] = ObjectSchema(["classification", "code"], new()
        {
            ["classification"] = Enum(["missing-required", "invalid-supplied-value", "unrecognized-input",
                "structural-output-change", "unassessed", "context-derived-value", "advisory"]),
            ["code"] = String(minimum: 1, maximum: 96, "^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$"),
            ["source"] = Ref("findingSource"),
            ["schema"] = Ref("findingSchema")
        });
        definitions["findingSource"] = ObjectSchema(["ordinals"], new()
        {
            ["ordinals"] = new JsonObject { ["type"] = "array", ["maxItems"] = 32, ["items"] = Integer(minimum: 0, maximum: 4095) }
        });
        definitions["findingSchema"] = ObjectSchema(["fieldId", "relativePath"], new()
        {
            ["fieldId"] = String(minimum: 0, maximum: 128, "^(?:[A-Za-z][A-Za-z0-9._-]*)?$"),
            ["relativePath"] = new JsonObject
            {
                ["type"] = "array",
                ["maxItems"] = 32,
                ["items"] = String(minimum: 0, maximum: 256, "^[\\s\\S]*$")
            }
        });
    }

    private static void AddDetail(JsonObject definitions)
    {
        definitions["detail"] = ObjectSchema(["kind", "offset", "limit", "retainedCount", "returnedCount", "nextOffset", "terminal",
            "digest", "diagnostics", "coverage", "findings"], new()
            {
                ["kind"] = Enum(["diagnostics", "coverage", "findings"]),
                ["offset"] = Integer(minimum: 0, maximum: 4096),
                ["limit"] = Integer(minimum: 1, maximum: 32),
                ["retainedCount"] = Integer(minimum: 0, maximum: 4096),
                ["returnedCount"] = Integer(minimum: 0, maximum: 32),
                ["nextOffset"] = new JsonObject { ["oneOf"] = new JsonArray(Integer(minimum: 0, maximum: 4096), new JsonObject { ["type"] = "null" }) },
                ["terminal"] = new JsonObject { ["type"] = "boolean" },
                ["total"] = Integer(minimum: 0, maximum: 4096),
                ["digest"] = String(minimum: null, maximum: null, "^[0-9a-f]{64}$"),
                ["diagnostics"] = BoundedArray("diagnostic", 32),
                ["coverage"] = BoundedArray("coverageEntry", 32),
                ["findings"] = BoundedArray("finding", 32)
            });
    }

    private static void AddWorkflow(JsonObject definitions)
    {
        definitions["workflow"] = ObjectSchema(["offset", "limit", "total", "digest", "optionCount",
            "nextActionCount", "suggestionCount", "items", "retainedCount", "returnedCount", "terminal", "nextOffset"], new()
            {
                ["offset"] = Integer(minimum: 0, maximum: int.MaxValue),
                ["limit"] = Integer(minimum: 1, maximum: 32),
                ["total"] = Integer(minimum: 0, maximum: int.MaxValue),
                ["digest"] = String(minimum: null, maximum: null, "^[0-9a-f]{64}$"),
                ["optionCount"] = Integer(minimum: 0, maximum: 64),
                ["nextActionCount"] = Integer(minimum: 0, maximum: 4032),
                ["suggestionCount"] = Integer(minimum: 0, maximum: int.MaxValue),
                ["items"] = BoundedArray("workflowItem", 32),
                ["retainedCount"] = Integer(minimum: 0, maximum: int.MaxValue),
                ["returnedCount"] = Integer(minimum: 0, maximum: 32),
                ["terminal"] = new JsonObject { ["type"] = "boolean" },
                ["nextOffset"] = new JsonObject { ["oneOf"] = new JsonArray(Integer(minimum: 0, maximum: int.MaxValue), new JsonObject { ["type"] = "null" }) }
            });
        definitions["workflowItem"] = ObjectSchema(["kind", "id", "schemaPointer", "conditional"], new()
        {
            ["kind"] = Enum(["option", "next-action", "suggestion"]),
            ["id"] = String(minimum: 1, maximum: 65536, "^(?:/(?:[^~/]|~[01])*)+$"),
            ["schemaPointer"] = String(minimum: 1, maximum: 65536, "^(?:/(?:[^~/]|~[01])*)+$"),
            ["conditional"] = new JsonObject { ["type"] = "boolean" },
            ["optionId"] = String(minimum: 0, maximum: 65536, "^[\\s\\S]*$"),
            ["targetOption"] = String(minimum: 0, maximum: 65536, "^[\\s\\S]*$"),
            ["sourcePointer"] = String(minimum: 1, maximum: 65536, "^(?:/(?:[^~/]|~[01])*)+$"),
            ["targetPointer"] = String(minimum: 1, maximum: 65536, "^(?:/(?:[^~/]|~[01])*)+$"),
            ["priority"] = Enum(["recommended", "available", "optional"]),
            ["artifactCount"] = Integer(minimum: 1, maximum: 64)
        });
        definitions["workflowItem"]!["oneOf"] = JsonNode.Parse("""
            [{"properties":{"kind":{"const":"option"},"conditional":{"const":false}},
              "required":["optionId","sourcePointer","artifactCount"],
              "not":{"anyOf":[{"required":["targetOption"]},{"required":["targetPointer"]},{"required":["priority"]}]}},
             {"properties":{"kind":{"const":"next-action"}},"required":["optionId","targetOption","priority"],
              "not":{"anyOf":[{"required":["sourcePointer"]},{"required":["targetPointer"]},{"required":["artifactCount"]}]}},
             {"properties":{"kind":{"const":"suggestion"}},"required":["sourcePointer","targetPointer"],
              "not":{"anyOf":[{"required":["optionId"]},{"required":["targetOption"]},{"required":["priority"]},{"required":["artifactCount"]}]}}]
            """);
        definitions["workflow"]!["oneOf"] = JsonNode.Parse("""
            [{"properties":{"terminal":{"const":true},"nextOffset":{"type":"null"}}},
             {"properties":{"terminal":{"const":false},"nextOffset":{"type":"integer","minimum":1,"maximum":2147483647},
               "returnedCount":{"type":"integer","minimum":1,"maximum":32}}}]
            """);
    }

    private static void ConstrainPages(JsonObject definitions)
    {
        definitions["assessment"]!["oneOf"] = new JsonArray(
            new JsonObject
            {
                ["properties"] = new JsonObject { ["inventory"] = new JsonObject { ["const"] = "complete" } },
                ["required"] = Array(["total"])
            },
            new JsonObject
            {
                ["properties"] = new JsonObject { ["inventory"] = new JsonObject { ["const"] = "stopped" } },
                ["not"] = new JsonObject { ["required"] = Array(["total"]) }
            });
        definitions["detail"]!["oneOf"] = new JsonArray(
            new JsonObject
            {
                ["properties"] = new JsonObject
                {
                    ["terminal"] = new JsonObject { ["const"] = true },
                    ["nextOffset"] = new JsonObject { ["type"] = "null" }
                }
            },
            new JsonObject
            {
                ["properties"] = new JsonObject
                {
                    ["terminal"] = new JsonObject { ["const"] = false },
                    ["nextOffset"] = Integer(minimum: 1, maximum: 4096),
                    ["returnedCount"] = Integer(minimum: 1, maximum: 32)
                }
            });
    }
}
