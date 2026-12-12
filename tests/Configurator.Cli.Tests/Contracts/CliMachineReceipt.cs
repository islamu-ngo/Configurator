using System.Text.Json.Nodes;
using static Configurator.Cli.Tests.CliMachineObjectRules;
using static Configurator.Cli.Tests.CliMachineValueRules;

namespace Configurator.Cli.Tests;

internal static class CliMachineReceipt
{
    internal static void Validate(JsonObject root, List<string> errors)
    {
        if (root.ContainsKey("localOrigin")) ValidateLocalOrigin(root["localOrigin"], errors);
        ValidateArtifacts(root, errors);
        ValidateCoverage(root["coverage"] as JsonObject, "$.coverage", errors);
        ValidateReadiness(root["readiness"] as JsonObject, "$.readiness", errors);
        ValidateSummary(root, errors);
    }

    private static void ValidateLocalOrigin(JsonNode? node, List<string> errors)
    {
        if (node is not JsonObject origin || origin["profile"]?.GetValue<string>() != "env-spec"
            || origin["dialect"]?.GetValue<string>() is not ("compose" or "docker-run")
            || origin["losses"] is not JsonArray losses || losses.Count > 256
            || !IsInteger(origin["uninitializedManualInputs"], minimum: 0, maximum: 1024))
        {
            errors.Add("machine-local-origin-invalid");
            return;
        }
        ValidateObject(origin, "$.localOrigin", errors);
        foreach (JsonObject loss in ValidateItems(losses, path: "$.localOrigin.losses[]",
            errorCode: "machine-local-origin-invalid", errors))
        {
            if (!IsInteger(loss["count"], minimum: 1, maximum: int.MaxValue))
                errors.Add("machine-local-origin-invalid");
        }
    }

    private static void ValidateArtifacts(JsonObject root, List<string> errors)
    {
        if (root["artifacts"] is not JsonArray artifacts || artifacts.Count > 64)
        {
            errors.Add("machine-artifact-count");
            return;
        }
        string? family = root["invocation"]?["commandFamily"]?.GetValue<string>();
        bool profileDigestForbidden = family == "profile"
            && root["invocation"]?["operation"]?.GetValue<string>() is "list" or "adopt";
        bool local = root.ContainsKey("localOrigin");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonObject artifact in ValidateItems(artifacts, path: "$.artifacts[]", errorCode: "machine-artifact-object", errors))
        {
            bool hasDigest = artifact.ContainsKey("digest");
            if (hasDigest)
            {
                if (local) errors.Add("machine-local-origin-invalid");
                if (family == "secret") errors.Add("machine-secret-artifact-digest");
                if (profileDigestForbidden) errors.Add("machine-profile-artifact-digest");
            }
            else if (!local && family != "secret" && !profileDigestForbidden)
                errors.Add("machine-artifact-digest-required");
            string id = artifact["id"]?.GetValue<string>() ?? string.Empty;
            string mediaType = artifact["mediaType"]?.GetValue<string>() ?? string.Empty;
            string installation = artifact["installation"]?.GetValue<string>() ?? string.Empty;
            string verification = artifact["verification"]?.GetValue<string>() ?? string.Empty;
            string writeStatus = artifact["writeStatus"]?.GetValue<string>() ?? string.Empty;
            if (id.Length is < 1 or > 128 || !KeyPattern().IsMatch(id) || !ids.Add(id)
                || hasDigest && !DigestPattern().IsMatch(artifact["digest"]?.GetValue<string>() ?? string.Empty)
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
        if (!IsInteger(coverage["coveredCount"], minimum: 0, maximum: 4096) || !IsInteger(coverage["missingCount"], minimum: 0, maximum: 4096)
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
        if (!IsInteger(readiness["missingCount"], minimum: 0, maximum: 4096) || !IsInteger(readiness["blockedCount"], minimum: 0, maximum: 4096))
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
        if (!IsInteger(root["diagnosticsTotal"], minimum: 0, maximum: 4096) || !IsInteger(root["diagnosticsOmitted"], minimum: 0, maximum: 4096)
            || root["diagnosticsTotal"]!.GetValue<int>() != (root["diagnostics"] as JsonArray)?.Count + root["diagnosticsOmitted"]!.GetValue<int>())
            errors.Add("machine-diagnostic-accounting");
        string digest = root["detailDigest"]?.GetValue<string>() ?? string.Empty;
        if (!DigestPattern().IsMatch(digest) || root["coverage"]?["detailDigest"]?.GetValue<string>() != digest)
            errors.Add("machine-detail-digest");
    }
}
