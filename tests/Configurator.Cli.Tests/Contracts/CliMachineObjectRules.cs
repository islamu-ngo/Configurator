using System.Text.Json.Nodes;

namespace Configurator.Cli.Tests;

/// <summary>Independent member requirements shared by schema inspection and emitted receipt checks.</summary>
internal static class CliMachineObjectRules
{
    internal static IReadOnlyList<string> SourceCoordinates { get; } = ["startLine", "startColumn", "endLine", "endColumn"];
    private static readonly Dictionary<string, string[]> Required = new(StringComparer.Ordinal)
    {
        ["$"] = ["schemaVersion", "invocation", "status", "exitCategory", "exitCode", "dryRun", "completion", "preparation",
            "targetAcceptance", "cleanup", "delivery", "diagnosticsTotal", "diagnosticsOmitted", "detailDigest", "diagnostics", "artifacts", "coverage", "readiness"],
        ["$.invocation"] = ["commandFamily", "operation", "mode"],
        ["$.localOrigin"] = ["profile", "dialect", "losses", "uninitializedManualInputs", "artifactIds", "draftRequested"],
        ["$.localOrigin.losses[]"] = ["classification", "code", "count"],
        ["$.diagnostics[]"] = ["code", "path", "severity"],
        ["$.diagnostics[].source"] = ["schemaPath", "documentIndex", "startLine", "startColumn", "endLine", "endColumn"],
        ["$.diagnostics[].correction"] = ["inputRevision", "fieldId", "segments"],
        ["$.diagnostics[].correction.segments[]"] = ["kind"],
        ["$.schema"] = ["kind", "id", "digest", "profile", "authoringContractVersion", "runtimeSchemaVersion",
            "answerContractVersion", "capabilities", "document"],
        ["$.schemaCatalog"] = ["schemas"],
        ["$.schemaCatalog.schemas[]"] = ["kind", "id", "fileName", "digest"],
        ["$.info"] = ["application", "version", "profile", "authoringContractVersion", "runtimeSchemaVersion",
            "answerContractVersion", "fixtureContractVersion", "commandEnvelopeVersion", "protectedWriteAvailable", "schemas", "capabilities"],
        ["$.definitionDescription"] = ["familyId", "revision", "definitionDigest", "applicationId", "profile",
            "requiredCapabilities", "artifactIds", "locales", "applicationVersions", "entryPoints",
            "offset", "limit", "total", "retainedCount", "returnedCount", "terminal", "nextOffset", "digest", "fields"],
        ["$.definitionDescription.fields[]"] = ["id", "schemaPointer", "kind", "nullable", "required", "sensitivity",
            "detail", "policyDeclared", "conditionalActivation", "conditionalRequirement", "hasChoices", "outputReach"],
        ["$.revisionDiff"] = ["baselineFamilyId", "baselineRevision", "baselineDigest", "candidateFamilyId",
            "candidateRevision", "candidateDigest", "sameFamily", "canonicalIdentical", "hasBehavioralChanges",
            "hasDisplayOnlyChanges", "behavioralCount", "displayOnlyCount", "totalChanges", "truncated", "changes"],
        ["$.revisionDiff.changes[]"] = ["impact", "category", "schemaPath"],
        ["$.fixtureReport"] = ["definitionDigest", "fixtureDigest", "engineVersion", "scope", "claimBoundary",
            "passed", "totalCases", "passedCases", "failedCases", "expectedRefusalCases", "cases"],
        ["$.fixtureReport.cases[]"] = ["caseId", "kind", "outcome", "expectedRefusal",
            "observedDiagnosticCodes", "observedArtifactIds"],
        ["$.envSchemaReport"] = ["dialect", "transformations"],
        ["$.envSchemaReport.transformations[]"] = ["code", "classification", "location", "origin"],
        ["$.envSchemaReport.transformations[].origin"] = ["documentOrdinal", "line", "column", "endColumn"],
        ["$.artifacts[]"] = ["id", "kind", "mediaType", "sensitivity", "pathIntent", "writeStatus", "installation", "verification"],
        ["$.coverage"] = ["coveredCount", "missingCount", "detailDigest"],
        ["$.readiness"] = ["state", "missingCount", "blockedCount"],
        ["$.assessment"] = ["definitionDigest", "artifactId", "compatibility", "coverage", "inventory", "autofill", "retainedCount"],
        ["$.workflow"] = ["offset", "limit", "total", "digest", "optionCount", "nextActionCount", "suggestionCount",
            "items", "retainedCount", "returnedCount", "terminal", "nextOffset"],
        ["$.workflow.items[]"] = ["kind", "id", "schemaPointer", "conditional"],
        ["$.detail"] = ["kind", "offset", "limit", "retainedCount", "returnedCount", "nextOffset", "terminal", "digest", "diagnostics", "coverage", "findings"],
        ["$.detail.coverage[]"] = ["id", "state"],
        ["$.detail.findings[]"] = ["classification", "code"],
        ["$.detail.findings[].source"] = ["ordinals"],
        ["$.detail.findings[].schema"] = ["fieldId", "relativePath"],
        ["$.help"] = ["scope", "commandPath", "commands", "options"],
        ["$.help.options[]"] = ["name", "requiresValue", "repeatable"]
    };

    private static readonly Dictionary<string, string[]> Allowed = Required.ToDictionary(
        item => item.Key, item => item.Key switch
        {
            "$" => [.. item.Value, "authoringContractVersion", "runtimeSchemaVersion", "detail", "help", "schema", "schemaCatalog", "info", "definitionDescription", "revisionDiff", "fixtureReport", "envSchemaReport", "assessment", "workflow", "localOrigin"],
            "$.definitionDescription" => [.. item.Value, "tag"],
            "$.definitionDescription.fields[]" => [.. item.Value, "acquisition"],
            "$.revisionDiff.changes[]" => [.. item.Value, "detail"],
            "$.fixtureReport.cases[]" => [.. item.Value, "failureCode"],
            "$.workflow.items[]" => [.. item.Value, "optionId", "targetOption", "sourcePointer", "targetPointer", "priority", "artifactCount"],
            "$.assessment" or "$.detail" => [.. item.Value, "total"],
            "$.artifacts[]" => [.. item.Value, "digest", "completeness", "deferredFieldCount"],
            "$.detail.findings[]" => [.. item.Value, "source", "schema"],
            "$.diagnostics[]" => [.. item.Value, "line", "column", "byteOffset", "source", "correction", "constraintId", "targets"],
            "$.diagnostics[].correction.segments[]" => [.. item.Value, "propertyName", "index"],
            _ => item.Value
        },
        StringComparer.Ordinal);

    internal static void InspectSchemaObjects(JsonObject schema, List<string> errors)
    {
        var objects = new Dictionary<string, JsonObject>(StringComparer.Ordinal)
        {
            ["$"] = schema,
            ["$.invocation"] = schema["$defs"]!["invocation"]!.AsObject(),
            ["$.localOrigin"] = schema["$defs"]!["localOrigin"]!.AsObject(),
            ["$.localOrigin.losses[]"] = schema["$defs"]!["envSchemaLoss"]!.AsObject(),
            ["$.diagnostics[]"] = schema["$defs"]!["diagnostic"]!.AsObject(),
            ["$.diagnostics[].source"] = schema["$defs"]!["source"]!.AsObject(),
            ["$.diagnostics[].correction"] = schema["$defs"]!["correction"]!.AsObject(),
            ["$.diagnostics[].correction.segments[]"] = schema["$defs"]!["correctionSegment"]!.AsObject(),
            ["$.schema"] = schema["$defs"]!["schema"]!.AsObject(),
            ["$.schemaCatalog"] = schema["$defs"]!["schemaCatalog"]!.AsObject(),
            ["$.schemaCatalog.schemas[]"] = schema["$defs"]!["schemaDescriptor"]!.AsObject(),
            ["$.info"] = schema["$defs"]!["info"]!.AsObject(),
            ["$.definitionDescription"] = schema["$defs"]!["definitionDescription"]!.AsObject(),
            ["$.definitionDescription.fields[]"] = schema["$defs"]!["fieldDescription"]!.AsObject(),
            ["$.revisionDiff"] = schema["$defs"]!["revisionDiff"]!.AsObject(),
            ["$.revisionDiff.changes[]"] = schema["$defs"]!["revisionChange"]!.AsObject(),
            ["$.fixtureReport"] = schema["$defs"]!["fixtureReport"]!.AsObject(),
            ["$.fixtureReport.cases[]"] = schema["$defs"]!["fixtureCase"]!.AsObject(),
            ["$.envSchemaReport"] = schema["$defs"]!["envSchemaReport"]!.AsObject(),
            ["$.envSchemaReport.transformations[]"] = schema["$defs"]!["envSchemaTransformation"]!.AsObject(),
            ["$.envSchemaReport.transformations[].origin"] = schema["$defs"]!["envSchemaOrigin"]!.AsObject(),
            ["$.artifacts[]"] = schema["$defs"]!["artifact"]!.AsObject(),
            ["$.coverage"] = schema["$defs"]!["coverage"]!.AsObject(),
            ["$.readiness"] = schema["$defs"]!["readiness"]!.AsObject(),
            ["$.detail"] = schema["$defs"]!["detail"]!.AsObject(),
            ["$.assessment"] = schema["$defs"]!["assessment"]!.AsObject(),
            ["$.workflow"] = schema["$defs"]!["workflow"]!.AsObject(),
            ["$.workflow.items[]"] = schema["$defs"]!["workflowItem"]!.AsObject(),
            ["$.detail.findings[]"] = schema["$defs"]!["finding"]!.AsObject(),
            ["$.detail.findings[].source"] = schema["$defs"]!["findingSource"]!.AsObject(),
            ["$.detail.findings[].schema"] = schema["$defs"]!["findingSchema"]!.AsObject(),
            ["$.detail.coverage[]"] = schema["$defs"]!["coverageEntry"]!.AsObject(),
            ["$.help"] = schema["$defs"]!["help"]!.AsObject(),
            ["$.help.options[]"] = schema["$defs"]!["helpOption"]!.AsObject()
        };
        foreach ((string path, JsonObject obj) in objects)
        {
            if (!obj["required"]!.AsArray().Select(node => node!.GetValue<string>()).ToHashSet(StringComparer.Ordinal).SetEquals(Required[path])
                || !obj["properties"]!.AsObject().Select(property => property.Key).ToHashSet(StringComparer.Ordinal).SetEquals(Allowed[path]))
                errors.Add("schema-object-contract:" + path);
        }
    }

    internal static IEnumerable<JsonObject> ValidateItems(JsonArray items, string path, string errorCode, List<string> errors)
    {
        foreach (JsonNode? item in items)
        {
            if (item is not JsonObject obj)
            {
                errors.Add(errorCode);
                continue;
            }
            ValidateObject(obj, path, errors);
            yield return obj;
        }
    }

    internal static void ValidateObject(JsonObject obj, string path, List<string> errors)
    {
        if (!Required.TryGetValue(path, out string[]? required))
        {
            return;
        }
        if (required.Any(name => !obj.ContainsKey(name)))
        {
            errors.Add("machine-required:" + path);
        }
        if (obj.Any(property => !Allowed[path].Contains(property.Key, StringComparer.Ordinal)))
        {
            errors.Add("machine-additional-property:" + path);
        }
    }
}
