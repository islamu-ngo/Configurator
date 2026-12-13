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
        alternatives.Add(CopyProjection(CopyEncoding.Json));
        alternatives.Add(CopyProjection(CopyEncoding.Delimiter));
        return new JsonObject { ["oneOf"] = alternatives };
    }

    internal enum CopyEncoding { Json, Delimiter }

    private static JsonObject CopyProjection(CopyEncoding encoding) =>
        CompoundCopy(encoding, ("op", Choice("copy")),
            ("reference", Closed(new JsonObject { ["scope"] = Choice("root"), ["path"] = Pointer() }, "scope", "path")));

    internal static JsonObject CompoundCopy(CopyEncoding encoding, params (string Name, JsonObject Schema)[] members)
    {
        var properties = new JsonObject
        {
            ["encoding"] = Choice(encoding == CopyEncoding.Delimiter ? "delimiter" : "json"),
            ["when"] = Ref("predicate")
        };
        var required = new List<string> { "encoding" };
        foreach (var member in members)
        {
            properties[member.Name] = member.Schema;
            required.Add(member.Name);
        }
        if (encoding == CopyEncoding.Delimiter)
        {
            properties["separator"] = Describe(new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 16 },
                "Literal separator; semantic admission additionally limits its UTF-8 bytes and rejects controls.");
            required.Add("separator");
        }
        return Closed(properties, required.ToArray());
    }

    internal static JsonObject Predicate()
    {
        var alternatives = new JsonArray();
        foreach (string operation in new[] { "exists", "equals", "notEquals", "in", "all", "any", "not",
            "contains", "containsAny", "containsAll", "gt", "gte", "lt", "lte", "equalsRef", "notEqualsRef", "ltRef", "lteRef" })
            alternatives.Add(PredicateOperation(operation));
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
