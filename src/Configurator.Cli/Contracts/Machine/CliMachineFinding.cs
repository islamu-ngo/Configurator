using System.Text.Json.Serialization;

namespace Configurator.Cli.Contracts.Machine;

internal sealed record CliMachineFinding(string Classification, string Code,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CliMachineFindingSource? Source,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CliMachineFindingSchema? Schema);
