namespace Configurator.Core.Definitions.Authoring;

using System.Text.Json.Nodes;
using Configurator.Core.Composition;

public static class DefinitionAuthoringSchema
{
    /// <summary>Exports the source envelope using the runtime owner's same bounded recursive schema structure.</summary>
    public static string Generate()
    {
        var schema = DefinitionSchema.Create(source: true);
        var properties = schema["properties"]!.AsObject();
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
            ["additionalProperties"] = DefinitionSchema.Closed(new JsonObject
            {
                ["required"] = new JsonObject { ["const"] = true },
                ["title"] = NodeMember("title"),
                ["description"] = NodeMember("description"),
                ["x-configurator"] = DefinitionSchema.Closed(new JsonObject
                {
                    ["tags"] = ExtensionMember("tags"),
                    ["guidance"] = ExtensionMember("guidance"),
                    ["secret"] = ExtensionMember("secret"),
                    ["sensitivity"] = ExtensionMember("sensitivity")
                })
            })
        };
        return DefinitionSchema.Render(schema);
    }

    private static JsonObject NativeInclude() =>
        DefinitionSchema.Closed(new JsonObject { ["path"] = Path(native: true) }, "path");

    private static JsonObject EnvInclude() => DefinitionSchema.Closed(new JsonObject
    {
        ["path"] = Path(native: false),
        ["format"] = new JsonObject { ["const"] = "env-spec" },
        ["output"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
        ["pick"] = Selectors(),
        ["omit"] = Selectors(),
        ["onUnsupported"] = DefinitionSchema.Choice("fail", "manual-secret")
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
