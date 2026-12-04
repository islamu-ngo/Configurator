using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Configurator.Cli.Tests;

internal static partial class CliMachineContractVerifier
{
    private const int MaximumOutputBytes = 65_536;
    private static readonly string[] SourceCoordinates = ["startLine", "startColumn", "endLine", "endColumn"];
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
    private static readonly string[] ForbiddenPublicNames =
    [
        "secret", "value", "message", "body", "content", "token", "password", "credential",
        "connection", "host", "url", "user", "tenant-target", "live", "apply", "exception"
    ];

    internal static JsonObject ParseSchema(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes[0] == 0xEF || bytes[^1] != (byte)'\n' || bytes.Contains((byte)'\r'))
        {
            throw new InvalidDataException("schema-bytes-not-deterministic");
        }
        return JsonNode.Parse(bytes)?.AsObject() ?? throw new InvalidDataException("schema-object-required");
    }

    internal static IReadOnlyList<string> InspectSchema(JsonObject schema)
    {
        var errors = new List<string>();
        if (schema["$id"]?.GetValue<string>() != "urn:islamu:configurator:cli:v0.0.1")
        {
            errors.Add("schema-id");
        }
        if (schema["_metadata"]?["generatedBy"]?.GetValue<string>() != "Configurator.CommandSchemaGenerator")
        {
            errors.Add("schema-metadata");
        }

        InspectNode(schema, "$", errors, new HashSet<JsonNode>(ReferenceEqualityComparer.Instance));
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
        if (schema["properties"]!["schemaVersion"]!["const"]!.GetValue<string>() != "islamu-configurator-command/v0.0.1"
            || schema["properties"]!["diagnostics"]!["maxItems"]!.GetValue<int>() != 16
            || schema["$defs"]!["detail"]!["properties"]!["diagnostics"]!["maxItems"]!.GetValue<int>() != 32
            || schema["$defs"]!["detail"]!["properties"]!["coverage"]!["maxItems"]!.GetValue<int>() != 32
            || schema["$defs"]!["detail"]!["properties"]!["findings"]!["maxItems"]!.GetValue<int>() != 32
            || schema["$defs"]!["detail"]!["properties"]!["offset"]!["maximum"]!.GetValue<int>() != 4096)
            errors.Add("schema-response-bounds");
        if (!JsonNode.DeepEquals(schema["$defs"]!["assessment"]!["oneOf"], JsonNode.Parse("""
            [{"properties":{"inventory":{"const":"complete"}},"required":["total"]},
             {"properties":{"inventory":{"const":"stopped"}},"not":{"required":["total"]}}]
            """))
            || !JsonNode.DeepEquals(schema["$defs"]!["detail"]!["oneOf"], JsonNode.Parse("""
            [{"properties":{"terminal":{"const":true},"nextOffset":{"type":"null"}}},
             {"properties":{"terminal":{"const":false},"nextOffset":{"type":"integer","minimum":1,"maximum":4096},
               "returnedCount":{"type":"integer","minimum":1,"maximum":32}}}]
            """)))
            errors.Add("schema-inventory-continuation");
        InspectStructuredFields(schema, errors);
        if (!schema["properties"]!["exitCode"]!["enum"]!.AsArray().Select(node => node!.GetValue<int>()).ToHashSet()
            .SetEquals(CliContractSpecification.ExitCodes.Values))
            errors.Add("schema-exit-vocabulary");
        JsonObject artifactProperties = schema["$defs"]!["artifact"]!["properties"]!.AsObject();
        if (artifactProperties["installation"]?["enum"] is not JsonArray installationValues
            || !installationValues.Select(node => node!.GetValue<string>())
                .ToHashSet(StringComparer.Ordinal).SetEquals(CliContractSpecification.InstallationStates)
            || artifactProperties["verification"]?["enum"] is not JsonArray verificationValues
            || !verificationValues.Select(node => node!.GetValue<string>())
                .ToHashSet(StringComparer.Ordinal).SetEquals(CliContractSpecification.VerificationStates))
            errors.Add("schema-publication-vocabulary");
        JsonObject help = schema["$defs"]!["help"]!["properties"]!.AsObject();
        JsonObject helpOption = schema["$defs"]!["helpOption"]!["properties"]!.AsObject();
        if (schema["properties"]!["help"]?["$ref"]?.GetValue<string>() != "#/$defs/help"
            || help["commandPath"]?["maxItems"]?.GetValue<int>() != 2
            || help["commands"]?["maxItems"]?.GetValue<int>() != 32
            || help["options"]?["maxItems"]?.GetValue<int>() != 64
            || help["options"]?["items"]?["$ref"]?.GetValue<string>() != "#/$defs/helpOption"
            || helpOption["name"]?["maxLength"]?.GetValue<int>() != 64
            || helpOption["requiresValue"]?["type"]?.GetValue<string>() != "boolean"
            || helpOption["repeatable"]?["type"]?.GetValue<string>() != "boolean")
            errors.Add("schema-help-contract");
        if (!schema["$defs"]!["invocation"]!["properties"]!["commandFamily"]!["enum"]!.AsArray()
                .Select(node => node!.GetValue<string>()).ToHashSet(StringComparer.Ordinal)
                .SetEquals(CliContractSpecification.Operations.Keys.Append("cli"))
            || !schema["$defs"]!["invocation"]!["properties"]!["operation"]!["enum"]!.AsArray()
                .Select(node => node!.GetValue<string>()).ToHashSet(StringComparer.Ordinal)
                .SetEquals(CliContractSpecification.Operations.Values.SelectMany(value => value).Append("help").Append("version")))
            errors.Add("schema-invocation-vocabulary");
        JsonArray commands = schema["_metadata"]!["commands"]!.AsArray();
        if (!commands.Select(command => command!["name"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal)
            .SetEquals(CliContractSpecification.Operations.Keys))
            errors.Add("schema-family-vocabulary");
        foreach (JsonNode? command in commands)
        {
            string family = command!["name"]!.GetValue<string>();
            if (!CliContractSpecification.Operations.TryGetValue(family, out IReadOnlySet<string>? expected)
                || !expected.SetEquals(command["operations"]!.AsArray()
                    .Select(operation => operation!["name"]!.GetValue<string>())))
                errors.Add("schema-operation-vocabulary");
        }
        return errors;
    }

    internal static IReadOnlyList<string> Validate(byte[] bytes)
    {
        var errors = new List<string>();
        if (bytes.Length == 0 || bytes.Length > MaximumOutputBytes || bytes[0] == 0xEF || bytes.Contains((byte)'\r')
            || bytes[^1] != (byte)'\n' || bytes.Count(value => value == (byte)'\n') != 1)
        {
            errors.Add("machine-framing");
        }
        if (bytes.Any(value => value is 0x1B or 0x7F || (value < 0x20 && value is not 0x0A)))
        {
            errors.Add("machine-control");
        }

        JsonObject? root;
        try
        {
            root = JsonNode.Parse(bytes, documentOptions: new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 64
            })?.AsObject();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            errors.Add("machine-single-object");
            return errors;
        }
        if (root is null)
        {
            return [.. errors, "machine-object-required"];
        }

        try
        {
            ValidateObject(root, "$", errors);
            ValidateInvocation(root["invocation"] as JsonObject, errors);
            ValidateStatus(root, errors);
            bool local = root.ContainsKey("localOrigin");
            if (local)
            {
                if (root["localOrigin"] is not JsonObject origin || origin["profile"]?.GetValue<string>() != "env-spec"
                    || origin["dialect"]?.GetValue<string>() is not ("compose" or "docker-run")
                    || origin["losses"] is not JsonArray losses || origin["uninitializedManualInputs"]?.GetValue<int>() < 0
                    || root["artifacts"]!.AsArray().OfType<JsonObject>().Any(a => a.ContainsKey("digest")))
                    errors.Add("machine-local-origin-invalid");
                else
                {
                    ValidateObject(origin, "$.localOrigin", errors);
                    foreach (var loss in losses.OfType<JsonObject>()) ValidateObject(loss, "$.localOrigin.losses[]", errors);
                }
            }
            bool compilerHandshake = !local && root["invocation"]?["commandFamily"]?.GetValue<string>() == "definition"
                && root["invocation"]?["operation"]?.GetValue<string>() is "check" or "build" or "lint"
                && root["exitCode"]?.GetValue<int>() == 0 && !root.ContainsKey("help");
            if (compilerHandshake ? root["authoringContractVersion"]?.GetValue<string>() != "0.0.1" || root["runtimeSchemaVersion"]?.GetValue<string>() != "0.0.1"
                : root.ContainsKey("authoringContractVersion") || root.ContainsKey("runtimeSchemaVersion"))
                errors.Add("machine-compiler-handshake");
            ValidateSchemaDiscovery(root, errors);
            ValidateDiagnostics(root["diagnostics"] as JsonArray, 16, errors);
            ValidateArtifacts(root["artifacts"] as JsonArray, errors);
            if (root["invocation"]?["commandFamily"]?.GetValue<string>() == "secret"
                && root["artifacts"] is JsonArray secretArtifacts
                && secretArtifacts.OfType<JsonObject>().Any(artifact => artifact.ContainsKey("digest")))
                errors.Add("machine-secret-artifact-digest");
            bool profileDigestForbidden = root["invocation"]?["commandFamily"]?.GetValue<string>() == "profile"
                && root["invocation"]?["operation"]?.GetValue<string>() is "list" or "adopt";
            if (profileDigestForbidden && root["artifacts"] is JsonArray profileArtifacts
                && profileArtifacts.OfType<JsonObject>().Any(artifact => artifact.ContainsKey("digest")))
                errors.Add("machine-profile-artifact-digest");
            if (root["invocation"]?["commandFamily"]?.GetValue<string>() != "secret"
                && !profileDigestForbidden && !local
                && root["artifacts"] is JsonArray ordinaryArtifacts
                && ordinaryArtifacts.OfType<JsonObject>().Any(artifact => !artifact.ContainsKey("digest")))
                errors.Add("machine-artifact-digest-required");
            ValidateCoverage(root["coverage"] as JsonObject, "$.coverage", errors);
            ValidateReadiness(root["readiness"] as JsonObject, "$.readiness", errors);
            ValidateSummary(root, errors);
            ValidateAssessment(root, errors);
            ValidateWorkflow(root, errors);
            if (root.ContainsKey("envSchemaReport")) ValidateEnvSchemaReport(root, errors);
            if (root.ContainsKey("detail")) ValidateDetail(root, errors);
            if (root.ContainsKey("help") || root["invocation"]?["operation"]?.GetValue<string>() == "help"
                && root["exitCode"]?.GetValue<int>() == 0) ValidateHelp(root, errors);
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException or OverflowException or ArgumentException)
        {
            errors.Add("machine-property-type");
        }
        return errors.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static void ValidateEnvSchemaReport(JsonObject root, List<string> errors)
    {
        if (root["invocation"]?["commandFamily"]?.GetValue<string>() != "definition"
            || root["invocation"]?["operation"]?.GetValue<string>() != "init" || root.ContainsKey("help")
            || root["envSchemaReport"] is not JsonObject report
            || report["dialect"]?.GetValue<string>() is not ("docker-run" or "compose")
            || report["transformations"] is not JsonArray rows || rows.Count > 4096)
        {
            errors.Add("machine-env-schema-report");
            return;
        }
        ValidateObject(report, "$.envSchemaReport", errors);
        foreach (JsonNode? item in rows)
        {
            if (item is not JsonObject row || row["origin"] is not JsonObject origin)
            {
                errors.Add("machine-env-schema-transformation");
                continue;
            }
            ValidateObject(row, "$.envSchemaReport.transformations[]", errors);
            ValidateObject(origin, "$.envSchemaReport.transformations[].origin", errors);
            string? code = row["code"]?.GetValue<string>();
            string? location = row["location"]?.GetValue<string>();
            if (code is not { Length: > 0 and <= 96 } || !CodePattern().IsMatch(code)
                || location is null || location != "/header" && (!location.StartsWith("/items/", StringComparison.Ordinal)
                    || !int.TryParse(location.AsSpan(7), System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out int itemOrdinal)
                    || itemOrdinal < 1 || location[7] == '0')
                || row["classification"]?.GetValue<string>() is not ("retained" or "converted" or "advisory" or "discarded" or "unsupported")
                || !IsInteger(origin["documentOrdinal"], 0, 0)
                || !IsInteger(origin["line"], 1, int.MaxValue) || !IsInteger(origin["column"], 1, int.MaxValue)
                || !IsInteger(origin["endColumn"], 2, int.MaxValue)
                || origin["endColumn"]!.GetValue<int>() <= origin["column"]!.GetValue<int>())
                errors.Add("machine-env-schema-transformation");
        }
    }

    private static void ValidateWorkflow(JsonObject root, List<string> errors)
    {
        bool expected = root["invocation"]?["commandFamily"]?.GetValue<string>() == "definition"
            && root["invocation"]?["operation"]?.GetValue<string>() == "inspect"
            && root["exitCode"]?.GetValue<int>() == 0 && !root.ContainsKey("help");
        if (root["workflow"] is not JsonObject page)
        {
            if (expected) errors.Add("machine-workflow-required");
            return;
        }
        if (!expected) errors.Add("machine-workflow-unexpected");
        ValidateObject(page, "$.workflow", errors);
        if (page["items"] is not JsonArray items || items.Count > 32)
        {
            errors.Add("machine-workflow-items");
            return;
        }
        int offset = page["offset"]!.GetValue<int>(), count = items.Count, total = page["total"]!.GetValue<int>();
        long next = (long)offset + count;
        bool terminal = next == total;
        if (offset < 0 || offset > total || next > total
            || page["limit"]!.GetValue<int>() is < 1 or > 32 || count > page["limit"]!.GetValue<int>()
            || page["returnedCount"]!.GetValue<int>() != count || page["retainedCount"]!.GetValue<int>() != total
            || page["terminal"]!.GetValue<bool>() != terminal
            || (terminal ? page["nextOffset"] is not null : page["nextOffset"]?.GetValue<int>() != next || count == 0)
            || (long)page["optionCount"]!.GetValue<int>() + page["nextActionCount"]!.GetValue<int>()
                + page["suggestionCount"]!.GetValue<int>() != total
            || page["digest"]?.GetValue<string>() is not { Length: 64 } digest
            || digest.Any(character => !char.IsAsciiHexDigitLower(character))
            || Encoding.UTF8.GetByteCount(page.ToJsonString()) > 8192)
            errors.Add("machine-workflow-bounds");
        string? previous = null;
        foreach (JsonObject item in items.OfType<JsonObject>())
        {
            ValidateObject(item, "$.workflow.items[]", errors);
            string id = item["id"]!.GetValue<string>();
            if (id != item["schemaPointer"]!.GetValue<string>() || !id.StartsWith('/')
                || previous is not null && StringComparer.Ordinal.Compare(previous, id) >= 0)
                errors.Add("machine-workflow-order");
            previous = id;
            string kind = item["kind"]!.GetValue<string>();
            string[] fields = kind switch
            {
                "option" => ["kind", "id", "schemaPointer", "conditional", "optionId", "sourcePointer", "artifactCount"],
                "next-action" => ["kind", "id", "schemaPointer", "conditional", "optionId", "targetOption", "priority"],
                "suggestion" => ["kind", "id", "schemaPointer", "conditional", "sourcePointer", "targetPointer"],
                _ => []
            };
            if (!item.Select(property => property.Key).ToHashSet(StringComparer.Ordinal).SetEquals(fields)
                || kind == "next-action" && item["priority"]!.GetValue<string>() is not ("recommended" or "available" or "optional"))
                errors.Add("machine-workflow-vocabulary");
        }
    }

    private static void InspectStructuredFields(JsonObject schema, List<string> errors)
    {
        JsonNode definitions = schema["$defs"]!;
        JsonNode source = definitions["source"]!["properties"]!;
        JsonNode correction = definitions["correction"]!["properties"]!;
        JsonNode segment = definitions["correctionSegment"]!["properties"]!;
        JsonNode discovery = definitions["schema"]!["properties"]!;
        if (source["schemaPath"]?["type"]?.GetValue<string>() != "string"
            || source["schemaPath"]?["maxLength"]?.GetValue<int>() != 256
            || source["schemaPath"]?["pattern"]?.GetValue<string>() != "^(?:/(?:[^~/\\x00-\\x1F\\x7F]|~[01])*)*$"
            || source["documentIndex"]?["type"]?.GetValue<string>() != "integer"
            || source["documentIndex"]?["minimum"]?.GetValue<int>() != 0
            || source["documentIndex"]?["maximum"]?.GetValue<int>() != int.MaxValue
            || SourceCoordinates.Any(name =>
                source[name]?["type"]?.GetValue<string>() != "integer"
                || source[name]?["minimum"]?.GetValue<int>() != 1
                || source[name]?["maximum"]?.GetValue<int>() != int.MaxValue)
            || definitions["diagnostic"]?["properties"]?["source"]?["$ref"]?.GetValue<string>() != "#/$defs/source"
            || !JsonNode.DeepEquals(definitions["diagnostic"]?["not"], JsonNode.Parse("""{"required":["source","correction"]}""")))
            errors.Add("schema-source-contract");
        if (definitions["diagnostic"]?["properties"]?["correction"]?["$ref"]?.GetValue<string>() != "#/$defs/correction"
            || correction["inputRevision"]?["type"]?.GetValue<string>() != "integer"
            || correction["inputRevision"]?["minimum"]?.GetValue<long>() != 0
            || correction["inputRevision"]?["maximum"]?.GetValue<long>() != long.MaxValue
            || correction["fieldId"]?["maxLength"]?.GetValue<int>() != 128
            || correction["fieldId"]?["type"]?.GetValue<string>() != "string"
            || correction["fieldId"]?["pattern"]?.GetValue<string>() != "^(?:[A-Za-z][A-Za-z0-9._-]*)?$"
            || correction["segments"]?["type"]?.GetValue<string>() != "array"
            || correction["segments"]?["maxItems"]?.GetValue<int>() != 32
            || correction["segments"]?["items"]?["$ref"]?.GetValue<string>() != "#/$defs/correctionSegment"
            || segment["propertyName"]?["maxLength"]?.GetValue<int>() != 65536
            || segment["propertyName"]?["type"]?.GetValue<string>() != "string"
            || segment["index"]?["type"]?.GetValue<string>() != "integer"
            || segment["index"]?["minimum"]?.GetValue<int>() != 0 || segment["index"]?["maximum"]?.GetValue<int>() != 4095
            || segment["kind"]?["enum"] is not JsonArray kinds
            || !kinds.Select(item => item!.GetValue<string>()).ToHashSet(StringComparer.Ordinal).SetEquals(["property", "arrayRow", "mapEntry"])
            || !JsonNode.DeepEquals(definitions["correctionSegment"]?["oneOf"], JsonNode.Parse("""
                [{"properties":{"kind":{"const":"property"}},"required":["propertyName"],"not":{"required":["index"]}},
                 {"properties":{"kind":{"enum":["arrayRow","mapEntry"]}},"required":["index"],"not":{"required":["propertyName"]}}]
                """)))
            errors.Add("schema-correction-contract");
        if (schema["properties"]?["schema"]?["$ref"]?.GetValue<string>() != "#/$defs/schema"
            || schema["properties"]?["authoringContractVersion"]?["const"]?.GetValue<string>() != "0.0.1"
            || schema["properties"]?["runtimeSchemaVersion"]?["const"]?.GetValue<string>() != "0.0.1"
            || discovery["profile"]?["const"]?.GetValue<string>() != "bounded-v0.0.1"
            || discovery["authoringContractVersion"]?["const"]?.GetValue<string>() != "0.0.1"
            || discovery["runtimeSchemaVersion"]?["const"]?.GetValue<string>() != "0.0.1"
            || discovery["answerContractVersion"]?["const"]?.GetValue<string>() != "0.0.1"
            || discovery["digest"]?["pattern"]?.GetValue<string>() != "^[0-9a-f]{64}$"
            || discovery["kind"]?["enum"] is not JsonArray schemaKinds
            || !schemaKinds.Select(item => item!.GetValue<string>()).ToHashSet(StringComparer.Ordinal).SetEquals(CliContractSpecification.SchemaIds.Keys)
            || discovery["id"]?["enum"] is not JsonArray ids
            || !ids.Select(item => item!.GetValue<string>()).ToHashSet(StringComparer.Ordinal).SetEquals(CliContractSpecification.SchemaIds.Values)
            || discovery["capabilities"]?["maxItems"]?.GetValue<int>() != 64
            || discovery["capabilities"]?["type"]?.GetValue<string>() != "array"
            || discovery["capabilities"]?["uniqueItems"]?.GetValue<bool>() != true
            || discovery["capabilities"]?["items"]?["enum"] is not JsonArray capabilities
            || !capabilities.Select(item => item!.GetValue<string>()).ToHashSet(StringComparer.Ordinal).SetEquals(CliContractSpecification.Capabilities)
            || discovery["document"]?["type"]?.GetValue<string>() != "object"
            || discovery["document"]?["$ref"]?.GetValue<string>() != "https://json-schema.org/draft/2020-12/schema")
            errors.Add("schema-discovery-contract");
        if (definitions["schema"]?["oneOf"] is not JsonArray identities || identities.Count != 6
            || identities.Any(identity => identity?["properties"]?["kind"]?["const"]?.GetValue<string>() is not { } kind
                || !CliContractSpecification.SchemaIds.TryGetValue(kind, out string? id)
                || identity["properties"]?["id"]?["const"]?.GetValue<string>() != id)
            || identities.Select(identity => identity!["properties"]!["kind"]!["const"]!.GetValue<string>())
                .Distinct(StringComparer.Ordinal).Count() != 6
            || schema["allOf"] is not JsonArray { Count: 13 })
            errors.Add("schema-discovery-operation");
        if (schema["allOf"] is not JsonArray gates || !gates.Any(gate => JsonNode.DeepEquals(gate, JsonNode.Parse("""
            {"if":{"required":["envSchemaReport"]},"then":{"properties":{
                "invocation":{"properties":{"commandFamily":{"const":"definition"},"operation":{"const":"init"}}}},
                "not":{"required":["help"]}}}
            """))))
            errors.Add("schema-env-schema-report-operation");
    }

    internal static byte[] GoodFixture()
    {
        const string digest = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        var root = new JsonObject
        {
            ["schemaVersion"] = "islamu-configurator-command/v0.0.1",
            ["invocation"] = new JsonObject { ["commandFamily"] = "artifact", ["operation"] = "validate", ["mode"] = "machine" },
            ["status"] = "success",
            ["exitCategory"] = "success",
            ["exitCode"] = 0,
            ["dryRun"] = true,
            ["completion"] = "completed",
            ["preparation"] = "ready",
            ["targetAcceptance"] = "unassessed",
            ["cleanup"] = "not-required",
            ["delivery"] = "attempt",
            ["diagnosticsTotal"] = 0,
            ["diagnosticsOmitted"] = 0,
            ["detailDigest"] = digest,
            ["diagnostics"] = new JsonArray(),
            ["artifacts"] = new JsonArray
            {
                new JsonObject
                {
                    ["id"] = "config",
                    ["kind"] = "definition-artifact",
                    ["mediaType"] = "application/json",
                    ["digest"] = digest,
                    ["sensitivity"] = "restricted",
                    ["pathIntent"] = "input",
                    ["writeStatus"] = "none",
                    ["installation"] = "not-applicable",
                    ["verification"] = "not-applicable"
                }
            },
            ["coverage"] = Coverage(digest),
            ["readiness"] = Readiness("ready")
        };
        return Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = false }) + "\n");
    }

    internal static byte[] Mutate(Action<JsonObject> mutation)
    {
        JsonObject root = JsonNode.Parse(GoodFixture())!.AsObject();
        mutation(root);
        return Encoding.UTF8.GetBytes(root.ToJsonString() + "\n");
    }

    private static JsonObject Coverage(string digest) => new()
    {
        ["coveredCount"] = 1,
        ["missingCount"] = 0,
        ["detailDigest"] = digest
    };

    private static JsonObject Readiness(string state) => new()
    {
        ["state"] = state,
        ["missingCount"] = 0,
        ["blockedCount"] = 0
    };

    private static void InspectNode(JsonNode node, string path, List<string> errors, HashSet<JsonNode> visited)
    {
        if (!visited.Add(node))
        {
            return;
        }
        if (node is JsonObject obj)
        {
            bool objectSchema = obj["type"]?.GetValue<string>() == "object";
            if (objectSchema && path != "$/$defs/schema.document" && obj["additionalProperties"]?.GetValue<bool>() != false)
            {
                errors.Add("schema-open-object:" + path);
            }
            bool arraySchema = obj["type"]?.GetValue<string>() == "array";
            if (arraySchema && obj["maxItems"] is null)
            {
                errors.Add("schema-unbounded-array:" + path);
            }
            bool stringSchema = obj["type"]?.GetValue<string>() == "string";
            if (stringSchema && obj["maxLength"] is null && obj["pattern"] is null && obj["enum"] is null && obj["const"] is null)
            {
                errors.Add("schema-unbounded-string:" + path);
            }
            if (obj["properties"] is JsonObject properties)
            {
                foreach ((string name, JsonNode? child) in properties)
                {
                    if (!(path == "$/$defs/helpOption" && name == "requiresValue")
                        && ForbiddenPublicNames.Any(forbidden => forbidden == "live" ? name.Equals(forbidden, StringComparison.OrdinalIgnoreCase)
                        : name.Contains(forbidden, StringComparison.OrdinalIgnoreCase)))
                    {
                        errors.Add("schema-forbidden-name:" + name);
                    }
                    if (child is not null)
                    {
                        InspectNode(child, path + "." + name, errors, visited);
                    }
                }
            }
            foreach ((string name, JsonNode? child) in obj)
            {
                if (name != "properties" && child is not null)
                {
                    InspectNode(child, path + "/" + name, errors, visited);
                }
            }
        }
        else if (node is JsonArray array)
        {
            foreach (JsonNode? child in array)
            {
                if (child is not null)
                {
                    InspectNode(child, path + "[]", errors, visited);
                }
            }
        }
    }

    private static void ValidateObject(JsonObject obj, string path, List<string> errors)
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

    private static void ValidateInvocation(JsonObject? invocation, List<string> errors)
    {
        if (invocation is null)
        {
            errors.Add("machine-invocation");
            return;
        }
        ValidateObject(invocation, "$.invocation", errors);
        string family = invocation["commandFamily"]?.GetValue<string>() ?? string.Empty;
        string operation = invocation["operation"]?.GetValue<string>() ?? string.Empty;
        string mode = invocation["mode"]?.GetValue<string>() ?? string.Empty;
        if (!CliContractSpecification.IsInvocation(family, operation) || mode != "machine")
        {
            errors.Add("machine-invocation-vocabulary");
        }
    }

    private static void ValidateHelp(JsonObject root, List<string> errors)
    {
        if (root["help"] is not JsonObject help)
        {
            errors.Add("machine-help-required");
            return;
        }
        ValidateObject(help, "$.help", errors);
        if (help["commandPath"] is not JsonArray path || help["commands"] is not JsonArray commands
            || help["options"] is not JsonArray options)
        {
            errors.Add("machine-help-shape");
            return;
        }
        string[] segments = path.Select(node => node?.GetValue<string>() ?? "").ToArray();
        string[] children = commands.Select(node => node?.GetValue<string>() ?? "").ToArray();
        if (segments.Length > 2 || children.Length > 32 || options.Count > 64
            || segments.Concat(children).Any(name => name.Length is < 1 or > 64 || !CodePattern().IsMatch(name))
            || children.Distinct(StringComparer.Ordinal).Count() != children.Length)
            errors.Add("machine-help-bounds");
        string family = root["invocation"]?["commandFamily"]?.GetValue<string>() ?? "";
        string operation = root["invocation"]?["operation"]?.GetValue<string>() ?? "";
        string scope = help["scope"]?.GetValue<string>() ?? "";
        bool identity = scope switch
        {
            "root" => family == "cli" && operation == "help" && segments.Length == 0 && options.Count == 0
                && children.ToHashSet(StringComparer.Ordinal).SetEquals(CliContractSpecification.Operations.Keys),
            "branch" => operation == "help" && family is not ("doctor" or "info") && segments.SequenceEqual([family]) && options.Count == 0
                && CliContractSpecification.Operations.TryGetValue(family, out IReadOnlySet<string>? operations)
                && operations.SetEquals(children),
            "leaf" => CliContractSpecification.Operations.TryGetValue(family, out IReadOnlySet<string>? operations)
                && operations.Contains(operation) && segments.SequenceEqual(family is "doctor" or "info" ? [family] : new[] { family, operation })
                && children.Length == 0 && options.Count > 0,
            _ => false
        };
        if (!identity) errors.Add("machine-help-identity");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonNode? node in options)
        {
            if (node is not JsonObject option)
            {
                errors.Add("machine-help-option");
                continue;
            }
            ValidateObject(option, "$.help.options[]", errors);
            string name = option["name"]?.GetValue<string>() ?? "";
            if (name.Length is < 3 or > 64 || !name.StartsWith("--", StringComparison.Ordinal)
                || !CodePattern().IsMatch(name[2..]) || !names.Add(name)
                || option["requiresValue"] is not JsonValue requiresValue || !requiresValue.TryGetValue<bool>(out _)
                || option["repeatable"] is not JsonValue repeatable || !repeatable.TryGetValue<bool>(out _))
                errors.Add("machine-help-option");
        }
        if (root["exitCode"]?.GetValue<int>() != 0 || root["artifacts"] is not JsonArray { Count: 0 }
            || root["preparation"] is not null || root["coverage"]?["coveredCount"]?.GetValue<int>() != 0
            || root["coverage"]?["missingCount"]?.GetValue<int>() != 0)
            errors.Add("machine-help-operation");
    }

    private static void ValidateStatus(JsonObject root, List<string> errors)
    {
        string status = root["status"]?.GetValue<string>() ?? string.Empty;
        string category = root["exitCategory"]?.GetValue<string>() ?? string.Empty;
        int code = root["exitCode"]?.GetValue<int>() ?? -1;
        if (status != category || !CliContractSpecification.ExitCodes.TryGetValue(category, out int expected) || code != expected)
        {
            errors.Add("machine-exit-mismatch");
        }
        if (root["schemaVersion"]?.GetValue<string>() != "islamu-configurator-command/v0.0.1")
        {
            errors.Add("machine-version");
        }
    }

    private static void ValidateDiagnostics(JsonArray? diagnostics, int maximum, List<string> errors)
    {
        if (diagnostics is null || diagnostics.Count > maximum)
        {
            errors.Add("machine-diagnostic-count");
            return;
        }
        foreach (JsonNode? node in diagnostics)
        {
            if (node is not JsonObject diagnostic)
            {
                errors.Add("machine-diagnostic-object");
                continue;
            }
            ValidateObject(diagnostic, "$.diagnostics[]", errors);
            string code = diagnostic["code"]?.GetValue<string>() ?? string.Empty;
            string path = diagnostic["path"]?.GetValue<string>() ?? string.Empty;
            string severity = diagnostic["severity"]?.GetValue<string>() ?? string.Empty;
            if (code.Length is < 1 or > 96 || !CodePattern().IsMatch(code)
                || diagnostic["path"] is not JsonValue || path.Length > 256 || !PathPattern().IsMatch(path)
                || severity is not ("info" or "warning" or "error"))
            {
                errors.Add("machine-diagnostic-shape");
            }
            if ((diagnostic.ContainsKey("line") && !IsInteger(diagnostic["line"], 1, int.MaxValue))
                || (diagnostic.ContainsKey("column") && !IsInteger(diagnostic["column"], 1, int.MaxValue))
                || (diagnostic.ContainsKey("byteOffset") && !IsInteger(diagnostic["byteOffset"], 0, long.MaxValue)))
                errors.Add("machine-diagnostic-location");
            if (diagnostic.ContainsKey("source") && diagnostic.ContainsKey("correction"))
                errors.Add("machine-diagnostic-location-kind");
            if (diagnostic.ContainsKey("source")) ValidateSource(diagnostic["source"], errors);
            if (diagnostic.ContainsKey("correction")) ValidateCorrection(diagnostic["correction"], errors);
            if (diagnostic.ContainsKey("constraintId") && (diagnostic["constraintId"] is not JsonValue id
                || !id.TryGetValue<string>(out string? rule) || rule.Length is < 1 or > 64 || !KeyPattern().IsMatch(rule)))
                errors.Add("machine-constraint-id");
            if (diagnostic.ContainsKey("targets"))
            {
                if (!diagnostic.ContainsKey("constraintId") || diagnostic["targets"] is not JsonArray { Count: > 0 and <= 16 } targets)
                    errors.Add("machine-constraint-targets");
                else
                    foreach (JsonNode? target in targets) ValidateCorrection(target, errors);
            }
        }
    }

    private static void ValidateSource(JsonNode? node, List<string> errors)
    {
        if (node is not JsonObject source)
        {
            errors.Add("machine-source-shape");
            return;
        }
        ValidateObject(source, "$.diagnostics[].source", errors);
        if (source["schemaPath"] is not JsonValue path || !path.TryGetValue<string>(out string? text)
            || text.Length > 256 || !PathPattern().IsMatch(text)
            || !IsInteger(source["documentIndex"], 0, int.MaxValue)
            || SourceCoordinates.Any(name => !IsInteger(source[name], 1, int.MaxValue)))
        {
            errors.Add("machine-source-shape");
            return;
        }
        int startLine = source["startLine"]!.GetValue<int>();
        int endLine = source["endLine"]!.GetValue<int>();
        if (endLine < startLine || endLine == startLine && source["endColumn"]!.GetValue<int>() < source["startColumn"]!.GetValue<int>())
            errors.Add("machine-source-order");
    }

    private static void ValidateCorrection(JsonNode? node, List<string> errors)
    {
        if (node is not JsonObject correction)
        {
            errors.Add("machine-correction-shape");
            return;
        }
        ValidateObject(correction, "$.diagnostics[].correction", errors);
        if (!IsInteger(correction["inputRevision"], 0, long.MaxValue)
            || correction["fieldId"] is not JsonValue fieldId || !fieldId.TryGetValue<string>(out string? id)
            || id.Length > 128 || id.Length > 0 && !KeyPattern().IsMatch(id)
            || correction["segments"] is not JsonArray segments || segments.Count > 32)
        {
            errors.Add("machine-correction-shape");
            return;
        }
        foreach (JsonNode? item in segments)
        {
            if (item is not JsonObject segment)
            {
                errors.Add("machine-correction-segment");
                continue;
            }
            ValidateObject(segment, "$.diagnostics[].correction.segments[]", errors);
            bool valid = segment["kind"]?.GetValue<string>() switch
            {
                "property" => !segment.ContainsKey("index") && segment["propertyName"] is JsonValue name
                    && name.TryGetValue<string>(out string? propertyName) && propertyName.Length <= 65536,
                "arrayRow" or "mapEntry" => !segment.ContainsKey("propertyName") && IsInteger(segment["index"], 0, 4095),
                _ => false
            };
            if (!valid) errors.Add("machine-correction-segment");
        }
    }

    private static void ValidateSchemaDiscovery(JsonObject root, List<string> errors)
    {
        bool expected = root["invocation"]?["commandFamily"]?.GetValue<string>() == "schema"
            && root["invocation"]?["operation"]?.GetValue<string>() == "export"
            && root["exitCode"]?.GetValue<int>() == 0 && !root.ContainsKey("help");
        if (!expected)
        {
            if (root.ContainsKey("schema")) errors.Add("machine-schema-operation");
            return;
        }
        if (root["schema"] is not JsonObject schema)
        {
            errors.Add("machine-schema-required");
            return;
        }
        ValidateObject(schema, "$.schema", errors);
        string kind = schema["kind"]?.GetValue<string>() ?? "";
        if (!CliContractSpecification.SchemaIds.TryGetValue(kind, out string? id)
            || schema["id"]?.GetValue<string>() != id || schema["profile"]?.GetValue<string>() != "bounded-v0.0.1"
            || schema["authoringContractVersion"]?.GetValue<string>() != "0.0.1" || schema["runtimeSchemaVersion"]?.GetValue<string>() != "0.0.1"
            || schema["answerContractVersion"]?.GetValue<string>() != "0.0.1"
            || !DigestPattern().IsMatch(schema["digest"]?.GetValue<string>() ?? ""))
            errors.Add("machine-schema-handshake");
        if (schema["capabilities"] is not JsonArray capabilities || capabilities.Count > 64
            || capabilities.Any(item => item is not JsonValue value || !value.TryGetValue<string>(out string? capability)
                || !CliContractSpecification.Capabilities.Contains(capability))
            || capabilities.Select(item => item!.GetValue<string>()).Distinct(StringComparer.Ordinal).Count() != capabilities.Count)
            errors.Add("machine-schema-capabilities");
        if (schema["document"] is not JsonObject document
            || (document.ContainsKey("$id") ? document["$id"]?.GetValue<string>() != id : kind != "store-curation")
            || document["$schema"]?.GetValue<string>() != "https://json-schema.org/draft/2020-12/schema")
            errors.Add("machine-schema-document");
        else
        {
            using var canonical = new MemoryStream();
            using (var writer = new Utf8JsonWriter(canonical))
                WriteCanonicalDocument(writer, document);
            if (schema["digest"]?.GetValue<string>() != Convert.ToHexStringLower(SHA256.HashData(canonical.ToArray())))
                errors.Add("machine-schema-digest");
        }
    }

    private static void WriteCanonicalDocument(Utf8JsonWriter writer, JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            writer.WriteStartObject();
            foreach ((string name, JsonNode? child) in obj.OrderBy(property => property.Key, StringComparer.Ordinal))
            {
                writer.WritePropertyName(name);
                WriteCanonicalDocument(writer, child);
            }
            writer.WriteEndObject();
        }
        else if (node is JsonArray array)
        {
            writer.WriteStartArray();
            foreach (JsonNode? child in array) WriteCanonicalDocument(writer, child);
            writer.WriteEndArray();
        }
        else if (node is null) writer.WriteNullValue();
        else node.WriteTo(writer);
    }

    private static void ValidateArtifacts(JsonArray? artifacts, List<string> errors)
    {
        if (artifacts is null || artifacts.Count > 64)
        {
            errors.Add("machine-artifact-count");
            return;
        }
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonNode? node in artifacts)
        {
            if (node is not JsonObject artifact)
            {
                errors.Add("machine-artifact-object");
                continue;
            }
            ValidateObject(artifact, "$.artifacts[]", errors);
            string id = artifact["id"]?.GetValue<string>() ?? string.Empty;
            string mediaType = artifact["mediaType"]?.GetValue<string>() ?? string.Empty;
            string installation = artifact["installation"]?.GetValue<string>() ?? string.Empty;
            string verification = artifact["verification"]?.GetValue<string>() ?? string.Empty;
            string writeStatus = artifact["writeStatus"]?.GetValue<string>() ?? string.Empty;
            if (id.Length is < 1 or > 128 || !KeyPattern().IsMatch(id) || !ids.Add(id)
                || artifact.ContainsKey("digest") && !DigestPattern().IsMatch(artifact["digest"]?.GetValue<string>() ?? string.Empty)
                || artifact["sensitivity"]?.GetValue<string>() is not ("public" or "restricted")
                || artifact["kind"]?.GetValue<string>() is not ("catalogue" or "definition-artifact" or "answer-snapshot" or "generated-password" or "doctor-report" or "authoring-source" or "compiled-definition" or "logical-id-map" or "answer-schema" or "encrypted-profile" or "comparison-profile")
                || mediaType.Length is < 1 or > 128 || !MediaTypePattern().IsMatch(mediaType)
                || artifact["pathIntent"]?.GetValue<string>() is not ("none" or "input" or "output" or "stdout")
                || writeStatus is not ("none" or "planned" or "written" or "not-attempted" or "conflict" or "blocked" or "failed" or "unknown")
                || !CliContractSpecification.InstallationStates.Contains(installation)
                || !CliContractSpecification.VerificationStates.Contains(verification))
            {
                errors.Add("machine-artifact-shape");
            }
            bool nativeOutput = artifact["pathIntent"]?.GetValue<string>() == "output"
                && artifact["kind"]?.GetValue<string>() is not ("authoring-source" or "compiled-definition" or "logical-id-map");
            bool consistent = installation switch
            {
                "not-applicable" => verification == "not-applicable" && !nativeOutput,
                "established" => nativeOutput && writeStatus == "written" && verification is "succeeded" or "failed",
                "not-established" => nativeOutput && verification == "not-attempted" && writeStatus is "conflict" or "blocked" or "failed",
                "not-attempted" => nativeOutput && verification == "not-attempted" && writeStatus is "planned" or "not-attempted",
                "unknown" => nativeOutput && writeStatus == "unknown" && verification == "unknown",
                _ => false
            };
            if (!consistent) errors.Add("machine-publication-facts");
        }
    }

    private static void ValidateCoverage(JsonObject? coverage, string path, List<string> errors)
    {
        if (coverage is null)
        {
            errors.Add("machine-coverage");
            return;
        }
        ValidateObject(coverage, path, errors);
        if (!IsInteger(coverage["coveredCount"], 0, 4096) || !IsInteger(coverage["missingCount"], 0, 4096)
            || !DigestPattern().IsMatch(coverage["detailDigest"]?.GetValue<string>() ?? string.Empty))
            errors.Add("machine-coverage-shape");
        else if (coverage["coveredCount"]!.GetValue<int>() + coverage["missingCount"]!.GetValue<int>() > 4096)
            errors.Add("machine-coverage-count");
    }

    private static void ValidateReadiness(JsonObject? readiness, string path, List<string> errors)
    {
        if (readiness is null)
        {
            errors.Add("machine-readiness");
            return;
        }
        ValidateObject(readiness, path, errors);
        string state = readiness["state"]?.GetValue<string>() ?? string.Empty;
        if (!IsInteger(readiness["missingCount"], 0, 4096) || !IsInteger(readiness["blockedCount"], 0, 4096))
        {
            errors.Add("machine-readiness-count");
            return;
        }
        int missingCount = readiness["missingCount"]!.GetValue<int>();
        int blockedCount = readiness["blockedCount"]!.GetValue<int>();
        bool consistent = state switch
        {
            "ready" => missingCount == 0 && blockedCount == 0,
            "incomplete" => missingCount > 0 && blockedCount == 0,
            "blocked" => blockedCount > 0,
            "unassessed" => missingCount == 0 && blockedCount == 0,
            _ => false
        };
        if (!consistent)
        {
            errors.Add("machine-readiness-contradiction");
        }
    }

    private static void ValidateSummary(JsonObject root, List<string> errors)
    {
        if (root["dryRun"] is not JsonValue dryRun || !dryRun.TryGetValue<bool>(out _)
            || root["targetAcceptance"]?.GetValue<string>() != "unassessed"
            || root["delivery"]?.GetValue<string>() != "attempt"
            || root["cleanup"]?.GetValue<string>() is not ("not-required" or "completed" or "failed" or "unknown"))
            errors.Add("machine-lifecycle-shape");
        string? completion = root["completion"]?.GetValue<string>();
        int exitCode = root["exitCode"]?.GetValue<int>() ?? -1;
        if (completion is not ("completed" or "failed" or "cancelled")
            || (completion == "cancelled") != (exitCode == 130)
            || (exitCode == 0 && completion != "completed"))
            errors.Add("machine-completion-contradiction");
        string? preparation = root["preparation"]?.GetValue<string>();
        if (preparation is not (null or "ready" or "incomplete" or "blocked" or "not-evaluated"))
            errors.Add("machine-preparation-contradiction");
        if (!IsInteger(root["diagnosticsTotal"], 0, 4096) || !IsInteger(root["diagnosticsOmitted"], 0, 4096)
            || root["diagnosticsTotal"]!.GetValue<int>() != (root["diagnostics"] as JsonArray)?.Count + root["diagnosticsOmitted"]!.GetValue<int>())
            errors.Add("machine-diagnostic-accounting");
        string digest = root["detailDigest"]?.GetValue<string>() ?? string.Empty;
        if (!DigestPattern().IsMatch(digest) || root["coverage"]?["detailDigest"]?.GetValue<string>() != digest)
            errors.Add("machine-detail-digest");
    }

    private static void ValidateDetail(JsonObject root, List<string> errors)
    {
        if (root["detail"] is not JsonObject detail)
        {
            errors.Add("machine-detail-object");
            return;
        }
        ValidateObject(detail, "$.detail", errors);
        ValidateDiagnostics(detail["diagnostics"] as JsonArray, 32, errors);
        if (!IsInteger(detail["offset"], 0, 4096) || !IsInteger(detail["limit"], 1, 32)
            || !IsInteger(detail["retainedCount"], 0, 4096)
            || detail.ContainsKey("total") && !IsInteger(detail["total"], 0, 4096)
            || detail["digest"]?.GetValue<string>() != root["detailDigest"]?.GetValue<string>()
            || Encoding.UTF8.GetByteCount(detail.ToJsonString(new JsonSerializerOptions { WriteIndented = false }))
                + (root["diagnostics"] as JsonArray)?.Sum(item => Encoding.UTF8.GetByteCount(item!.ToJsonString())) > 8192)
            errors.Add("machine-detail-bounds");
        if (detail["coverage"] is not JsonArray coverage || coverage.Count > 32)
        {
            errors.Add("machine-detail-coverage-count");
            return;
        }
        var ids = new List<string>();
        foreach (JsonNode? node in coverage)
        {
            if (node is not JsonObject entry) { errors.Add("machine-detail-coverage-entry"); continue; }
            ValidateObject(entry, "$.detail.coverage[]", errors);
            string id = entry["id"]?.GetValue<string>() ?? string.Empty;
            ids.Add(id);
            if (id.Length is < 1 or > 128 || !KeyPattern().IsMatch(id) || entry["state"]?.GetValue<string>() is not ("covered" or "missing"))
                errors.Add("machine-detail-coverage-entry");
        }
        if (!ids.SequenceEqual(ids.Order(StringComparer.Ordinal), StringComparer.Ordinal) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Count)
            errors.Add("machine-detail-coverage-order");
        int diagnosticCount = (detail["diagnostics"] as JsonArray)?.Count ?? 0;
        int retained = detail["retainedCount"]?.GetValue<int>() ?? -1;
        int? total = detail["total"]?.GetValue<int>();
        if (detail["findings"] is not JsonArray findings || findings.Count > 32)
        {
            errors.Add("machine-detail-findings");
            return;
        }
        ValidateFindings(findings, errors);
        int count;
        switch (detail["kind"]?.GetValue<string>())
        {
            case "diagnostics":
                count = diagnosticCount;
                if (coverage.Count != 0 || findings.Count != 0 || total != root["diagnosticsTotal"]?.GetValue<int>() || total != retained)
                    errors.Add("machine-detail-kind");
                break;
            case "coverage":
                count = coverage.Count;
                if (diagnosticCount != 0 || findings.Count != 0 || total != retained
                    || total != root["coverage"]?["coveredCount"]?.GetValue<int>() + root["coverage"]?["missingCount"]?.GetValue<int>())
                    errors.Add("machine-detail-kind");
                break;
            case "findings":
                count = findings.Count;
                if (diagnosticCount != 0 || coverage.Count != 0 || root["assessment"] is not JsonObject assessment
                    || retained != assessment["retainedCount"]?.GetValue<int>()
                    || total != assessment["total"]?.GetValue<int>())
                    errors.Add("machine-detail-kind");
                break;
            default:
                errors.Add("machine-detail-kind");
                return;
        }
        int offset = detail["offset"]?.GetValue<int>() ?? -1;
        bool terminal = offset + count == retained;
        if (offset > retained || count > detail["limit"]?.GetValue<int>() || count > Math.Max(0, retained - offset)
            || detail["returnedCount"]?.GetValue<int>() != count
            || detail["terminal"]?.GetValue<bool>() != terminal
            || terminal && detail["nextOffset"] is not null
            || !terminal && (count == 0 || detail["nextOffset"]?.GetValue<int>() != offset + count))
            errors.Add("machine-detail-page");
    }

    private static void ValidateAssessment(JsonObject root, List<string> errors)
    {
        if (!root.ContainsKey("assessment"))
        {
            if (root["invocation"]?["operation"]?.GetValue<string>() == "compare" && !root.ContainsKey("help")
                && root["completion"]?.GetValue<string>() == "completed") errors.Add("machine-assessment-required");
            return;
        }
        if (root["assessment"] is not JsonObject assessment) { errors.Add("machine-assessment-object"); return; }
        ValidateObject(assessment, "$.assessment", errors);
        string? compatibility = assessment["compatibility"]?.GetValue<string>();
        string? coverage = assessment["coverage"]?.GetValue<string>();
        string? inventory = assessment["inventory"]?.GetValue<string>();
        string? autofill = assessment["autofill"]?.GetValue<string>();
        int retained = assessment["retainedCount"]?.GetValue<int>() ?? -1;
        if (!DigestPattern().IsMatch(assessment["definitionDigest"]?.GetValue<string>() ?? "")
            || !KeyPattern().IsMatch(assessment["artifactId"]?.GetValue<string>() ?? "")
            || assessment["artifactId"]!.GetValue<string>().Length > 128
            || compatibility is not ("compatible" or "changes-required" or "incomplete" or "unsupported" or "invalid-input")
            || coverage is not ("complete" or "incomplete") || inventory is not ("complete" or "stopped")
            || autofill is not ("eligible" or "ineligible") || retained is < 0 or > 4096)
            errors.Add("machine-assessment-shape");
        if (inventory == "complete" ? assessment["total"]?.GetValue<int>() != retained : assessment.ContainsKey("total"))
            errors.Add("machine-assessment-total");
        int expectedExit = compatibility switch
        {
            "invalid-input" => 65,
            "unsupported" => 4,
            "changes-required" => 2,
            "incomplete" => 3,
            "compatible" when coverage == "complete" && inventory == "complete" => 0,
            _ => -1
        };
        if (root["exitCode"]?.GetValue<int>() != expectedExit
            || root["completion"]?.GetValue<string>() != (compatibility is "invalid-input" or "unsupported" ? "failed" : "completed")
            || root["invocation"]?["commandFamily"]?.GetValue<string>() != "artifact"
            || root["invocation"]?["operation"]?.GetValue<string>() != "compare"
            || root["preparation"]?.GetValue<string>() != "not-evaluated"
            || root["readiness"]?["state"]?.GetValue<string>() != "unassessed"
            || root["artifacts"] is not JsonArray { Count: 0 })
            errors.Add("machine-assessment-meaning");
    }

    private static void ValidateFindings(JsonArray findings, List<string> errors)
    {
        foreach (JsonNode? node in findings)
        {
            if (node is not JsonObject finding) { errors.Add("machine-finding-object"); continue; }
            ValidateObject(finding, "$.detail.findings[]", errors);
            string code = finding["code"]?.GetValue<string>() ?? "";
            if (!CliContractSpecification.FindingClassifications.Contains(finding["classification"]?.GetValue<string>() ?? "")
                || code.Length is < 1 or > 96 || !CodePattern().IsMatch(code)) errors.Add("machine-finding-shape");
            if (finding.ContainsKey("source"))
            {
                if (finding["source"] is not JsonObject source) { errors.Add("machine-finding-source"); continue; }
                ValidateObject(source, "$.detail.findings[].source", errors);
                if (source["ordinals"] is not JsonArray ordinals || ordinals.Count > 32
                    || ordinals.Any(item => !IsInteger(item, 0, 4095))) errors.Add("machine-finding-source");
            }
            if (finding.ContainsKey("schema"))
            {
                if (finding["schema"] is not JsonObject schema) { errors.Add("machine-finding-schema"); continue; }
                ValidateObject(schema, "$.detail.findings[].schema", errors);
                string id = schema["fieldId"]?.GetValue<string>() ?? "";
                if (schema["fieldId"] is not JsonValue fieldId || !fieldId.TryGetValue<string>(out _)
                    || id.Length > 128 || id.Length > 0 && !KeyPattern().IsMatch(id)
                    || schema["relativePath"] is not JsonArray path || path.Count > 32
                    || path.Any(item => item is not JsonValue value || !value.TryGetValue<string>(out _))
                    || path.Sum(item => item!.GetValue<string>().Length) > 256) errors.Add("machine-finding-schema");
            }
        }
    }

    private static bool IsInteger(JsonNode? node, long minimum, long maximum) =>
        node is JsonValue value && value.TryGetValue<long>(out long number) && number >= minimum && number <= maximum;

    [GeneratedRegex("\\A[a-z][a-z0-9]*(?:-[a-z0-9]+)*\\z", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    [GeneratedRegex("\\A(?:/(?:[^~/\\x00-\\x1F\\x7F]|~[01])*)*\\z", RegexOptions.CultureInvariant)]
    private static partial Regex PathPattern();

    [GeneratedRegex("\\A[0-9a-f]{64}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex DigestPattern();

    [GeneratedRegex("\\A[A-Za-z][A-Za-z0-9._-]*\\z", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    [GeneratedRegex("\\A[a-z0-9][a-z0-9.+-]*/[a-z0-9][a-z0-9.+-]*(?:;v=[a-z0-9.-]+)?\\z", RegexOptions.CultureInvariant)]
    private static partial Regex MediaTypePattern();
}
