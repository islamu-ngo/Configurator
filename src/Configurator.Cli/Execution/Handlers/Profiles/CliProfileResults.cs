using Configurator.Artifacts.Profiles;
using Configurator.Core.Profiles;

namespace Configurator.Cli.Execution.Handlers;

internal static class CliProfileResults
{
    internal static CliCommandResult PlanResult(ProfileUpgradePlan plan) => CliResults.Success() with
    {
        Diagnostics = [Info("profile-revalidation-required"),
            Info(plan.SourceSchemaAvailable ? "profile-source-schema-available" : "profile-source-schema-unavailable"),
            .. plan.SchemaDeltas.Select(delta => Info(code: "profile-schema-" + Token(delta.Kind), path: delta.SchemaPath)),
            .. plan.Fields.SelectMany(field => new[]
            {
                Info(code: "profile-" + Token(field.Eligibility), path: field.FieldPath),
                Info(code: "profile-comparison-" + Token(field.Comparison), path: field.FieldPath)
            })]
    };

    internal static CliCommandResult Status(string code) => CliResults.Success() with { Diagnostics = [Info(code)] };
    internal static CliMachineDiagnostic Info(string code, string path = "") => new(Code: code, Path: path, Severity: "info");
    internal static CliMachineDiagnostic[] Policy() =>
        [Info("profile-a256gcm"), Info("profile-pbes2-hs512-a256kw"), Info("profile-pbkdf2-hmac-sha512-600000")];
    internal static CliMachineArtifact Receipt(Guid profileId, Guid snapshotId, ProfileFileKind kind,
        string intent, string status) => new()
        {
            Kind = kind == ProfileFileKind.Encrypted ? "encrypted-profile" : "comparison-profile",
            MediaType = "application/json",
            Sensitivity = "restricted",
            PathIntent = intent,
            WriteStatus = status,
            Id = $"p{profileId:N}.s{snapshotId:N}.{(kind == ProfileFileKind.Encrypted ? "encrypted" : "comparison")}"
        };
    internal static string Token<T>(T value) => string.Concat(value!.ToString()!.Select((character, index) =>
        char.IsUpper(character) && index > 0 ? "-" + char.ToLowerInvariant(character) : char.ToLowerInvariant(character).ToString()));
}
