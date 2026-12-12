using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Configurator.Cli.Tests.CliMachineObjectRules;
using static Configurator.Cli.Tests.CliMachineValueRules;

namespace Configurator.Cli.Tests;

internal static class CliMachineCommandPayloads
{
    internal static void Validate(JsonObject root, List<string> errors)
    {
        ValidateSchemaDiscovery(root, errors);
        ValidateWorkflow(root, errors);
        if (root.ContainsKey("envSchemaReport")) ValidateEnvSchemaReport(root, errors);
        if (root.ContainsKey("help") || root["invocation"]?["operation"]?.GetValue<string>() == "help"
            && root["exitCode"]?.GetValue<int>() == 0) ValidateHelp(root, errors);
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
                || !IsInteger(origin["documentOrdinal"], minimum: 0, maximum: 0)
                || !IsInteger(origin["line"], minimum: 1, maximum: int.MaxValue) || !IsInteger(origin["column"], minimum: 1, maximum: int.MaxValue)
                || !IsInteger(origin["endColumn"], minimum: 2, maximum: int.MaxValue)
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
        int offset = page["offset"]?.GetValue<int>() ?? -1, count = items.Count, total = page["total"]?.GetValue<int>() ?? -1;
        long next = (long)offset + count;
        bool terminal = next == total;
        if (offset < 0 || offset > total || next > total
            || !IsInteger(page["limit"], minimum: 1, maximum: 32) || count > page["limit"]!.GetValue<int>()
            || page["returnedCount"]?.GetValue<int>() != count || page["retainedCount"]?.GetValue<int>() != total
            || page["terminal"]?.GetValue<bool>() != terminal
            || (terminal ? page["nextOffset"] is not null : page["nextOffset"]?.GetValue<int>() != next || count == 0)
            || !IsInteger(page["optionCount"], minimum: 0, maximum: 64)
            || !IsInteger(page["nextActionCount"], minimum: 0, maximum: 4032)
            || !IsInteger(page["suggestionCount"], minimum: 0, maximum: int.MaxValue)
            || (long)page["optionCount"]!.GetValue<int>() + page["nextActionCount"]!.GetValue<int>()
                + page["suggestionCount"]!.GetValue<int>() != total
            || page["digest"]?.GetValue<string>() is not { Length: 64 } digest
            || digest.Any(character => !char.IsAsciiHexDigitLower(character))
            || Encoding.UTF8.GetByteCount(page.ToJsonString()) > 8192)
            errors.Add("machine-workflow-bounds");
        string? previous = null;
        foreach (JsonObject item in ValidateItems(items, path: "$.workflow.items[]", errorCode: "machine-workflow-items", errors))
        {
            string id = item["id"]?.GetValue<string>() ?? "";
            if (id != item["schemaPointer"]?.GetValue<string>() || !id.StartsWith('/')
                || previous is not null && StringComparer.Ordinal.Compare(x: previous, y: id) >= 0)
                errors.Add("machine-workflow-order");
            previous = id;
            string? kind = item["kind"]?.GetValue<string>();
            string[] fields = kind switch
            {
                "option" => ["kind", "id", "schemaPointer", "conditional", "optionId", "sourcePointer", "artifactCount"],
                "next-action" => ["kind", "id", "schemaPointer", "conditional", "optionId", "targetOption", "priority"],
                "suggestion" => ["kind", "id", "schemaPointer", "conditional", "sourcePointer", "targetPointer"],
                _ => []
            };
            if (!item.Select(property => property.Key).ToHashSet(StringComparer.Ordinal).SetEquals(fields)
                || kind == "next-action" && item["priority"]?.GetValue<string>() is not ("recommended" or "available" or "optional"))
                errors.Add("machine-workflow-vocabulary");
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
}
