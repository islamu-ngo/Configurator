namespace Configurator.Cli;

internal sealed record CliMachineFindingSource
{
    public CliMachineFindingSource(IReadOnlyList<int> ordinals) => Ordinals = Array.AsReadOnly(ordinals.ToArray());
    public IReadOnlyList<int> Ordinals { get; }
}
