using System.Text.Json.Nodes;
using Configurator.Core;
using static Configurator.Cli.CliCommandSchemaMetadata;

namespace Configurator.Cli.Contracts.Schema;

internal static class CliDiscoverySchema
{
    internal static void AddTo(JsonObject definitions)
    {
        AddLocalOrigin(definitions);
        AddInvocation(definitions);
        AddDiagnostics(definitions);
        AddSchemaExport(definitions);
        AddCatalogAndInfo(definitions);
        ConstrainDiagnostics(definitions);
        ConstrainSchemaIds(definitions);
    }

    private static void AddLocalOrigin(JsonObject definitions)
    {
        definitions["envSchemaLoss"] = ObjectSchema(["classification", "code", "count"], new()
        {
            ["classification"] = String(minimum: 1, maximum: 64, "^[a-z-]+$"),
            ["code"] = String(minimum: 1, maximum: 96, "^[a-z0-9-]+$"),
            ["count"] = Integer(minimum: 1, maximum: int.MaxValue)
        });
        definitions["localOrigin"] = ObjectSchema(["profile", "dialect", "losses", "uninitializedManualInputs", "artifactIds", "draftRequested"], new()
        {
            ["profile"] = Enum(["env-spec"]),
            ["dialect"] = Enum(["compose", "docker-run"]),
            ["losses"] = BoundedArray("envSchemaLoss", 256),
            ["uninitializedManualInputs"] = Integer(minimum: 0, maximum: 1024),
            ["artifactIds"] = new JsonObject { ["type"] = "array", ["maxItems"] = 64, ["items"] = String(minimum: 1, maximum: 128, "^[A-Za-z0-9._-]+$") },
            ["draftRequested"] = new JsonObject { ["type"] = "boolean" }
        });
    }

    private static void AddInvocation(JsonObject definitions)
    {
        definitions["invocation"] = ObjectSchema(["commandFamily", "operation", "mode"], new()
        {
            ["commandFamily"] = Enum(Families.Append("cli")),
            ["operation"] = Enum(Operations.Append("help").Append("version").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)),
            ["mode"] = Enum(["machine"])
        });
        definitions["help"] = ObjectSchema(["scope", "commandPath", "commands", "options"], new()
        {
            ["scope"] = Enum(["root", "branch", "leaf"]),
            ["commandPath"] = new JsonObject
            {
                ["type"] = "array",
                ["maxItems"] = 2,
                ["items"] = String(minimum: 1, maximum: 64, "^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$")
            },
            ["commands"] = new JsonObject
            {
                ["type"] = "array",
                ["maxItems"] = 32,
                ["uniqueItems"] = true,
                ["items"] = String(minimum: 1, maximum: 64, "^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$")
            },
            ["options"] = BoundedArray("helpOption", 64)
        });
        definitions["helpOption"] = ObjectSchema(["name", "requiresValue", "repeatable"], new()
        {
            ["name"] = String(minimum: 3, maximum: 64, "^--[a-z][a-z0-9]*(?:-[a-z0-9]+)*$"),
            ["requiresValue"] = new JsonObject { ["type"] = "boolean" },
            ["repeatable"] = new JsonObject { ["type"] = "boolean" }
        });
    }

    private static void AddDiagnostics(JsonObject definitions)
    {
        definitions["diagnostic"] = ObjectSchema(["code", "path", "severity"], new()
        {
            ["code"] = String(minimum: 1, maximum: 96, "^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$"),
            ["path"] = String(minimum: 0, maximum: 256, "^(?:/(?:[^~/\\x00-\\x1F\\x7F]|~[01])*)*$"),
            ["severity"] = Enum(["info", "warning", "error"]),
            ["line"] = Integer(minimum: 1, maximum: int.MaxValue),
            ["column"] = Integer(minimum: 1, maximum: int.MaxValue),
            ["byteOffset"] = Integer(minimum: 0, maximum: long.MaxValue),
            ["source"] = Ref("source"),
            ["correction"] = Ref("correction"),
            ["constraintId"] = String(minimum: 1, maximum: 64, "^[A-Za-z][A-Za-z0-9._-]*$"),
            ["targets"] = BoundedArray("correction", 16)
        });
        definitions["source"] = ObjectSchema(["schemaPath", "documentIndex", "startLine", "startColumn", "endLine", "endColumn"], new()
        {
            ["schemaPath"] = String(minimum: 0, maximum: 256, "^(?:/(?:[^~/\\x00-\\x1F\\x7F]|~[01])*)*$"),
            ["documentIndex"] = Integer(minimum: 0, maximum: int.MaxValue),
            ["startLine"] = Integer(minimum: 1, maximum: int.MaxValue),
            ["startColumn"] = Integer(minimum: 1, maximum: int.MaxValue),
            ["endLine"] = Integer(minimum: 1, maximum: int.MaxValue),
            ["endColumn"] = Integer(minimum: 1, maximum: int.MaxValue)
        });
        definitions["correction"] = ObjectSchema(["inputRevision", "fieldId", "segments"], new()
        {
            ["inputRevision"] = Integer(minimum: 0, maximum: long.MaxValue),
            ["fieldId"] = String(minimum: 0, maximum: 128, "^(?:[A-Za-z][A-Za-z0-9._-]*)?$"),
            ["segments"] = BoundedArray("correctionSegment", 32)
        });
        definitions["correctionSegment"] = ObjectSchema(["kind"], new()
        {
            ["kind"] = Enum(["property", "arrayRow", "mapEntry"]),
            ["propertyName"] = String(minimum: 0, maximum: 65536, "^[\\s\\S]*$"),
            ["index"] = Integer(minimum: 0, maximum: 4095)
        });
    }

    private static void AddSchemaExport(JsonObject definitions)
    {
        definitions["schema"] = ObjectSchema(["kind", "id", "digest", "profile", "authoringContractVersion",
            "runtimeSchemaVersion", "answerContractVersion", "capabilities", "document"], new()
            {
                ["kind"] = Enum(["answers", "authoring", "command", "fixtures", "runtime", "store-curation"]),
                ["id"] = Enum([
                    "urn:islamu:configurator:answers:v0.0.1",
                    "urn:islamu:configurator:authoring:v0.0.1",
                    SchemaId,
                    Configurator.Core.Definitions.Authoring.DefinitionFixtureDocument.SchemaId,
                    "urn:islamu:configurator:setup-definition:v0.0.1",
                    CliDiscoveryHandlers.StoreCurationSchemaId
                ]),
                ["digest"] = String(minimum: null, maximum: null, "^[0-9a-f]{64}$"),
                ["profile"] = new JsonObject { ["const"] = "bounded-v0.0.1" },
                ["authoringContractVersion"] = new JsonObject { ["const"] = ConfiguratorVersion.Current },
                ["runtimeSchemaVersion"] = new JsonObject { ["const"] = ConfiguratorVersion.Current },
                ["answerContractVersion"] = new JsonObject { ["const"] = ConfiguratorVersion.Current },
                ["capabilities"] = new JsonObject
                {
                    ["type"] = "array",
                    ["maxItems"] = 64,
                    ["uniqueItems"] = true,
                    ["items"] = Enum(Configurator.Core.Definitions.DefinitionProfile.Capabilities)
                },
                ["document"] = new JsonObject
                {
                    ["type"] = "object",
                    ["$ref"] = "https://json-schema.org/draft/2020-12/schema"
                }
            });
    }

    private static void AddCatalogAndInfo(JsonObject definitions)
    {
        definitions["schemaDescriptor"] = ObjectSchema(["kind", "id", "fileName", "digest"], new()
        {
            ["kind"] = Enum(["answers", "authoring", "command", "fixtures", "runtime", "store-curation"]),
            ["id"] = Enum([
                "urn:islamu:configurator:answers:v0.0.1",
                "urn:islamu:configurator:authoring:v0.0.1",
                SchemaId,
                Configurator.Core.Definitions.Authoring.DefinitionFixtureDocument.SchemaId,
                "urn:islamu:configurator:setup-definition:v0.0.1",
                CliDiscoveryHandlers.StoreCurationSchemaId
            ]),
            ["fileName"] = String(minimum: 1, maximum: 128, "^[a-z0-9][a-z0-9.-]*\\.schema\\.json$"),
            ["digest"] = String(minimum: null, maximum: null, "^[0-9a-f]{64}$")
        });
        definitions["schemaCatalog"] = ObjectSchema(["schemas"], new()
        {
            ["schemas"] = BoundedArray("schemaDescriptor", 16)
        });
        definitions["info"] = ObjectSchema(["application", "version", "profile", "authoringContractVersion",
            "runtimeSchemaVersion", "answerContractVersion", "fixtureContractVersion", "commandEnvelopeVersion",
            "protectedWriteAvailable", "schemas", "capabilities"], new()
            {
                ["application"] = new JsonObject { ["const"] = CliExecutableMarker.ExecutableName },
                ["version"] = String(minimum: 1, maximum: 128, "^[^\\s\\x00-\\x1F\\x7F]+$"),
                ["profile"] = new JsonObject { ["const"] = "bounded-v0.0.1" },
                ["authoringContractVersion"] = new JsonObject { ["const"] = ConfiguratorVersion.Current },
                ["runtimeSchemaVersion"] = new JsonObject { ["const"] = ConfiguratorVersion.Current },
                ["answerContractVersion"] = new JsonObject { ["const"] = ConfiguratorVersion.Current },
                ["fixtureContractVersion"] = new JsonObject { ["const"] = ConfiguratorVersion.Current },
                ["commandEnvelopeVersion"] = new JsonObject { ["const"] = EnvelopeVersion },
                ["protectedWriteAvailable"] = new JsonObject { ["type"] = "boolean" },
                ["schemas"] = BoundedArray("schemaDescriptor", 16),
                ["capabilities"] = new JsonObject
                {
                    ["type"] = "array",
                    ["maxItems"] = 64,
                    ["uniqueItems"] = true,
                    ["items"] = Enum(Configurator.Core.Definitions.DefinitionProfile.Capabilities)
                }
            });
    }

    private static void ConstrainDiagnostics(JsonObject definitions)
    {
        definitions["diagnostic"]!["not"] = new JsonObject { ["required"] = Array(["source", "correction"]) };
        definitions["correctionSegment"]!["oneOf"] = new JsonArray(
            new JsonObject
            {
                ["properties"] = new JsonObject { ["kind"] = new JsonObject { ["const"] = "property" } },
                ["required"] = Array(["propertyName"]),
                ["not"] = new JsonObject { ["required"] = Array(["index"]) }
            },
            new JsonObject
            {
                ["properties"] = new JsonObject { ["kind"] = Enum(["arrayRow", "mapEntry"]) },
                ["required"] = Array(["index"]),
                ["not"] = new JsonObject { ["required"] = Array(["propertyName"]) }
            });
    }

    private static void ConstrainSchemaIds(JsonObject definitions)
    {
        definitions["schema"]!["oneOf"] = new JsonArray(new[]
        {
            ("answers", "urn:islamu:configurator:answers:v0.0.1"),
            ("authoring", "urn:islamu:configurator:authoring:v0.0.1"),
            ("command", SchemaId),
            ("fixtures", Configurator.Core.Definitions.Authoring.DefinitionFixtureDocument.SchemaId),
            ("runtime", "urn:islamu:configurator:setup-definition:v0.0.1"),
            ("store-curation", CliDiscoveryHandlers.StoreCurationSchemaId)
        }.Select(pair => (JsonNode?)new JsonObject
        {
            ["properties"] = new JsonObject
            {
                ["kind"] = new JsonObject { ["const"] = pair.Item1 },
                ["id"] = new JsonObject { ["const"] = pair.Item2 }
            }
        }).ToArray());
    }
}
