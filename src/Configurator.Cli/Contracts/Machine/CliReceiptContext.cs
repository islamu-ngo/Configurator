namespace Configurator.Cli.Contracts.Machine;

/// <summary>Only validated public route and selection facts may participate in sizing and rendering.</summary>
internal sealed record CliReceiptContext
{
    internal required string Family { get; init; }
    internal required string Operation { get; init; }
    internal bool DryRun { get; init; }
    internal IReadOnlyList<string> Artifacts { get; init => field = Array.AsReadOnly(value.ToArray()); } = [];
    internal string? Detail { get; init; }
    internal int Offset { get; init; }
    internal int Limit { get; init; } = 16;
    internal string? ExpectedDetailDigest { get; init; }
    internal bool HasPaging => Detail is not null || Offset != 0 || Limit != 16 || ExpectedDetailDigest is not null;
}
