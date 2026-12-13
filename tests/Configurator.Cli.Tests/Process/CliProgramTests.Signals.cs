using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Configurator.Cli.Tests;

internal sealed partial class CliProgramTests
{
    [Test]
    [Arguments("TERM", false, false)]
    [Arguments("INT", false, false)]
    [Arguments("TERM", true, false)]
    [Arguments("TERM", false, true)]
    public async Task SignalDuringBoundedStdinReadPreservesFinalDelivery(string signalName, bool repeated, bool brokenOutput)
    {
        if (!OperatingSystem.IsLinux())
        {
            Console.WriteLine($"COHORT signal-{signalName} repeated={repeated} brokenOutput={brokenOutput} unexecuted requires-linux-signals");
            return;
        }
        using var files = new NativeFixture();
        var info = new ProcessStartInfo(Path.Combine(path1: AppContext.BaseDirectory, path2: "Configurator.Cli"))
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (string argument in new[] { "artifact", "validate", "--definition", files.Definition,
            "--artifact", "config", "--input", "-", "--machine" })
            info.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        process.Exited += (_, _) => exited.TrySetResult();
        if (!process.Start()) throw new InvalidOperationException("process-start-failed");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Task<byte[]> output = CliProcessOutput.ReadAllAsync(process.StandardOutput.BaseStream);
        Task<byte[]> error = CliProcessOutput.ReadAllAsync(process.StandardError.BaseStream);
        try
        {
            // This exceeds Linux's maximum pipe capacity: completion proves the child is consuming stdin.
            await process.StandardInput.BaseStream.WriteAsync(new byte[2 * 1024 * 1024], timeout.Token).ConfigureAwait(continueOnCapturedContext: true);
            if (brokenOutput) process.StandardOutput.Close();
            var signalInfo = new ProcessStartInfo("/bin/kill")
            {
                UseShellExecute = false
            };
            signalInfo.ArgumentList.Add("-" + signalName);
            signalInfo.ArgumentList.Add(process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (repeated) signalInfo.ArgumentList.Add(process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            using var signal = Process.Start(signalInfo) ?? throw new InvalidOperationException("signal-start-failed");
            await signal.WaitForExitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: true);
            await exited.Task.WaitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(process.ExitCode).IsEqualTo(brokenOutput ? 74 : 130);
            if (brokenOutput)
            {
                try { await output.WaitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: true); }
                catch (Exception exception) when (exception is IOException or ObjectDisposedException) { }
                await Assert.That(Encoding.UTF8.GetString(await error.WaitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: true)))
                    .IsEqualTo("configurator: result delivery failed\n");
            }
            else
            {
                byte[] receipt = await output.WaitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(await error.WaitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: true)).IsEmpty();
                await Assert.That(CliMachineContractVerifier.Validate(receipt)).IsEmpty();
                await Assert.That(receipt.Count(value => value == (byte)'\n')).IsEqualTo(1);
                using JsonDocument result = JsonDocument.Parse(receipt);
                await Assert.That(result.RootElement.GetProperty("completion").GetString()).IsEqualTo("cancelled");
            }
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            }
        }
    }
}
