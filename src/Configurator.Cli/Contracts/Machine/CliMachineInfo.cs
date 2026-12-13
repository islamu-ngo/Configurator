namespace Configurator.Cli.Contracts.Machine;

internal sealed record CliMachineSchemaDescriptor(string Kind, string Id, string FileName, string Digest);

internal sealed record CliMachineSchemaCatalog(IReadOnlyList<CliMachineSchemaDescriptor> Schemas);

internal sealed record CliMachineInfo
{
    public required string Application { get; init; }
    public required string Version { get; init; }
    public required string Profile { get; init; }
    public required string AuthoringContractVersion { get; init; }
    public required string RuntimeSchemaVersion { get; init; }
    public required string AnswerContractVersion { get; init; }
    public required string FixtureContractVersion { get; init; }
    public required string CommandEnvelopeVersion { get; init; }
    public required bool ProtectedWriteAvailable { get; init; }
    public required IReadOnlyList<CliMachineSchemaDescriptor> Schemas { get; init => field = Array.AsReadOnly(value.ToArray()); }
    public required IReadOnlyList<string> Capabilities { get; init => field = Array.AsReadOnly(value.ToArray()); }
}
