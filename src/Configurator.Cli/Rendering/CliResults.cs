using Configurator.Core;
using Configurator.Core.Definitions;

namespace Configurator.Cli;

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
        new(CliExitCode.Success, [], artifacts ?? [], coverage ?? EmptyCoverage(), readiness ?? Ready());

    internal static CliCommandResult Failure(CliExitCode exit, string code, string path = "/arguments") =>
        new(exit, [new(Code: code, Path: path, Severity: "error")], [], EmptyCoverage(), exit switch
        {
            CliExitCode.Blocked => new("blocked", missingKeys: [], blockedKeys: ["command-boundary"]),
            CliExitCode.Validation or CliExitCode.Data or CliExitCode.Incomplete =>
                new("incomplete", missingKeys: ["input-invalid"], blockedKeys: []),
            _ => Ready()
        });

    internal static CliMachineArtifact Artifact(string kind, string mediaType, ReadOnlySpan<byte> bytes,
        string sensitivity, string pathIntent, string writeStatus, CliMachineCoverage? coverage = null,
        CliMachineReadiness? readiness = null) =>
        new(Kind: kind, MediaType: mediaType, Digest: ArtifactDigest.Compute(bytes).Value, Sensitivity: sensitivity, coverage ?? EmptyCoverage(),
            readiness ?? Ready(), PathIntent: pathIntent, WriteStatus: writeStatus);

    internal static CliMachineCoverage EmptyCoverage() => new(coveredKeys: [], missingKeys: []);
    internal static CliMachineReadiness Ready() => new("ready", missingKeys: [], blockedKeys: []);
    internal static string PathIntent(string? path) => path == "-" ? "stdout" : path is null ? "none" : "output";
    internal static string Lower<T>(T value) => value!.ToString()!.ToLowerInvariant();
}
