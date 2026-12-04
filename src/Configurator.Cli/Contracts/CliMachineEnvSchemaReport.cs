namespace Configurator.Cli;

public sealed record CliMachineEnvSchemaReport(string Dialect, IReadOnlyList<CliMachineEnvSchemaTransformation> Transformations);

public sealed record CliMachineEnvSchemaTransformation(string Code, string Classification, string Location,
    CliMachineEnvSchemaOrigin Origin);

public sealed record CliMachineEnvSchemaOrigin(int DocumentOrdinal, int Line, int Column, int EndColumn);
