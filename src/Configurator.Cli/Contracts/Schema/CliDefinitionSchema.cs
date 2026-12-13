using System.Text.Json.Nodes;
using static Configurator.Cli.CliCommandSchemaMetadata;

namespace Configurator.Cli.Contracts.Schema;

internal static class CliDefinitionSchema
{
    internal static void AddTo(JsonObject definitions)
    {
        AddFieldDescription(definitions);
        AddDefinitionDescription(definitions);
        AddArtifact(definitions);
        AddRevisionDiff(definitions);
        AddFixtures(definitions);
        AddEnvironmentReport(definitions);
    }

    private static void AddFieldDescription(JsonObject definitions)
    {
        definitions["fieldDescription"] = ObjectSchema(["id", "schemaPointer", "kind", "nullable", "required", "sensitivity",
            "detail", "policyDeclared", "conditionalActivation", "conditionalRequirement", "hasChoices", "outputReach"], new()
            {
                ["id"] = String(minimum: 1, maximum: 128, "^[A-Za-z][A-Za-z0-9._-]*$"),
                ["schemaPointer"] = String(minimum: 1, maximum: 256, "^(?:/(?:[^~/\\x00-\\x1F\\x7F]|~[01])*)+$"),
                ["kind"] = Enum(["string", "boolean", "integer", "number", "object", "array"]),
                ["nullable"] = new JsonObject { ["type"] = "boolean" },
                ["required"] = new JsonObject { ["type"] = "boolean" },
                ["sensitivity"] = Enum(["public", "sensitive", "secret"]),
                ["detail"] = Enum(["basic", "standard", "advanced"]),
                ["policyDeclared"] = new JsonObject { ["type"] = "boolean" },
                ["acquisition"] = Enum(["local", "existing", "issuer"]),
                ["conditionalActivation"] = new JsonObject { ["type"] = "boolean" },
                ["conditionalRequirement"] = new JsonObject { ["type"] = "boolean" },
                ["hasChoices"] = new JsonObject { ["type"] = "boolean" },
                ["outputReach"] = Enum(["never", "conditional", "always"])
            });
    }

    private static void AddDefinitionDescription(JsonObject definitions)
    {
        definitions["definitionDescription"] = ObjectSchema(["familyId", "revision", "definitionDigest", "applicationId",
            "profile", "requiredCapabilities", "artifactIds", "locales", "applicationVersions", "entryPoints",
            "offset", "limit", "total", "retainedCount", "returnedCount", "terminal", "nextOffset", "digest", "fields"], new()
            {
                ["familyId"] = String(minimum: 36, maximum: 36, "^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$"),
                ["revision"] = Integer(minimum: 1, maximum: long.MaxValue),
                ["definitionDigest"] = String(minimum: null, maximum: null, "^[0-9a-f]{64}$"),
                ["applicationId"] = String(minimum: 1, maximum: 256, "^[^\\x00-\\x1F\\x7F]+$"),
                ["profile"] = new JsonObject { ["const"] = "bounded-v0.0.1" },
                ["requiredCapabilities"] = new JsonObject
                {
                    ["type"] = "array",
                    ["maxItems"] = 64,
                    ["uniqueItems"] = true,
                    ["items"] = Enum(Configurator.Core.Definitions.DefinitionProfile.Capabilities)
                },
                ["artifactIds"] = new JsonObject
                {
                    ["type"] = "array",
                    ["maxItems"] = 64,
                    ["items"] = String(minimum: 1, maximum: 128, "^[A-Za-z0-9._-]+$")
                },
                ["locales"] = TextArray(),
                ["applicationVersions"] = TextArray(),
                ["entryPoints"] = TextArray(),
                ["offset"] = Integer(minimum: 0, maximum: int.MaxValue),
                ["limit"] = Integer(minimum: 1, maximum: 16),
                ["total"] = Integer(minimum: 0, maximum: int.MaxValue),
                ["retainedCount"] = Integer(minimum: 0, maximum: int.MaxValue),
                ["returnedCount"] = Integer(minimum: 0, maximum: 16),
                ["terminal"] = new JsonObject { ["type"] = "boolean" },
                ["nextOffset"] = new JsonObject { ["oneOf"] = new JsonArray(Integer(minimum: 0, maximum: int.MaxValue), new JsonObject { ["type"] = "null" }) },
                ["digest"] = String(minimum: null, maximum: null, "^[0-9a-f]{64}$"),
                ["tag"] = String(minimum: 1, maximum: Configurator.Core.Definitions.DefinitionTags.MaximumLength,
                    Configurator.Core.Definitions.DefinitionTags.Pattern),
                ["fields"] = BoundedArray("fieldDescription", 16)
            });
        definitions["definitionDescription"]!["oneOf"] = JsonNode.Parse("""
            [{"properties":{"terminal":{"const":true},"nextOffset":{"type":"null"}}},
             {"properties":{"terminal":{"const":false},"nextOffset":{"type":"integer","minimum":1,"maximum":2147483647},
               "returnedCount":{"type":"integer","minimum":1,"maximum":16}}}]
            """);
    }

    private static JsonObject TextArray() => new()
    {
        ["type"] = "array",
        ["maxItems"] = 128,
        ["items"] = String(minimum: 1, maximum: 128, "^[^\\x00-\\x1F\\x7F]+$")
    };

    private static void AddArtifact(JsonObject definitions)
    {
        definitions["artifact"] = ObjectSchema(["id", "kind", "mediaType", "sensitivity", "pathIntent", "writeStatus", "installation", "verification"], new()
        {
            ["id"] = String(minimum: 1, maximum: 128, "^[A-Za-z][A-Za-z0-9._-]*$"),
            ["kind"] = Enum(["catalogue", "definition-artifact", "answer-snapshot", "generated-password", "doctor-report", "authoring-source", "compiled-definition", "logical-id-map", "answer-schema", "schema-document", "encrypted-profile", "comparison-profile"]),
            ["mediaType"] = String(minimum: 1, maximum: 128, "^[a-z0-9][a-z0-9.+-]*/[a-z0-9][a-z0-9.+-]*(?:;v=[a-z0-9.-]+)?$"),
            ["digest"] = String(minimum: null, maximum: null, "^[0-9a-f]{64}$"),
            ["sensitivity"] = Enum(["public", "restricted"]),
            ["pathIntent"] = Enum(["none", "input", "output", "stdout"]),
            ["writeStatus"] = Enum(["none", "planned", "written", "not-attempted",
                "conflict", "blocked", "failed", "unknown"]),
            ["installation"] = Enum(["not-applicable", "not-attempted", "not-established", "established", "unknown"]),
            ["verification"] = Enum(["not-applicable", "not-attempted", "succeeded", "failed", "unknown"]),
            ["completeness"] = Enum(["complete", "deferred"]),
            ["deferredFieldCount"] = Integer(minimum: 0, maximum: 4096)
        });
    }

    private static void AddRevisionDiff(JsonObject definitions)
    {
        definitions["revisionChange"] = ObjectSchema(["impact", "category", "schemaPath"], new()
        {
            ["impact"] = Enum(["behavioral", "display-only"]),
            ["category"] = String(minimum: 1, maximum: 64, "^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$"),
            ["schemaPath"] = String(minimum: 0, maximum: 256, "^(?:/(?:[^~/\\x00-\\x1F\\x7F]|~[01])*)*$"),
            ["detail"] = String(minimum: 1, maximum: 96, "^[^\\x00-\\x1F\\x7F]+$")
        });
        definitions["revisionDiff"] = ObjectSchema(["baselineFamilyId", "baselineRevision", "baselineDigest",
            "candidateFamilyId", "candidateRevision", "candidateDigest", "sameFamily", "canonicalIdentical",
            "hasBehavioralChanges", "hasDisplayOnlyChanges", "behavioralCount", "displayOnlyCount",
            "totalChanges", "truncated", "changes"], new()
            {
                ["baselineFamilyId"] = String(minimum: 36, maximum: 36, "^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$"),
                ["baselineRevision"] = Integer(minimum: 1, maximum: long.MaxValue),
                ["baselineDigest"] = String(minimum: null, maximum: null, "^[0-9a-f]{64}$"),
                ["candidateFamilyId"] = String(minimum: 36, maximum: 36, "^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$"),
                ["candidateRevision"] = Integer(minimum: 1, maximum: long.MaxValue),
                ["candidateDigest"] = String(minimum: null, maximum: null, "^[0-9a-f]{64}$"),
                ["sameFamily"] = new JsonObject { ["type"] = "boolean" },
                ["canonicalIdentical"] = new JsonObject { ["type"] = "boolean" },
                ["hasBehavioralChanges"] = new JsonObject { ["type"] = "boolean" },
                ["hasDisplayOnlyChanges"] = new JsonObject { ["type"] = "boolean" },
                ["behavioralCount"] = Integer(minimum: 0, maximum: int.MaxValue),
                ["displayOnlyCount"] = Integer(minimum: 0, maximum: int.MaxValue),
                ["totalChanges"] = Integer(minimum: 0, maximum: int.MaxValue),
                ["truncated"] = new JsonObject { ["type"] = "boolean" },
                ["changes"] = BoundedArray("revisionChange", 256)
            });
    }

    private static void AddFixtures(JsonObject definitions)
    {
        definitions["fixtureCase"] = ObjectSchema(["caseId", "kind", "outcome", "expectedRefusal",
            "observedDiagnosticCodes", "observedArtifactIds"], new()
            {
                ["caseId"] = String(minimum: 1, maximum: 128, "^[A-Za-z0-9._-]+$"),
                ["kind"] = Enum(["prepare", "import"]),
                ["outcome"] = Enum(["passed", "passed-expected-refusal", "failed"]),
                ["expectedRefusal"] = new JsonObject { ["type"] = "boolean" },
                ["failureCode"] = String(minimum: 1, maximum: 96, "^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$"),
                ["observedDiagnosticCodes"] = new JsonObject
                {
                    ["type"] = "array",
                    ["maxItems"] = 32,
                    ["items"] = String(minimum: 1, maximum: 96, "^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$")
                },
                ["observedArtifactIds"] = new JsonObject
                {
                    ["type"] = "array",
                    ["maxItems"] = 64,
                    ["items"] = String(minimum: 1, maximum: 128, "^[A-Za-z][A-Za-z0-9._-]*$")
                }
            });
        definitions["fixtureReport"] = ObjectSchema(["definitionDigest", "fixtureDigest", "engineVersion", "scope",
            "claimBoundary", "passed", "totalCases", "passedCases", "failedCases", "expectedRefusalCases", "cases"], new()
            {
                ["definitionDigest"] = String(minimum: null, maximum: null, "^[0-9a-f]{64}$"),
                ["fixtureDigest"] = String(minimum: null, maximum: null, "^[0-9a-f]{64}$"),
                ["engineVersion"] = String(minimum: 1, maximum: 64, "^[^\\x00-\\x1F\\x7F]+$"),
                ["scope"] = String(minimum: 1, maximum: 96, "^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$"),
                ["claimBoundary"] = String(minimum: 1, maximum: 256, "^[^\\x00-\\x1F\\x7F]+$"),
                ["passed"] = new JsonObject { ["type"] = "boolean" },
                ["totalCases"] = Integer(minimum: 0, maximum: 64),
                ["passedCases"] = Integer(minimum: 0, maximum: 64),
                ["failedCases"] = Integer(minimum: 0, maximum: 64),
                ["expectedRefusalCases"] = Integer(minimum: 0, maximum: 64),
                ["cases"] = BoundedArray("fixtureCase", 64)
            });
    }

    private static void AddEnvironmentReport(JsonObject definitions)
    {
        definitions["envSchemaReport"] = ObjectSchema(["dialect", "transformations"], new()
        {
            ["dialect"] = Enum(["docker-run", "compose"]),
            ["transformations"] = BoundedArray("envSchemaTransformation", 4096)
        });
        definitions["envSchemaTransformation"] = ObjectSchema(["code", "classification", "location", "origin"], new()
        {
            ["code"] = String(minimum: 1, maximum: 96, "^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$"),
            ["classification"] = Enum(["retained", "converted", "advisory", "discarded", "unsupported"]),
            ["location"] = String(minimum: 1, maximum: 17, "^/(?:header|items/[1-9][0-9]{0,9})$"),
            ["origin"] = Ref("envSchemaOrigin")
        });
        definitions["envSchemaOrigin"] = ObjectSchema(["documentOrdinal", "line", "column", "endColumn"], new()
        {
            ["documentOrdinal"] = Integer(minimum: 0, maximum: 0),
            ["line"] = Integer(minimum: 1, maximum: int.MaxValue),
            ["column"] = Integer(minimum: 1, maximum: int.MaxValue),
            ["endColumn"] = Integer(minimum: 2, maximum: int.MaxValue)
        });
    }
}
