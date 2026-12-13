namespace Configurator.Core.Definitions.Authoring;

using System.Text.Json.Nodes;
using Configurator.Core.Composition;
using static Configurator.Core.Definitions.DefinitionProjectionSchema;
using static Configurator.Core.Definitions.DefinitionSchema;

public static class DefinitionAuthoringSchema
{
    private static JsonObject SourceSchema(JsonObject properties)
    {
        properties["$schema"] = new JsonObject { ["const"] = DefinitionAuthoringCodec.SchemaId };
        properties["identity"] = Closed(new JsonObject
        {
            ["familyId"] = new JsonObject { ["type"] = "string", ["format"] = "uuid" },
            ["revision"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1 }
        }, "familyId", "revision");
        properties["outputs"] = Describe(new JsonObject
        {
            ["type"] = "object",
            ["minProperties"] = 1,
            ["maxProperties"] = 64,
            ["additionalProperties"] = SourceOutput()
        }, "Prepared files keyed by file name.");
        properties["predicates"] = Describe(new JsonObject
        {
            ["type"] = "object",
            ["maxProperties"] = 256,
            ["propertyNames"] = new JsonObject { ["minLength"] = 1, ["maxLength"] = 64 },
            ["additionalProperties"] = Ref("predicate")
        }, "Reusable named conditions, referenced as {\"op\":\"predicate\",\"name\":...} and inlined at compile time.");
        JsonObject schema = Closed(properties, "$schema", "identity", "project", "applicationVersions", "configuration", "outputs");
        Header(schema, id: DefinitionAuthoringCodec.SchemaId, title: "Configurator authoring " + ConfiguratorVersion.Current);
        return schema;
    }

    private static JsonObject SourceOutput()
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
                CompoundCopy(CopyEncoding.Json, ("from", Pointer())),
                CompoundCopy(CopyEncoding.Delimiter, ("from", Pointer())),
                Closed(new JsonObject { ["reference"] = Ref("reference"), ["when"] = Ref("predicate") }, "reference"),
                Closed(new JsonObject
                {
                    ["scope"] = Choice("root", "item"),
                    ["path"] = Pointer(),
                    ["when"] = Ref("predicate")
                }, "scope", "path"))
        }
    }, "Output targets (dotenv keys or JSON Pointers) mapped to configuration paths or literals.");

    /// <summary>Extends the shared recursive schema with the grammar accepted before compilation.</summary>
    public static string Generate()
    {
        JsonObject properties = RootProperties("id", "name");
        JsonObject schema = SourceSchema(properties);
        JsonObject predicate = Predicate();
        predicate["oneOf"]!.AsArray().Add(Describe(Closed(new JsonObject
        {
            ["op"] = new JsonObject { ["const"] = "predicate" },
            ["name"] = Text(64)
        }, "op", "name"), "Reference to a named root predicate, inlined at compile time."));
        AddDefinitions(schema: schema,
            format: Describe(Choice(DefinitionFormatValidator.Formats.ToArray()), "Asserted lexical format. Every listed format is validated automatically in linear time."),
            "Enum member metadata. Without `enum`, the choices define it in order; unlabeled values are humanized.",
            predicate);
        properties["includes"] = new JsonObject
        {
            ["type"] = "array",
            ["maxItems"] = 256,
            ["description"] = "Declared local sources in depth-first order. Every path is relative to the entry file's directory.",
            ["items"] = new JsonObject { ["oneOf"] = new JsonArray(NativeInclude(), EnvInclude()) }
        };
        properties["augment"] = new JsonObject
        {
            ["type"] = "object",
            ["maxProperties"] = CompositionLimits.DefaultMappingEntries,
            ["description"] = "Add guidance or strengthen policy on imported literal fields; never override their constraints.",
            ["propertyNames"] = new JsonObject { ["pattern"] = "^(?:/(?:[^~]|~[01])*)+$" },
            ["additionalProperties"] = Closed(new JsonObject
            {
                ["required"] = new JsonObject { ["const"] = true },
                ["title"] = NodeMember("title"),
                ["description"] = NodeMember("description"),
                ["x-configurator"] = Closed(new JsonObject
                {
                    ["tags"] = ExtensionMember("tags"),
                    ["guidance"] = ExtensionMember("guidance"),
                    ["secret"] = ExtensionMember("secret"),
                    ["sensitivity"] = ExtensionMember("sensitivity")
                })
            })
        };
        return Render(schema);
    }

    private static JsonObject NativeInclude() =>
        Closed(new JsonObject { ["path"] = Path(native: true) }, "path");

    private static JsonObject EnvInclude() => Closed(new JsonObject
    {
        ["path"] = Path(native: false),
        ["format"] = new JsonObject { ["const"] = "env-spec" },
        ["output"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
        ["pick"] = Selectors(),
        ["omit"] = Selectors(),
        ["onUnsupported"] = Choice("fail", "manual-secret")
    }, "path", "format");

    private static JsonObject Path(bool native) => new()
    {
        ["type"] = "string",
        ["maxLength"] = 514,
        ["pattern"] = native ? @"^\./.+\.(?:json|ya?ml)$" : @"^\./.+$"
    };

    private static JsonObject Selectors() => new()
    {
        ["type"] = "array",
        ["minItems"] = 1,
        ["maxItems"] = CompositionLimits.DefaultSequenceEntries,
        ["uniqueItems"] = true,
        ["oneOf"] = new JsonArray(new JsonObject { ["const"] = new JsonArray("*") }, new JsonObject
        {
            ["items"] = new JsonObject
            {
                ["type"] = "string",
                ["pattern"] = "^(?:[A-Za-z_][A-Za-z0-9_]*|#[a-z0-9]+(?:-[a-z0-9]+)*)$"
            }
        })
    };

    private static JsonObject NodeMember(string name) => new() { ["$ref"] = "#/$defs/node/properties/" + name };
    private static JsonObject ExtensionMember(string name) => NodeMember("x-configurator/properties/" + name);
}
