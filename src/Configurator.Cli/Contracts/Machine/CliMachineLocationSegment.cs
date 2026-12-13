using System.Text.Json.Serialization;

namespace Configurator.Cli.Contracts.Machine;

internal sealed record CliMachineLocationSegment(string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PropertyName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Index);
