using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Cli.Execution.Handlers;

internal static class CliDefinitionDiffHandler
{
    internal static async Task<CliCommandResult> ExecuteAsync(DefinitionAnchorRequest command, CliExecution invocation,
        CancellationToken cancellationToken)
    {
        ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
        int maximumBytes = invocation.Io.MaximumBytes;
        Definition baseline = (await CliDefinitionSource.LoadAsync(files, maximumBytes, command.Against!, acceptRuntime: true, cancellationToken).ConfigureAwait(continueOnCapturedContext: false)).Definition;
        string candidatePath = await files.DiscoverSourceAsync(root: command.Root ?? ".", source: command.Source, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        Definition candidate = (await CliDefinitionSource.LoadAsync(files, maximumBytes, candidatePath, acceptRuntime: true, cancellationToken).ConfigureAwait(continueOnCapturedContext: false)).Definition;

        DefinitionRevisionComparisonReport report = DefinitionRevisionComparison.Compare(baseline: baseline, candidate: candidate, cancellationToken);
        return CliResults.Success() with
        {
            DefinitionDigest = candidate.Digest.Value,
            Preparation = "not-evaluated",
            RevisionDiff = MachineDiff(report)
        };
    }

    private static CliMachineRevisionDiff MachineDiff(DefinitionRevisionComparisonReport report)
    {
        int behavioralCount = 0;
        int displayOnlyCount = 0;
        foreach (DefinitionRevisionChange item in report.Changes)
        {
            if (item.Impact == DefinitionRevisionImpactKind.Behavioral) behavioralCount++;
            else displayOnlyCount++;
        }

        const int maxItems = 256;
        CliMachineRevisionChange[] changes = report.Changes
            .Take(maxItems)
            .Select(change => new CliMachineRevisionChange(
                Impact: change.Impact == DefinitionRevisionImpactKind.Behavioral ? "behavioral" : "display-only",
                Category: change.Category,
                SchemaPath: change.Path.Length <= 256 ? change.Path : change.Path[..256],
                Detail: change.Detail is { Length: > 0 } detail
                    ? detail.Length <= 96 ? detail : detail[..96]
                    : null))
            .ToArray();

        return new()
        {
            BaselineFamilyId = report.BaselineFamilyId.ToString("D"),
            BaselineRevision = report.BaselineRevision,
            BaselineDigest = report.BaselineDigest,
            CandidateFamilyId = report.CandidateFamilyId.ToString("D"),
            CandidateRevision = report.CandidateRevision,
            CandidateDigest = report.CandidateDigest,
            SameFamily = report.SameFamily,
            CanonicalIdentical = report.CanonicalIdentical,
            HasBehavioralChanges = report.HasBehavioralChanges,
            HasDisplayOnlyChanges = report.HasDisplayOnlyChanges,
            BehavioralCount = behavioralCount,
            DisplayOnlyCount = displayOnlyCount,
            TotalChanges = report.Changes.Count,
            Truncated = report.Changes.Count > maxItems,
            Changes = changes
        };
    }
}
