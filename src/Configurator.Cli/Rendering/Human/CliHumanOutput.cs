using System.Globalization;
using System.Text.Json;
using Configurator.Cli.Resources;
using Spectre.Console;

namespace Configurator.Cli.Rendering.Human;

internal sealed class CliHumanOutput(CultureInfo culture)
{
    internal static void Render(IAnsiConsole console, CliCommandResult result, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(console);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(culture);
        if (result.Schema is { } schema)
        {
            console.Write(new Text(schema.Document.GetRawText() + "\n"));
            return;
        }
        Grid grid = new CliHumanOutput(culture).BuildGrid(result);
        console.Write(new Panel(grid).Header("islamu-configurator"));
    }

    private string TextFor(string key) => CliStrings.Get(key, culture);
    private string State(string token) => CliStrings.State(token, culture);

    private Grid BuildGrid(CliCommandResult result)
    {
        var grid = new Grid();
        grid.AddColumn();
        grid.AddColumn();
        grid.AddRow(new Text(TextFor("Status")), new Text(State(CliResults.Lower(result.Exit))));
        grid.AddRow(new Text(TextFor("Scope")), new Text(TextFor("ScopeDescription")));
        AddOriginAndDiscovery(grid, result);
        AddDescription(grid, result);
        AddDefinitionReports(grid, result);
        AddWorkflow(grid, result);
        AddAssessment(grid, result);
        AddArtifacts(grid, result);
        AddDiagnostics(grid, result);
        if (result.Readiness.State != "ready")
            grid.AddRow(new Text(TextFor("Readiness")), new Text(State(result.Readiness.State)));
        return grid;
    }

    private void AddOriginAndDiscovery(Grid grid, CliCommandResult result)
    {
        if (result.LocalOrigin is { } local)
        {
            grid.AddRow(new Text(TextFor("Scope")), new Text(TextFor("EnvSpecScope")));
            grid.AddRow(new Text(TextFor("EnvSpecDialect")), new Text(local.Dialect));
            grid.AddRow(new Text(TextFor("EnvSpecManual")), new Text(local.UninitializedManualInputs.ToString(culture)));
            foreach (var loss in local.Losses)
                grid.AddRow(new Text(loss.Classification), new Text($"{loss.Code}: {loss.Count}"));
            foreach (string id in local.ArtifactIds) grid.AddRow(new Text("artifact"), new Text(id));
        }
        if (result.Info is { } info)
        {
            grid.AddRow(new Text("application"), new Text(info.Application));
            grid.AddRow(new Text("version"), new Text(info.Version));
            grid.AddRow(new Text("profile"), new Text(info.Profile));
            grid.AddRow(new Text("protected-write"), new Text(info.ProtectedWriteAvailable ? "available" : "unavailable"));
        }
        if (result.SchemaCatalog is { } catalog)
        {
            foreach (CliMachineSchemaDescriptor item in catalog.Schemas)
                grid.AddRow(new Text(item.Kind), new Text($"{item.FileName} ({item.Digest[..12]}…)"));
        }
    }

    private void AddDescription(Grid grid, CliCommandResult result)
    {
        if ((result.DefinitionDescription?.Tag ?? result.TagView) is { } tag)
            grid.AddRow(new Text(TextFor("TagView")), new Text(tag));
        if (result.DefinitionDescription is { } description)
        {
            grid.AddRow(new Text("definition"), new Text(string.Create(CultureInfo.InvariantCulture,
                $"{description.ApplicationId} rev {description.Revision}; {description.ReturnedCount}/{description.Total}; digest={description.Digest}")));
            foreach (CliMachineFieldDescription field in description.Fields)
                grid.AddRow(new Text(field.Id), new Text($"{field.Kind} ({field.Sensitivity}, {(field.Required ? "required" : "optional")}) — {TextFor("OutputReach_" + field.OutputReach)}"));
            if (description.NextOffset is { } nextDesc)
                grid.AddRow(new Text("--offset"), new Text(nextDesc.ToString(CultureInfo.InvariantCulture)));
        }
    }

    private void AddDefinitionReports(Grid grid, CliCommandResult result)
    {
        if (result.RevisionDiff is { } revisionDiff)
        {
            grid.AddRow(new Text("diff"), new Text(string.Create(CultureInfo.InvariantCulture,
                $"rev {revisionDiff.BaselineRevision} -> {revisionDiff.CandidateRevision}; behavioral={revisionDiff.BehavioralCount}; display-only={revisionDiff.DisplayOnlyCount}")));
            foreach (CliMachineRevisionChange change in revisionDiff.Changes.Take(16))
                grid.AddRow(new Text($"{change.Impact}: {change.Category}"), new Text(change.SchemaPath));
        }
        if (result.FixtureReport is { } fixtureReport)
        {
            grid.AddRow(new Text("fixtures"), new Text(string.Create(CultureInfo.InvariantCulture,
                $"{fixtureReport.PassedCases}/{fixtureReport.TotalCases} passed (expected-refusals={fixtureReport.ExpectedRefusalCases}, failed={fixtureReport.FailedCases})")));
            grid.AddRow(new Text("scope"), new Text(fixtureReport.Scope));
            foreach (CliMachineFixtureCase item in fixtureReport.Cases.Take(16))
                grid.AddRow(new Text(item.CaseId), new Text(item.FailureCode is null ? item.Outcome : $"{item.Outcome} ({item.FailureCode})"));
        }
        if (result.EnvSchemaReport is { } envReport)
            grid.AddRow(new Text(TextFor("EnvSchemaReport")), new Text(CliStrings.Format("EnvSchemaReportGuidance",
                culture, envReport.Transformations.Count)));
    }

    private static void AddWorkflow(Grid grid, CliCommandResult result)
    {
        if (result.Workflow is { } workflow)
        {
            grid.AddRow(new Text("workflow"), new Text(string.Create(CultureInfo.InvariantCulture,
                $"{workflow.ReturnedCount}/{workflow.Total}; digest={workflow.Digest}")));
            foreach (CliMachineWorkflowItem item in workflow.Items)
                grid.AddRow(new Text(item.Kind), new Text(JsonSerializer.Serialize(item,
                    CliJsonContext.Default.CliMachineWorkflowItem)));
            if (workflow.NextOffset is { } next)
                grid.AddRow(new Text("--offset"), new Text(next.ToString(CultureInfo.InvariantCulture)));
        }
    }

    private void AddAssessment(Grid grid, CliCommandResult result)
    {
        if (result.Assessment is { } assessment)
        {
            grid.AddRow(new Text(TextFor("AssessmentExecution")), new Text(State(result.Completion)));
            grid.AddRow(new Text(TextFor("Compatibility")), new Text(State(assessment.Compatibility)));
            grid.AddRow(new Text(TextFor("Coverage")), new Text(State(assessment.Coverage)));
            grid.AddRow(new Text(TextFor("FindingInventory")), new Text(CliStrings.Format("RetainedInventory", culture, State(assessment.Inventory), assessment.RetainedCount)));
            grid.AddRow(new Text(TextFor("Autofill")), new Text(State(assessment.Autofill)));
            grid.AddRow(new Text(TextFor("Preparation")), new Text(State("not-evaluated")));
            grid.AddRow(new Text(TextFor("TargetAcceptance")), new Text(State("unassessed")));
            foreach (CliMachineFinding finding in assessment.Findings.Take(16))
                grid.AddRow(new Text(State(finding.Classification)), new Text(finding.Code));
            if (assessment.Findings.Count > 16)
                grid.AddRow(new Text(TextFor("MoreFindings")), new Text(TextFor("MoreFindingsGuidance")));
        }
    }

    private void AddArtifacts(Grid grid, CliCommandResult result)
    {
        if (result.Artifacts.Count > 0)
            grid.AddRow(new Text(TextFor("Artifacts")), new Text(string.Join(", ", result.Artifacts.Select(artifact => artifact.Kind))));
        foreach (CliMachineArtifact artifact in result.Artifacts.Where(artifact =>
            artifact.Id is "generated-password-output" or "answer-output"))
            grid.AddRow(new Text(artifact.Id), new Text(CliStrings.Format("PublicationOutcome", culture, State(artifact.WriteStatus), State(artifact.Installation), State(artifact.Verification))));
        if (result.Exit != CliExitCode.Success && result.Artifacts.Any(artifact =>
            artifact.Id == "generated-password-output" && artifact.Installation == "established"))
            grid.AddRow(new Text(TextFor("Recovery")), new Text(TextFor("RecoveryGuidance")));
    }

    private void AddDiagnostics(Grid grid, CliCommandResult result)
    {
        if (result.Diagnostics.Count > 0)
        {
            foreach (CliMachineDiagnostic diagnostic in result.Diagnostics.Take(16).Select(CliDiagnostics.Sanitize))
            {
                string location = diagnostic.Source is { } source
                    ? string.Create(culture, $"{source.SchemaPath} ({source.StartLine}:{source.StartColumn}-{source.EndLine}:{source.EndColumn})")
                    : diagnostic.Line is { } line && diagnostic.Column is { } column
                        ? diagnostic.ByteOffset is { } byteOffset
                            ? string.Create(culture, $"{diagnostic.Path} ({line}:{column}, byte {byteOffset})")
                            : string.Create(culture, $"{diagnostic.Path} ({line}:{column})")
                        : diagnostic.Correction is { } correction
                            ? JsonSerializer.Serialize(correction, CliJsonContext.Default.CliMachineCorrectionLocation)
                            : diagnostic.Path;
                grid.AddRow(new Text(State(diagnostic.Severity) + ": " + diagnostic.Code), new Text(location));
            }
            if (result.Diagnostics.Count > 16)
                grid.AddRow(new Text(TextFor("MoreDiagnostics")), new Text(TextFor("MoreDiagnosticsGuidance")));
        }
    }
}
