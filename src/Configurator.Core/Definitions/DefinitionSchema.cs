namespace Configurator.Core.Definitions;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions.Authoring;

public static class DefinitionSchema
{
    /// <summary>Exports the current closed structural profile; runtime admission additionally checks semantics and budgets.</summary>
    public static string Generate() => Render(Create(source: false));

    /// <summary>Exports the current private answer envelope.</summary>
    public static string GenerateAnswers()
    {
        JsonObject schema = Closed(new JsonObject
        {
            ["answerContractVersion"] = Describe(new JsonObject { ["const"] = AnswerSnapshotCodec.ContractVersion },
                "Private answer envelope contract version."),
            ["values"] = Describe(new JsonObject { ["type"] = "object" },
                "Answers keyed by root configuration field. Use `definition answer-schema` for a definition-specific schema."),
            ["omitted"] = Describe(new JsonObject
            {
                ["type"] = "array",
                ["uniqueItems"] = true,
                ["default"] = new JsonArray(),
                ["items"] = Pointer()
            }, "JSON Pointers deliberately left unset even when an initial value exists. Optional; defaults to none.")
        }, "answerContractVersion", "values");
        Header(schema, id: "urn:islamu:configurator:answers:v" + ConfiguratorVersion.Current,
            title: "Configurator private answers " + ConfiguratorVersion.Current);
        return Render(schema);
    }

    internal static JsonObject Create(bool source)
    {
        JsonObject properties = RootProperties(source);
        JsonObject schema = source ? SourceSchema(properties) : RuntimeSchema(properties);
        schema["$defs"] = new JsonObject
        {
            ["node"] = DefinitionNodeSchema.Create(source),
            ["reference"] = Closed(new JsonObject
            {
                ["scope"] = Choice("root", "item"),
                ["path"] = Pointer()
            }, "scope", "path"),
            ["projection"] = DefinitionProjectionSchema.Projection(),
            ["expression"] = DefinitionProjectionSchema.Expression(),
            ["predicate"] = DefinitionProjectionSchema.Predicate(source)
        };
        schema["allOf"] = JsonNode.Parse("""
            [{"properties":{"configuration":{"properties":{"type":{"const":"object"}},
              "anyOf":[{"required":["additionalProperties"]},{"required":["oneOf"]},{"required":["$ref"]}]}}}]
            """);
        schema["description"] = "Bounded recursive structure. Admission checks exact numbers, Unicode, acyclic local references, discriminators, privacy, computed capabilities and resource limits; unsupported semantics reject.";
        return schema;
    }

    private static JsonObject RootProperties(bool source)
    {
        var project = Closed(new JsonObject
        {
            ["id"] = Text(256),
            ["name"] = Text(256),
            ["publisher"] = Text(256),
            ["description"] = Text(4096),
            ["repository"] = Text(2048),
            ["definitionLicense"] = Text(256)
        }, source ? ["id", "name"] : ["id", "name", "publisher"]);
        return new JsonObject
        {
            ["project"] = Describe(project, "Display identity of the configured application. Labels are not authentication."),
            ["applicationVersions"] = Describe(Strings(maximum: 128, length: 128), "Target application versions this definition was reviewed against."),
            ["entryPoints"] = Describe(Strings(maximum: 128, length: 128), "Named launch entry points; defaults to `setup` in authoring sources."),
            ["configuration"] = Describe(Ref("node"), "Root object schema of every answer the definition collects."),
            ["presentation"] = Describe(DefinitionPresentationSchema.Create(), "Sections, collapsible groups and journeys. Layout never changes validation."),
            ["deployment"] = Describe(Deployment(), "Recipe and scope selectors choosing which components and outputs apply."),
            ["localization"] = Describe(DefinitionPresentationSchema.Localization(), "Translations of display text addressed by JSON Pointer."),
            ["annotations"] = Describe(new JsonObject { ["type"] = "object" }, "Free-form publisher notes; never interpreted.")
        };
    }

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
            ["additionalProperties"] = DefinitionProjectionSchema.SourceOutput()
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

    private static JsonObject RuntimeSchema(JsonObject properties)
    {
        properties["schemaVersion"] = new JsonObject { ["const"] = DefinitionProfile.RuntimeSchemaVersion };
        properties["profile"] = new JsonObject { ["const"] = DefinitionProfile.Id };
        properties["familyId"] = new JsonObject { ["type"] = "string", ["format"] = "uuid" };
        properties["revision"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1 };
        properties["locales"] = Strings(maximum: 128, length: 128);
        properties["requiredCapabilities"] = new JsonObject
        {
            ["type"] = "array",
            ["uniqueItems"] = true,
            ["items"] = Choice(DefinitionProfile.Capabilities.ToArray())
        };
        properties["artifacts"] = new JsonObject
        {
            ["type"] = "array",
            ["minItems"] = 1,
            ["maxItems"] = 64,
            ["items"] = DefinitionProjectionSchema.Artifact()
        };
        JsonObject schema = Closed(properties, "schemaVersion", "profile", "familyId", "revision", "project", "applicationVersions",
            "entryPoints", "locales", "configuration", "artifacts", "requiredCapabilities");
        Header(schema, id: "urn:islamu:configurator:setup-definition:v" + ConfiguratorVersion.Current,
            title: "Configurator SetupDefinition " + ConfiguratorVersion.Current);
        return schema;
    }

    private static JsonObject Deployment()
    {
        JsonObject scope = Closed(new JsonObject
        {
            ["id"] = Text(128),
            ["title"] = Text(256),
            ["description"] = Text(4096),
            ["componentIds"] = Strings(maximum: 64, length: 128),
            ["artifactIds"] = Strings(maximum: 64, length: 128),
            ["primaryArtifactId"] = Text(128),
            ["prerequisitePointers"] = Strings(maximum: 1024, length: 65536, minimum: 0)
        }, "id", "title", "componentIds", "artifactIds");
        JsonObject recipe = Closed(new JsonObject
        {
            ["id"] = Text(128),
            ["title"] = Text(256),
            ["description"] = Text(4096),
            ["scopes"] = new JsonObject { ["type"] = "array", ["minItems"] = 1, ["maxItems"] = 16, ["items"] = scope }
        }, "id", "title", "scopes");
        JsonObject component = Closed(new JsonObject
        {
            ["id"] = Text(128),
            ["title"] = Text(256),
            ["description"] = Text(4096)
        }, "id", "title");
        return Closed(new JsonObject
        {
            ["recipePointer"] = Text(65536),
            ["scopePointer"] = Text(65536),
            ["when"] = Ref("predicate"),
            ["components"] = new JsonObject { ["type"] = "array", ["minItems"] = 1, ["maxItems"] = 64, ["items"] = component },
            ["recipes"] = new JsonObject { ["type"] = "array", ["minItems"] = 1, ["maxItems"] = 16, ["items"] = recipe }
        }, "recipePointer", "scopePointer", "components", "recipes");
    }

    private static void Header(JsonObject schema, string id, string title)
    {
        schema["$schema"] = "https://json-schema.org/draft/2020-12/schema";
        schema["$id"] = id;
        schema["title"] = title;
    }
    internal static JsonObject Ref(string name) => new() { ["$ref"] = "#/$defs/" + name };
    internal static JsonObject Pointer() => new() { ["type"] = "string", ["maxLength"] = 65536, ["pattern"] = "^(?:/(?:[^~]|~[01])*)*$" };
    internal static JsonObject Describe(JsonObject schema, string description)
    {
        schema["description"] = description;
        return schema;
    }
    internal static JsonObject Text(int maximum) => new() { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = maximum };
    internal static JsonObject Choice(params string[] values) => new()
    {
        ["type"] = "string",
        ["enum"] = new JsonArray(values.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray())
    };
    internal static JsonObject Strings(int maximum, int length, int minimum = 1) => new()
    {
        ["type"] = "array",
        ["minItems"] = minimum,
        ["maxItems"] = maximum,
        ["uniqueItems"] = true,
        ["items"] = Text(length)
    };
    internal static JsonObject Closed(JsonObject properties, params string[] required) => new()
    {
        ["type"] = "object",
        ["properties"] = properties,
        ["additionalProperties"] = false,
        ["required"] = new JsonArray(required.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray())
    };
    internal static string Render(JsonObject schema) => schema.ToJsonString(new JsonSerializerOptions { WriteIndented = true })
        .Replace(oldValue: "\r\n", newValue: "\n", StringComparison.Ordinal) + "\n";
}
