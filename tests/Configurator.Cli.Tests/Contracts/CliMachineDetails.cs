using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Configurator.Cli.Tests.CliMachineObjectRules;
using static Configurator.Cli.Tests.CliMachineValueRules;

namespace Configurator.Cli.Tests;

internal static class CliMachineDetails
{
    internal static void ValidateDiagnostics(JsonArray? diagnostics, int maximum, List<string> errors)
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
            if ((diagnostic.ContainsKey("line") && !IsInteger(diagnostic["line"], minimum: 1, maximum: int.MaxValue))
                || (diagnostic.ContainsKey("column") && !IsInteger(diagnostic["column"], minimum: 1, maximum: int.MaxValue))
                || (diagnostic.ContainsKey("byteOffset") && !IsInteger(diagnostic["byteOffset"], minimum: 0, maximum: long.MaxValue)))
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
            || !IsInteger(source["documentIndex"], minimum: 0, maximum: int.MaxValue)
            || SourceCoordinates.Any(name => !IsInteger(source[name], minimum: 1, maximum: int.MaxValue)))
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
        if (!IsInteger(correction["inputRevision"], minimum: 0, maximum: long.MaxValue)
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
                "arrayRow" or "mapEntry" => !segment.ContainsKey("propertyName") && IsInteger(segment["index"], minimum: 0, maximum: 4095),
                _ => false
            };
            if (!valid) errors.Add("machine-correction-segment");
        }
    }

    internal static void ValidateDetail(JsonObject root, List<string> errors)
    {
        if (root["detail"] is not JsonObject detail)
        {
            errors.Add("machine-detail-object");
            return;
        }
        ValidateObject(detail, "$.detail", errors);
        ValidateDiagnostics(detail["diagnostics"] as JsonArray, 32, errors);
        if (!IsInteger(detail["offset"], minimum: 0, maximum: 4096) || !IsInteger(detail["limit"], minimum: 1, maximum: 32)
            || !IsInteger(detail["retainedCount"], minimum: 0, maximum: 4096)
            || detail.ContainsKey("total") && !IsInteger(detail["total"], minimum: 0, maximum: 4096)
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
        int findingCount = findings.Count;
        ValidateFindings(findings, errors);
        int count;
        switch (detail["kind"]?.GetValue<string>())
        {
            case "diagnostics":
                count = diagnosticCount;
                if (coverage.Count != 0 || findingCount != 0 || total != root["diagnosticsTotal"]?.GetValue<int>() || total != retained)
                    errors.Add("machine-detail-kind");
                break;
            case "coverage":
                count = coverage.Count;
                if (diagnosticCount != 0 || findingCount != 0 || total != retained
                    || total != root["coverage"]?["coveredCount"]?.GetValue<int>() + root["coverage"]?["missingCount"]?.GetValue<int>())
                    errors.Add("machine-detail-kind");
                break;
            case "findings":
                count = findingCount;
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
        if (offset > retained || count > detail["limit"]?.GetValue<int>() || count > Math.Max(val1: 0, val2: retained - offset)
            || detail["returnedCount"]?.GetValue<int>() != count
            || detail["terminal"]?.GetValue<bool>() != terminal
            || terminal && detail["nextOffset"] is not null
            || !terminal && (count == 0 || detail["nextOffset"]?.GetValue<int>() != offset + count))
            errors.Add("machine-detail-page");
    }

    internal static void ValidateAssessment(JsonObject root, List<string> errors)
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
                    || ordinals.Any(item => !IsInteger(item, minimum: 0, maximum: 4095))) errors.Add("machine-finding-source");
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
}
