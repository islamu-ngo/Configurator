using System.Globalization;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Cli;

internal static class CliDefinitionFixtureHandler
{
    internal static async Task<CliCommandResult> ExecuteAsync(CliCommand command, CliInvocation invocation,
        CancellationToken cancellationToken)
    {
        ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
        int maximumBytes = invocation.Io.MaximumBytes;
        string sourcePath = await files.DiscoverSourceAsync(root: command.Root ?? ".", source: command.Source, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        Definition definition = (await CliDefinitionSource.LoadAsync(files, maximumBytes, sourcePath, acceptRuntime: true, cancellationToken).ConfigureAwait(continueOnCapturedContext: false)).Definition;

        using CliInputBuffer fixtureInput = await files.ReadAsync(command.Fixtures!, maximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        DefinitionFixtureDocument suite = DefinitionFixtureDocument.ParseJson(fixtureInput.Bytes);
        cancellationToken.ThrowIfCancellationRequested();

        DefinitionFixtureRunReport report = DefinitionFixtureRunner.Run(definition, suite, cancellationToken);
        CliMachineFixtureCase[] cases = report.Results
            .Select(result => new CliMachineFixtureCase(
                CaseId: result.CaseId,
                Kind: result.Kind,
                Outcome: result.Outcome switch
                {
                    DefinitionFixtureCaseOutcome.Passed => "passed",
                    DefinitionFixtureCaseOutcome.PassedExpectedRefusal => "passed-expected-refusal",
                    _ => "failed"
                },
                result.ExpectedRefusal,
                result.FailureCode,
                ObservedDiagnosticCodes: result.ObservedDiagnosticCodes.Take(32).ToArray(),
                ObservedArtifactIds: result.ObservedArtifactIds.Take(64).ToArray()))
            .ToArray();

        var machineReport = new CliMachineFixtureReport(
            DefinitionDigest: report.DefinitionDigest,
            FixtureDigest: report.FixtureDigest,
            EngineVersion: report.EngineVersion,
            Scope: report.Scope,
            ClaimBoundary: report.ClaimBoundary,
            report.Passed,
            TotalCases: report.TotalCases,
            PassedCases: report.PassedCases,
            FailedCases: report.FailedCases,
            ExpectedRefusalCases: report.ExpectedRefusalCases,
            cases);

        if (report.Passed)
        {
            return CliResults.Success() with
            {
                DefinitionDigest = definition.Digest.Value,
                Preparation = "not-evaluated",
                FixtureReport = machineReport
            };
        }

        CliMachineDiagnostic[] diagnostics = report.Results
            .Select((item, index) => (item, index))
            .Where(pair => pair.item.Outcome == DefinitionFixtureCaseOutcome.Failed)
            .Select(pair => new CliMachineDiagnostic(
                Code: pair.item.FailureCode ?? "fixture-case-failed",
                Path: "/cases/" + pair.index.ToString(CultureInfo.InvariantCulture),
                Severity: "error"))
            .ToArray();

        return new(CliExitCode.Validation, diagnostics, [], CliResults.EmptyCoverage(),
            new("incomplete", missingKeys: ["fixture-failed"], blockedKeys: []))
        {
            DefinitionDigest = definition.Digest.Value,
            Preparation = "not-evaluated",
            FixtureReport = machineReport
        };
    }
}
