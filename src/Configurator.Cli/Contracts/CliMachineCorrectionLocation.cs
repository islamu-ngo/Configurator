namespace Configurator.Cli;

internal sealed record CliMachineCorrectionLocation(long InputRevision, string FieldId,
    IReadOnlyList<CliMachineLocationSegment> Segments);
