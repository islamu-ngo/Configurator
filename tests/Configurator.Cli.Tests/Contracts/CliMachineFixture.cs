using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Configurator.Cli.Tests;

internal static class CliMachineFixture
{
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
}
