using System.Globalization;
using Configurator.Core;
using Configurator.Core.Definitions;

namespace Configurator.Cli.Execution.Results;

internal static class CliResults
{
    internal static CliMachineDiagnostic Diagnostic(DefinitionDiagnostic diagnostic) =>
        new(Code: diagnostic.Code, Path: "/input", Severity: diagnostic.Severity == DefinitionDiagnosticSeverity.Warning ? "warning" : "error")
        {
            Correction = diagnostic.Location is { } location
                ? Correction(location, diagnostic.FieldId) : null,
            ConstraintId = diagnostic.ConstraintId,
            Targets = diagnostic.Targets.Count == 0 ? null
                : Array.AsReadOnly(diagnostic.Targets.Select(target => Correction(target, "")).ToArray())
        };

    private static CliMachineCorrectionLocation Correction(DefinitionCorrectionLocation location, string fieldId) =>
        new(location.InputRevision, fieldId, Array.AsReadOnly(location.Segments.Select(segment =>
            new CliMachineLocationSegment(Kind: segment.Kind switch
            {
                DefinitionLocationSegmentKind.Property => "property",
                DefinitionLocationSegmentKind.ArrayRow => "arrayRow",
                DefinitionLocationSegmentKind.MapEntry => "mapEntry",
                _ => throw new InvalidOperationException("diagnostic-location")
            }, PropertyName: segment.PropertyName, segment.Index)).ToArray()));

    internal static CliCommandResult Success(IReadOnlyList<CliMachineArtifact>? artifacts = null,
        CliMachineCoverage? coverage = null, CliMachineReadiness? readiness = null) =>
        new()
        {
            Exit = CliExitCode.Success,
            Artifacts = artifacts ?? [],
            Coverage = coverage ?? EmptyCoverage,
            Readiness = readiness ?? Ready()
        };

    internal static CliCommandResult Failure(CliExitCode exit, string code, string path = "/arguments") =>
        new()
        {
            Exit = exit,
            Diagnostics = [new(Code: code, Path: path, Severity: "error")],
            Readiness = exit switch
            {
                CliExitCode.Blocked => new("blocked", missingKeys: [], blockedKeys: ["command-boundary"]),
                CliExitCode.Validation or CliExitCode.Data or CliExitCode.Incomplete =>
                    new("incomplete", missingKeys: ["input-invalid"], blockedKeys: []),
                _ => Ready()
            }
        };

    internal static CliMachineArtifact Artifact(string kind, string mediaType, ReadOnlySpan<byte> bytes,
        string sensitivity, string pathIntent, string writeStatus) => new()
        {
            Kind = kind,
            Id = kind,
            MediaType = mediaType,
            Digest = ArtifactDigest.Compute(bytes).Value,
            Sensitivity = sensitivity,
            PathIntent = pathIntent,
            WriteStatus = writeStatus
        };

    internal static CliMachineCoverage Coverage(DefinitionValidationResult validation) => new(
        coveredKeys: validation.Fields.Where(field => field.IsActive && field.IsProvided && !field.HasError)
            .Select(field => field.Id.ToString()),
        missingKeys: validation.Fields.Where(field => field.IsRequired && (!field.IsProvided || field.HasError))
            .Select(field => field.Id.ToString()));

    internal static CliMachineCoverage EmptyCoverage { get; } = new(coveredKeys: [], missingKeys: []);
    internal static CliMachineReadiness Ready() => new("ready", missingKeys: [], blockedKeys: []);
    internal static string PathIntent(string? path) => path == "-" ? "stdout" : path is null ? "none" : "output";
    // Machine tokens are emitted in lowercase, never compared through case normalization.
    internal static string Lower<T>(T value) => CultureInfo.InvariantCulture.TextInfo.ToLower(value!.ToString()!);
}
