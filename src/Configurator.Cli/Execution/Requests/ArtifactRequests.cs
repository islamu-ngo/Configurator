using Configurator.Core.Definitions;

namespace Configurator.Cli.Execution.Requests;

internal sealed record ArtifactInput
{
    internal required string Definition { get; init; }
    internal required string Artifact { get; init; }
    internal required string Input { get; init; }
    internal string? Answers { get; init; }
    internal string InputRevision { get; init; } = "0";
    internal string? Format { get; init; }
}

internal sealed record ArtifactDestination(string? Output, bool DryRun);
internal sealed record RevisionBinding(DefinitionFieldId RevisionField, string ExpectedRevision);

internal sealed record ArtifactComposition(ArtifactInput Source, ArtifactDestination? Destination = null)
{
    internal RevisionBinding? Revision { get; init; }
    internal string? Baseline { get; init; }
    internal bool CoverageOnly { get; init; }
}

internal sealed record BundleRequest
{
    internal required string Definition { get; init; }
    internal required string[] Artifacts { get; init; }
    internal required string Input { get; init; }
    internal required string InputRevision { get; init; }
    internal ArtifactDestination? Destination { get; init; }
    internal bool Draft { get; init; }
    internal bool DryRun => Destination?.DryRun == true;
    internal string? Output => Destination?.Output;
}
