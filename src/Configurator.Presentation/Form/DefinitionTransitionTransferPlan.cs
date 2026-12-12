namespace Configurator.Presentation;

using Configurator.Core;
using Configurator.Core.Definitions;

/// <summary>Public schema coordinates and presence facts only; no retained answer or value reader.</summary>
public sealed record DefinitionTransferCandidate
{
    public required int Id { get; init; }
    public required DefinitionPath? Source { get; init; }
    public required DefinitionPath Target { get; init; }
    public required string SourceTitle { get; init; }
    public required string TargetTitle { get; init; }
    public required bool RequiresMasking { get; init; }
    public required bool DestinationProvided { get; init; }
    public required bool SelectedByDefault { get; init; }
}

/// <summary>An immutable, value-free review bound to one form lifecycle and exact answer revision.</summary>
public sealed class DefinitionTransitionTransferPlan
{
    internal DefinitionTransitionTransferPlan(object owner, long generation,
        long inputRevision, string? targetOption, IEnumerable<DefinitionTransferCandidate> candidates)
    {
        Owner = owner;
        Generation = generation;
        InputRevision = inputRevision;
        TargetOption = targetOption;
        Candidates = Array.AsReadOnly(candidates.ToArray());
    }

    internal object Owner { get; }
    internal long Generation { get; }
    public long InputRevision { get; }
    public string? TargetOption { get; }
    public IReadOnlyList<DefinitionTransferCandidate> Candidates { get; }
}

public sealed record DefinitionTransferResult(bool Succeeded, string Code, long InputRevision)
{
    public bool ObserverFailed { get; init; }
}
