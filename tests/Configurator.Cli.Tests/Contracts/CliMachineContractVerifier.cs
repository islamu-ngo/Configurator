using System.Text.Json;
using System.Text.Json.Nodes;
using static Configurator.Cli.Tests.CliMachineObjectRules;

namespace Configurator.Cli.Tests;

internal static class CliMachineContractVerifier
{
    private const int MaximumOutputBytes = 65_536;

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
            ValidateCompilerHandshake(root, errors);
            CliMachineDetails.ValidateDiagnostics(root["diagnostics"] as JsonArray, 16, errors);
            CliMachineReceipt.Validate(root, errors);
            CliMachineDetails.ValidateAssessment(root, errors);
            CliMachineCommandPayloads.Validate(root, errors);
            if (root.ContainsKey("detail")) CliMachineDetails.ValidateDetail(root, errors);
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException or OverflowException or ArgumentException)
        {
            errors.Add("machine-property-type");
        }
        return errors.Distinct(StringComparer.Ordinal).ToArray();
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
        if (!CliContractSpecification.IsInvocation(family: family, operation: operation) || mode != "machine")
        {
            errors.Add("machine-invocation-vocabulary");
        }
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

    private static void ValidateCompilerHandshake(JsonObject root, List<string> errors)
    {
        bool compilerHandshake = !root.ContainsKey("localOrigin") && root["invocation"]?["commandFamily"]?.GetValue<string>() == "definition"
            && root["invocation"]?["operation"]?.GetValue<string>() is "check" or "build" or "lint"
            && root["exitCode"]?.GetValue<int>() == 0 && !root.ContainsKey("help");
        if (compilerHandshake ? root["authoringContractVersion"]?.GetValue<string>() != "0.0.1" || root["runtimeSchemaVersion"]?.GetValue<string>() != "0.0.1"
            : root.ContainsKey("authoringContractVersion") || root.ContainsKey("runtimeSchemaVersion"))
            errors.Add("machine-compiler-handshake");
    }
}
