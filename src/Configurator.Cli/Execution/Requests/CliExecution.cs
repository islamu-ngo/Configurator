using Configurator.Artifacts.Profiles;

namespace Configurator.Cli.Execution.Requests;

/// <summary>Invocation-scoped capabilities supplied by hosting. No parser, raw arguments or console.</summary>
internal sealed class CliExecution
{
    internal required CliIo Io { get; init; }
    internal required CliOutcomeLedger Ledger { get; init; }
    internal required Func<bool> ProtectedWriteAvailable { get; init; }
    internal required Func<string, IProfileVaultStore> ProfileStore { get; init; }
    internal required Func<IOsKeyringProvider> ProfileKeyring { get; init; }
}
