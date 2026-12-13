namespace Configurator.Cli.Contracts.Machine;

internal sealed record CliMachineEnvSchemaReport(string Dialect, IReadOnlyList<CliMachineEnvSchemaTransformation> Transformations);

internal sealed record CliMachineEnvSchemaTransformation(string Code, string Classification, string Location,
    CliMachineEnvSchemaOrigin Origin);

internal sealed record CliMachineEnvSchemaOrigin(int DocumentOrdinal, int Line, int Column, int EndColumn);
