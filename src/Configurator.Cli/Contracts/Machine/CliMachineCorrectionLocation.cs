namespace Configurator.Cli.Contracts.Machine;

internal sealed record CliMachineCorrectionLocation(long InputRevision, string FieldId,
    IReadOnlyList<CliMachineLocationSegment> Segments);
