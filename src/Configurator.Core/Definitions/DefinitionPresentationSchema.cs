namespace Configurator.Core.Definitions;

using System.Text.Json.Nodes;
using static DefinitionSchema;

internal static class DefinitionPresentationSchema
{
    internal static JsonObject Create() => Closed(new JsonObject
    {
        ["defaultJourney"] = Text(64),
        ["navigation"] = Choice("wizard", "sections"),
        ["outputSelector"] = OutputSelector(),
        ["sections"] = Sections(),
        ["journeys"] = Journeys()
    }, "sections", "journeys", "defaultJourney");

    private static JsonObject Group() => Closed(new JsonObject
    {
        ["id"] = Text(64),
        ["title"] = Text(128),
        ["description"] = Text(2048),
        ["pointers"] = Describe(new JsonObject
        {
            ["type"] = "array",
            ["minItems"] = 1,
            ["maxItems"] = 1024,
            ["uniqueItems"] = true,
            ["items"] = Pointer()
        }, "Settings in this group; each lies within one of the section's pointers."),
        ["detail"] = Choice("basic", "standard", "advanced"),
        ["applicableWhen"] = Ref("predicate"),
        ["collapsed"] = Describe(new JsonObject { ["type"] = "boolean" }, "Starts collapsed.")
    }, "id", "title", "pointers");

    private static JsonObject OutputSelector() => Describe(Closed(new JsonObject
    {
        ["pointer"] = new JsonObject
        {
            ["type"] = "string",
            ["maxLength"] = 65536,
            ["pattern"] = "^(?:/(?:[^/~]|~[01])*)+$"
        },
        ["options"] = new JsonObject
        {
            ["type"] = "array",
            ["minItems"] = 1,
            ["maxItems"] = 64,
            ["items"] = Closed(new JsonObject
            {
                ["value"] = new JsonObject { ["type"] = "string", ["maxLength"] = 65536 },
                ["title"] = Text(128),
                ["description"] = Text(2048),
                ["nextActions"] = new JsonObject
                {
                    ["type"] = "array",
                    ["maxItems"] = 63,
                    ["items"] = Closed(new JsonObject
                    {
                        ["targetOption"] = Text(65536),
                        ["title"] = Text(128),
                        ["description"] = Text(2048),
                        ["proposedWhen"] = Ref("predicate"),
                        ["priority"] = Choice("recommended", "available", "optional")
                    }, "targetOption", "title")
                },
                ["artifactIds"] = Strings(maximum: 64, length: 128)
            }, "value", "title", "artifactIds")
        }
    }, "pointer", "options"), "Public required enum whose value picks the prepared output set.");

    private static JsonObject Sections() => new()
    {
        ["type"] = "array",
        ["minItems"] = 1,
        ["maxItems"] = 64,
        ["items"] = Closed(new JsonObject
        {
            ["id"] = Text(64),
            ["title"] = Text(128),
            ["description"] = Text(2048),
            ["pointers"] = Describe(new JsonObject
            {
                ["type"] = "array",
                ["maxItems"] = 1024,
                ["uniqueItems"] = true,
                ["items"] = Pointer()
            }, "Settings shown by this section; nested pointers such as `/server/domain` are allowed."),
            ["detail"] = Choice("basic", "standard", "advanced"),
            ["applicableWhen"] = Ref("predicate"),
            ["groups"] = Describe(new JsonObject { ["type"] = "array", ["maxItems"] = 32, ["items"] = Group() },
                "Collapsible groups organizing the section's settings.")
        }, "id", "title", "pointers")
    };

    private static JsonObject Journeys() => new()
    {
        ["type"] = "array",
        ["minItems"] = 1,
        ["maxItems"] = 16,
        ["items"] = Closed(new JsonObject
        {
            ["id"] = Text(64),
            ["title"] = Text(128),
            ["description"] = Text(2048),
            ["sections"] = Strings(maximum: 64, length: 64),
            ["detail"] = Choice("basic", "standard", "advanced"),
            ["applicableWhen"] = Ref("predicate")
        }, "id", "title", "sections")
    };

    internal static JsonObject Localization() => Closed(new JsonObject
    {
        ["defaultLocale"] = Text(128),
        ["translations"] = new JsonObject
        {
            ["type"] = "object",
            ["maxProperties"] = 128,
            ["additionalProperties"] = Closed(new JsonObject
            {
                ["direction"] = Choice("ltr", "rtl"),
                ["overrides"] = new JsonObject { ["type"] = "object", ["additionalProperties"] = Text(4096) }
            })
        }
    }, "defaultLocale", "translations");
}
