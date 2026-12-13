namespace Configurator.Cli.Execution.Results;

internal sealed record CliCommandResult
{
    internal required CliExitCode Exit { get; init; }
    internal IReadOnlyList<CliMachineDiagnostic> Diagnostics { get; init => field = Array.AsReadOnly(value.ToArray()); } = [];
    internal IReadOnlyList<CliMachineArtifact> Artifacts { get; init => field = Array.AsReadOnly(value.ToArray()); } = [];
    internal CliMachineCoverage Coverage { get; init; } = CliResults.EmptyCoverage;
    internal required CliMachineReadiness Readiness { get; init; }
    internal string? DefinitionDigest { get; init; }
    internal CliLocalOrigin? LocalOrigin { get; init; }
    internal CliHelpView? Help { get; init; }
    internal string Completion { get; init; } = "completed";
    internal string? Preparation { get; init; }
    internal string Cleanup { get; init; } = "not-required";
    internal CliMachineSchema? Schema { get; init; }
    internal CliMachineSchemaCatalog? SchemaCatalog { get; init; }
    internal CliMachineInfo? Info { get; init; }
    internal CliMachineDefinitionDescription? DefinitionDescription { get; init; }
    internal string? TagView { get; init; }
    internal CliMachineRevisionDiff? RevisionDiff { get; init; }
    internal CliMachineFixtureReport? FixtureReport { get; init; }
    internal CliMachineEnvSchemaReport? EnvSchemaReport { get; init; }
    internal CliMachineAssessment? Assessment { get; init; }
    internal CliMachineWorkflow? Workflow { get; init; }
    internal string? RawTextOutput { get; init; }
}

