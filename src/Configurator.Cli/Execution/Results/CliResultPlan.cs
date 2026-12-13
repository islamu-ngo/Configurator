using Configurator.Cli.Rendering.Machine;

namespace Configurator.Cli.Execution.Results;

internal static class CliResultPlan
{
    internal static bool Fits(int maximumOutputBytes, CliReceiptContext command, CliCommandResult result) =>
        CliMachineOutput.Serialize(command, result, int.MaxValue).Length <= maximumOutputBytes;

    // Reserve optional detail and bounded operational diagnostics before any publication.
    internal static void EnsureCapacity(int maximumOutputBytes, CliReceiptContext command, CliCommandResult result)
    {
        CliCommandResult largest = result with
        {
            Exit = CliExitCode.Internal,
            Completion = "cancelled",
            Cleanup = "not-required",
            Artifacts = result.Artifacts.Select(artifact => artifact with
            {
                WriteStatus = "not-attempted",
                Installation = "not-established",
                Verification = "not-applicable"
            }).ToArray(),
            Diagnostics = Enumerable.Range(start: 0, count: 16).Select(_ => new CliMachineDiagnostic(Code: new string('x', 96),
                Path: "/" + new string('x', 255), Severity: "warning")).ToArray()
        };
        byte[] bytes = CliMachineOutput.Serialize(command with { Detail = null }, largest, 65_536);
        if (bytes.Length + 8192 > maximumOutputBytes) throw new IOException("receipt-capacity-unavailable");
    }
}
