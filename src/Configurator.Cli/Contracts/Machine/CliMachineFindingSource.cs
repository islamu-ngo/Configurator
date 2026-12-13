namespace Configurator.Cli.Contracts.Machine;

internal sealed record CliMachineFindingSource
{
    public CliMachineFindingSource(IReadOnlyList<int> ordinals) => Ordinals = Array.AsReadOnly(ordinals.ToArray());
    public IReadOnlyList<int> Ordinals { get; }
}
