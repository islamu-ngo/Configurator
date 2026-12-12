namespace Configurator.Core.Definitions;

using System.Text.Json.Nodes;
using static DefinitionSchema;

internal static class DefinitionProjectionSchema
{
    internal static JsonObject Artifact() => Closed(new JsonObject
    {
        ["id"] = Text(128),
        ["fileName"] = Text(128),
        ["format"] = Choice(DefinitionVocabulary.Formats),
        ["targetUpdateMode"] = Choice(DefinitionVocabulary.TargetUpdateModes),
        ["restartRequirement"] = Choice(DefinitionVocabulary.RestartRequirements),
        ["title"] = Text(256),
        ["description"] = Text(4096),
        ["consumerIds"] = Strings(maximum: 64, length: 128),
        ["surface"] = Choice("process-environment", "compose-input"),
        ["environmentDialect"] = Choice("docker-run", "compose"),
        ["projection"] = Ref("projection")
    }, "id", "fileName", "format", "targetUpdateMode", "restartRequirement", "projection");

    internal static JsonObject SourceOutput()
    {
        JsonObject output = Artifact();
        JsonObject properties = output["properties"]!.AsObject();
        properties.Remove("fileName");
        properties["bindings"] = Bindings();
        properties["includeBindings"] = Describe(Strings(maximum: 64, length: 128),
            "Output file names whose bindings are reused first; explicit bindings override them.");
        properties["bindObject"] = Describe(new JsonObject
        {
            ["type"] = "array",
            ["minItems"] = 1,
            ["maxItems"] = 64,
            ["items"] = new JsonObject
            {
                ["oneOf"] = new JsonArray(Pointer(), Closed(new JsonObject
                {
                    ["source"] = Pointer(),
                    ["target"] = Pointer(),
                    ["only"] = Strings(maximum: 1024, length: 4096),
                    ["except"] = Strings(maximum: 1024, length: 4096)
                }, "source"))
            }
        }, "Binds every member of a configuration object by its key, optionally filtered and nested under a target.");
        properties["when"] = Describe(Ref("predicate"), "The output is prepared only while this predicate holds.");
        output["required"] = new JsonArray("format");
        output["not"] = JsonNode.Parse("""
            {"required":["projection"],"anyOf":[{"required":["bindings"]},{"required":["includeBindings"]},{"required":["bindObject"]}]}
            """);
        return output;
    }

    private static JsonObject Bindings() => Describe(new JsonObject
    {
        ["type"] = "object",
        ["minProperties"] = 1,
        ["maxProperties"] = 1024,
        ["additionalProperties"] = new JsonObject
        {
            ["oneOf"] = new JsonArray(
                Describe(Pointer(), "Shorthand for a root-scoped copy of this configuration path."),
                Describe(Closed(new JsonObject { ["literal"] = new JsonObject(), ["when"] = Ref("predicate") }, "literal"),
                    "A constant output value with an optional guard."),
                Closed(new JsonObject { ["from"] = Pointer(), ["when"] = Ref("predicate") }, "from"),
                Closed(new JsonObject { ["derive"] = Ref("expression"), ["when"] = Ref("predicate") }, "derive"),
                CompoundCopy(source: true, CopyEncoding.Json),
                CompoundCopy(source: true, CopyEncoding.Delimiter),
                Closed(new JsonObject { ["reference"] = Ref("reference"), ["when"] = Ref("predicate") }, "reference"),
                Closed(new JsonObject
                {
                    ["scope"] = Choice("root", "item"),
                    ["path"] = Pointer(),
                    ["when"] = Ref("predicate")
                }, "scope", "path"))
        }
    }, "Output targets (dotenv keys or JSON Pointers) mapped to configuration paths or literals.");

    internal static JsonObject Expression()
    {
        var choices = new JsonArray();
        foreach (string op in new[] { "literal", "ref", "concat", "lower", "upper", "slug", "url-host", "url-origin" })
        {
            var members = new JsonObject { ["op"] = new JsonObject { ["const"] = op } };
            string key = op switch { "literal" => "value", "ref" => "reference", _ => "operands" };
            members[key] = op switch
            {
                "literal" => new JsonObject { ["type"] = new JsonArray("string", "boolean", "number") },
                "ref" => Closed(new JsonObject { ["scope"] = Choice("root"), ["path"] = Pointer() }, "path", "scope"),
                _ => new JsonObject
                {
                    ["type"] = "array",
                    ["minItems"] = 1,
                    ["maxItems"] = op == "concat" ? 16 : 1,
                    ["items"] = Ref("expression")
                }
            };
            choices.Add(Closed(members, "op", key));
        }
        return new JsonObject { ["oneOf"] = choices };
    }

    internal static JsonObject Projection()
    {
        var alternatives = new JsonArray();
        foreach (string op in DefinitionVocabulary.ProjectionOperations)
        {
            var properties = new JsonObject { ["op"] = new JsonObject { ["const"] = op } };
            var required = new List<string> { "op" };
            if (op == "literal") { properties["value"] = new JsonObject(); required.Add("value"); }
            if (op == "derive") { properties["expression"] = Ref("expression"); required.Add("expression"); }
            if (op is "copy" or "repeat") { properties["reference"] = Ref("reference"); required.Add("reference"); }
            if (op == "repeat") { properties["item"] = Ref("projection"); required.Add("item"); }
            if (op == "object")
            {
                properties["members"] = new JsonObject { ["type"] = "object", ["additionalProperties"] = Ref("projection") };
                required.Add("members");
            }
            if (op == "list")
            {
                properties["items"] = new JsonObject { ["type"] = "array", ["items"] = Ref("projection") };
                required.Add("items");
            }
            properties["when"] = Ref("predicate");
            alternatives.Add(Closed(properties, required.ToArray()));
        }
        alternatives.Add(CompoundCopy(source: false, CopyEncoding.Json));
        alternatives.Add(CompoundCopy(source: false, CopyEncoding.Delimiter));
        return new JsonObject { ["oneOf"] = alternatives };
    }

    private enum CopyEncoding { Json, Delimiter }

    private static JsonObject CompoundCopy(bool source, CopyEncoding encoding)
    {
        var properties = new JsonObject
        {
            ["encoding"] = Choice(encoding == CopyEncoding.Delimiter ? "delimiter" : "json"),
            ["when"] = Ref("predicate")
        };
        var required = new List<string> { "encoding" };
        if (source)
        {
            properties["from"] = Pointer();
            required.Add("from");
        }
        else
        {
            properties["op"] = Choice("copy");
            properties["reference"] = Closed(new JsonObject { ["scope"] = Choice("root"), ["path"] = Pointer() },
                "scope", "path");
            required.AddRange(["op", "reference"]);
        }
        if (encoding == CopyEncoding.Delimiter)
        {
            properties["separator"] = Describe(new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 16 },
                "Literal separator; semantic admission additionally limits its UTF-8 bytes and rejects controls.");
            required.Add("separator");
        }
        return Closed(properties, required.ToArray());
    }

    internal static JsonObject Predicate(bool source)
    {
        var alternatives = new JsonArray();
        foreach (string operation in new[] { "exists", "equals", "notEquals", "in", "all", "any", "not",
            "contains", "containsAny", "containsAll", "gt", "gte", "lt", "lte", "equalsRef", "notEqualsRef", "ltRef", "lteRef" })
            alternatives.Add(PredicateOperation(operation));
        if (source)
            alternatives.Add(Describe(Closed(new JsonObject
            {
                ["op"] = new JsonObject { ["const"] = "predicate" },
                ["name"] = Text(64)
            }, "op", "name"), "Reference to a named root predicate, inlined at compile time."));
        return new JsonObject { ["oneOf"] = alternatives };
    }

    private static JsonObject PredicateOperation(string operation)
    {
        var properties = new JsonObject { ["op"] = new JsonObject { ["const"] = operation } };
        var required = new List<string> { "op" };
        if (operation is "all" or "any" or "not")
        {
            properties["operands"] = new JsonObject
            {
                ["type"] = "array",
                ["minItems"] = 1,
                ["maxItems"] = operation == "not" ? 1 : 4096,
                ["items"] = Ref("predicate")
            };
            required.Add("operands");
        }
        else
        {
            properties["reference"] = Ref("reference");
            required.Add("reference");
            if (operation is "in" or "containsAny" or "containsAll")
            {
                properties["values"] = new JsonObject
                {
                    ["type"] = "array",
                    ["minItems"] = 1,
                    ["maxItems"] = operation == "in" ? 4096 : 256
                };
                required.Add("values");
            }
            else if (operation is "equalsRef" or "notEqualsRef" or "ltRef" or "lteRef")
            {
                properties["otherReference"] = Ref("reference");
                required.Add("otherReference");
            }
            else if (operation != "exists")
            {
                properties["value"] = operation is "gt" or "gte" or "lt" or "lte"
                    ? new JsonObject { ["type"] = "number" } : new JsonObject();
                required.Add("value");
            }
        }
        return Closed(properties, required.ToArray());
    }
}
