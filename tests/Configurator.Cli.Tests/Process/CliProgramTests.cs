using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Configurator.Cli.Tests;

internal sealed partial class CliProgramTests
{
    [Test]
    [Arguments("missing-value", "arguments-invalid")]
    [Arguments("mode-conflict", "mode-conflict")]
    [Arguments("duplicate", "option-duplicate")]
    [Arguments("missing-input", "input-required")]
    [Arguments("unknown-operation", "operation-unknown")]
    [Arguments("registration-only", "operation-unknown")]
    public async Task MalformedExecutableRoutesReturnOneValueFreeUsageEnvelope(string scenario, string code)
    {
        using var files = new NativeFixture();
        string[] arguments = scenario switch
        {
            "missing-value" => ["artifact", "validate", "--definition="],
            "mode-conflict" => ["doctor", "--text"],
            "duplicate" => ["doctor", "--machine"],
            "missing-input" => ["artifact", "validate", "--definition", files.Definition, "--artifact", "config"],
            "unknown-operation" => ["artifact", "synthetic-private-operation"],
            "registration-only" => ["artifact", "cli"],
            _ => throw new InvalidOperationException("unknown-scenario")
        };
        ProcessResult result = await ExecuteAsync([.. arguments, "--machine"]).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(64);
        await Assert.That(result.StandardError).IsEmpty();
        await Assert.That(CliMachineContractVerifier.Validate(result.StandardOutput)).IsEmpty();
        await Assert.That(result.StandardOutput.Count(value => value == (byte)'\n')).IsEqualTo(1);
        string output = Encoding.UTF8.GetString(result.StandardOutput);
        await Assert.That(output).DoesNotContain(files.Definition);
        await Assert.That(output).DoesNotContain("synthetic-private-operation");
        using JsonDocument receipt = JsonDocument.Parse(result.StandardOutput);
        await Assert.That(receipt.RootElement.GetProperty("exitCode").GetInt32()).IsEqualTo(64);
        await Assert.That(receipt.RootElement.GetProperty("diagnostics")[0].GetProperty("code").GetString()).IsEqualTo(code);
        await Assert.That(receipt.RootElement.GetProperty("artifacts").GetArrayLength()).IsEqualTo(0);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task MachineModeBeforeOrAfterCommandProducesOneEnvelope(bool before)
    {
        ProcessResult result = await ExecuteAsync(before ? ["--machine", "doctor"] : ["doctor", "--machine"]).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.StandardError).IsEmpty();
        await Assert.That(CliMachineContractVerifier.Validate(result.StandardOutput)).IsEmpty();
        await Assert.That(result.StandardOutput.Count(value => value == (byte)'\n')).IsEqualTo(1);
    }

    [Test]
    public async Task TerminalStdinRejectsWithoutWaitingForEof()
    {
        if (!OperatingSystem.IsLinux())
        {
            ReportCohort(scenario: "terminal-stdin", outcome: "unexecuted requires-linux-script; protected-create refusal is checked separately");
            return;
        }
        using var files = new NativeFixture();
        string[] command = [Path.Combine(path1: AppContext.BaseDirectory, path2: "Configurator.Cli"),
            "artifact", "validate", "--definition", files.Definition,
            "--artifact", "config", "--input", "-", "--machine"];
        ProcessResult result = await ExecuteHostAsync("/usr/bin/script",
            ["-q", "-e", "-c", "TERM=xterm-256color exec " + string.Join(' ', command.Select(ShellQuote)), "/dev/null"]).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.ExitCode).IsEqualTo(74);
        await Assert.That(result.StandardError).IsEmpty();
        byte[] receipt = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(result.StandardOutput)
            .Replace(oldValue: "\r\n", newValue: "\n", StringComparison.Ordinal));
        await Assert.That(CliMachineContractVerifier.Validate(receipt)).IsEmpty();
        await Assert.That(receipt.Count(value => value == (byte)'\n')).IsEqualTo(1);
    }

    [Test]
    public async Task RegularFileStdinAndStdoutPreserveArtifactAndReceipt()
    {
        if (!OperatingSystem.IsLinux())
        {
            ReportCohort(scenario: "shell-file-redirection", outcome: "unexecuted requires-linux-shell; protected-create refusal is checked separately");
            return;
        }
        using var files = new NativeFixture();
        string artifactPath = Path.Combine(Path.GetDirectoryName(files.Input)!, "service ' config.json");
        string receiptPath = Path.Combine(Path.GetDirectoryName(files.Input)!, "receipt ' result.json");
        string[] command = [Path.Combine(path1: AppContext.BaseDirectory, path2: "Configurator.Cli"),
            "artifact", "create", "--definition", files.Definition,
            "--artifact", "config", "--input", "-", "--output", artifactPath, "--machine"];
        ProcessResult result = await ExecuteHostAsync("/bin/sh",
            ["-c", "exec " + string.Join(' ', command.Select(ShellQuote))
                + " < " + ShellQuote(files.Input) + " > " + ShellQuote(receiptPath)]).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.StandardOutput).IsEmpty();
        await Assert.That(result.StandardError).IsEmpty();
        await Assert.That((await File.ReadAllBytesAsync(artifactPath).ConfigureAwait(continueOnCapturedContext: true))
            .SequenceEqual("""{"enabled":true,"name":"private-answer-marker"}"""u8.ToArray())).IsTrue();
        byte[] receipt = await File.ReadAllBytesAsync(receiptPath).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(CliMachineContractVerifier.Validate(receipt)).IsEmpty();
        await Assert.That(receipt.Count(value => value == (byte)'\n')).IsEqualTo(1);
        using JsonDocument document = JsonDocument.Parse(receipt);
        await Assert.That(document.RootElement.GetProperty("artifacts")[0].GetProperty("writeStatus").GetString())
            .IsEqualTo("written");
        await Assert.That(document.RootElement.GetProperty("artifacts")[0].GetProperty("installation").GetString())
            .IsEqualTo("established");
        await Assert.That(document.RootElement.GetProperty("artifacts")[0].GetProperty("verification").GetString())
            .IsEqualTo("succeeded");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task FrameworkParseFailureCannotDiscloseInputPaths(bool machine)
    {
        string marker = Guid.CreateVersion7().ToString("N");
        ProcessResult result = await ExecuteAsync(
            ["artifact", "diff", "--definition", "definition.json", "--artifact", "config", "--input", $"/synthetic/{marker}.json",
             "--baseline", "-x", machine ? "--machine" : "--text"]).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(Encoding.UTF8.GetString(result.StandardOutput)).DoesNotContain(marker);
        await Assert.That(Encoding.UTF8.GetString(result.StandardError)).DoesNotContain(marker);
        await Assert.That(result.ExitCode).IsEqualTo(64);
        if (machine)
            await Assert.That(CliMachineContractVerifier.Validate(result.StandardOutput)).IsEmpty();
    }

    [Test]
    public async Task RestrictedEnvironmentCannotReachExecutableStandardOutput()
    {
        using var files = new NativeFixture();
        ProcessResult result = await ExecuteAsync(files.Arguments(family: "artifact", operation: "create", artifact: "environment", "--output", "-")).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(Encoding.UTF8.GetString(result.StandardOutput)).DoesNotContain("private-answer-marker");
        await Assert.That(result.ExitCode).IsEqualTo(4);
    }

    [Test]
    public async Task PublicCatalogueStillReachesStandardOutput()
    {
        using var files = new NativeFixture();
        ProcessResult result = await ExecuteAsync(["catalogue", "describe", "--definition", files.Definition,
            "--key", "service.name", "--output", "-"]).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0);
        using JsonDocument catalogue = JsonDocument.Parse(result.StandardOutput);
        await Assert.That(catalogue.RootElement.GetProperty("id").GetString()).IsEqualTo("service.name");
    }

    [Test]
    public async Task MachineValidationNeverReturnsInputValuesOrPaths()
    {
        string path = Path.Combine(path1: Path.GetTempPath(), path2: "islamu-configurator-input-" + Guid.NewGuid().ToString("N"));
        string value = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        using var files = new NativeFixture();
        await File.WriteAllTextAsync(path: path, contents: JsonSerializer.Serialize(new
        {
            answerContractVersion = "0.0.1",
            values = new Dictionary<string, string> { ["service.name"] = value },
            omitted = Array.Empty<string>()
        })).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            ProcessResult result = await ExecuteAsync(["artifact", "validate", "--definition", files.Definition,
                "--artifact", "environment", "--format", "dotenv", "--input", path, "--machine"]).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(result.ExitCode).IsEqualTo(0);
            await Assert.That(result.StandardError).IsEmpty();
            await Assert.That(CliMachineContractVerifier.Validate(result.StandardOutput)).IsEmpty();
            string output = Encoding.UTF8.GetString(result.StandardOutput);
            await Assert.That(output).DoesNotContain(value);
            await Assert.That(output).DoesNotContain(path);
            using JsonDocument document = JsonDocument.Parse(result.StandardOutput);
            await Assert.That(document.RootElement.GetProperty("artifacts")[0].GetProperty("sensitivity").GetString())
                .IsEqualTo("restricted");
        }
        finally { File.Delete(path); }
    }

    [Test]
    public async Task RestrictedExecutableFileOutputRequiresProvedHostProtection()
    {
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: "islamu-configurator-output-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string target = Path.Combine(path1: directory, path2: "deployment.env");
        using var files = new NativeFixture();
        try
        {
            ProcessResult result = await ExecuteAsync(files.Arguments(family: "artifact", operation: "create", artifact: "environment", "--output", target, "--machine")).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(result.StandardError).IsEmpty();
            await Assert.That(CliMachineContractVerifier.Validate(result.StandardOutput)).IsEmpty();
            await Assert.That(Encoding.UTF8.GetString(result.StandardOutput)).DoesNotContain("private-answer-marker");
            await Assert.That(result.ExitCode).IsEqualTo(OperatingSystem.IsLinux() ? 0 : 74);
            if (OperatingSystem.IsLinux())
            {
                await Assert.That(File.GetUnixFileMode(target)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
                byte[] original = await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true);
                ProcessResult overwrite = await ExecuteAsync(files.Arguments(family: "artifact", operation: "create", artifact: "environment", "--output", target, "--machine")).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(overwrite.ExitCode).IsEqualTo(74);
                using JsonDocument refusal = JsonDocument.Parse(overwrite.StandardOutput);
                await Assert.That(refusal.RootElement.GetProperty("artifacts")[0].GetProperty("writeStatus").GetString()).IsEqualTo("conflict");
                await Assert.That(refusal.RootElement.GetProperty("artifacts")[0].GetProperty("installation").GetString()).IsEqualTo("not-established");
                await Assert.That(refusal.RootElement.GetProperty("artifacts")[0].GetProperty("verification").GetString()).IsEqualTo("not-attempted");
                await Assert.That((await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).SequenceEqual(original)).IsTrue();
                await Assert.That(Directory.GetFileSystemEntries(directory)).IsEquivalentTo([target]);
            }
            else
            {
                using JsonDocument refusal = JsonDocument.Parse(result.StandardOutput);
                JsonElement artifact = refusal.RootElement.GetProperty("artifacts")[0];
                await Assert.That(artifact.GetProperty("writeStatus").GetString()).IsEqualTo("blocked");
                await Assert.That(artifact.GetProperty("installation").GetString()).IsEqualTo("not-established");
                await Assert.That(artifact.GetProperty("verification").GetString()).IsEqualTo("not-attempted");
                await Assert.That(Directory.GetFileSystemEntries(directory)).IsEmpty();
                ReportCohort(scenario: "protected-create", outcome: "unsupported-refusal-verified");
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    public async Task EmptyInvocationAndHelpShowAvailableCommands()
    {
        ProcessResult empty = await ExecuteAsync([]).ConfigureAwait(continueOnCapturedContext: true);
        ProcessResult help = await ExecuteAsync(["--help"]).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(empty.ExitCode).IsEqualTo(0);
        await Assert.That(empty.StandardError).IsEmpty();
        string usage = Encoding.UTF8.GetString(empty.StandardOutput);
        foreach (string family in CliContractSpecification.Operations.Keys)
            await Assert.That(usage).Contains(family);
        await Assert.That(help.ExitCode).IsEqualTo(0);
        await Assert.That(help.StandardOutput).IsEquivalentTo(empty.StandardOutput);
    }

    [Test]
    [Arguments("catalogue", "")]
    [Arguments("artifact", "validate")]
    [Arguments("schema", "export")]
    [Arguments("artifact", "import")]
    public async Task HelpDoesNotRequireOperationalInputsOrOutput(string family, string operation)
    {
        string[] arguments = operation.Length == 0
            ? [family, "--help"]
            : [family, operation, "--help"];
        ProcessResult human = await ExecuteAsync(arguments).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(human.ExitCode).IsEqualTo(0);
        await Assert.That(human.StandardOutput.Length).IsGreaterThan(0);
        await Assert.That(human.StandardError).IsEmpty();

        ProcessResult machine = await ExecuteAsync([.. arguments, "--machine"]).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(machine.ExitCode).IsEqualTo(0);
        await Assert.That(CliMachineContractVerifier.Validate(machine.StandardOutput)).IsEmpty();
    }

    [Test]
    public async Task IncompleteCommandsRenderHumanDiagnosticsWithoutChangingMachineDiagnostics()
    {
        var cases = new (string[] Arguments, string Code)[]
        {
            (["catalogue", "list"], "definition-required"),
            (["catalogue", "describe", "--definition", "definition.json"], "key-required"),
            (["artifact", "create"], "definition-required")
        };

        foreach ((string[] arguments, string code) in cases)
        {
            ProcessResult text = await ExecuteAsync(arguments).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(text.ExitCode).IsEqualTo(64);
            await Assert.That(text.StandardOutput).IsEmpty();
            string guidance = Encoding.UTF8.GetString(text.StandardError);
            await Assert.That(guidance).Contains(code);

            ProcessResult machine = await ExecuteAsync([.. arguments, "--machine"]).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(machine.ExitCode).IsEqualTo(64);
            await Assert.That(machine.StandardError).IsEmpty();
            await Assert.That(CliMachineContractVerifier.Validate(machine.StandardOutput)).IsEmpty();
            using JsonDocument result = JsonDocument.Parse(machine.StandardOutput);
            await Assert.That(result.RootElement.GetProperty("diagnostics")[0].GetProperty("code").GetString())
                .IsEqualTo(code);
        }

        ProcessResult rejected = await ExecuteAsync(["catalogue", "describe", "--key", "person@example.invalid"]).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(Encoding.UTF8.GetString(rejected.StandardError))
            .DoesNotContain("person@example.invalid");
    }

    [Test]
    public async Task OversizedMachineArgumentProducesOneUsageObjectWithoutStderr()
    {
        ProcessResult result = await ExecuteAsync(["doctor", "--machine", new string('x', 5_000)]).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.ExitCode).IsEqualTo(64);
        await Assert.That(result.StandardError).IsEmpty();
        await Assert.That(CliMachineContractVerifier.Validate(result.StandardOutput)).IsEmpty();
    }

    [Test]
    public async Task HostileArgumentsAreRejectedBeforeParserOutputCanRevealValues()
    {
        string value = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        string path = Path.Combine(path1: Path.GetTempPath(), path2: "credential-" + Guid.NewGuid().ToString("N"));
        var vectors = new[]
        {
            new[] { "doctor", "--machine", "--password", value },
            new[] { "artifact", "validate", "--machine", "--input", path },
            new[] { "doctor", "--machine", "\u001b]0;" + value + "\u0007" }
        };

        foreach (string[] arguments in vectors)
        {
            ProcessResult result = await ExecuteAsync(arguments).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(result.ExitCode).IsEqualTo(64);
            await Assert.That(result.StandardError).IsEmpty();
            await Assert.That(CliMachineContractVerifier.Validate(result.StandardOutput)).IsEmpty();
            string output = Encoding.UTF8.GetString(result.StandardOutput);
            await Assert.That(output).DoesNotContain(value);
            await Assert.That(output).DoesNotContain(path);
        }
    }

    [Test]
    public async Task ExecutableIgnoresUnrelatedAmbientCredentials()
    {
        string suffix = Guid.NewGuid().ToString("N");
        string name = "SERVICE_TOKEN_" + suffix;
        string value = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        ProcessResult result = await ExecuteAsync(["doctor", "--machine"], new Dictionary<string, string>
        {
            [name] = value,
            ["GITHUB_TOKEN"] = "synthetic-unrelated-token"
        }).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.StandardError).IsEmpty();
        await Assert.That(CliMachineContractVerifier.Validate(result.StandardOutput)).IsEmpty();
        string output = Encoding.UTF8.GetString(result.StandardOutput);
        await Assert.That(output).DoesNotContain(name);
        await Assert.That(output).DoesNotContain(value);
    }

    [Test]
    public async Task OversizedMachineArtifactProducesOneIoObjectWithoutStderr()
    {
        string path = Path.Combine(path1: Path.GetTempPath(), path2: "islamu-configurator-bound-" + Guid.NewGuid().ToString("N"));
        await File.WriteAllBytesAsync(path, new byte[(4 * 1024 * 1024) + 1]).ConfigureAwait(continueOnCapturedContext: true);
        using var files = new NativeFixture();
        try
        {
            ProcessResult result = await ExecuteAsync(["artifact", "validate", "--definition", files.Definition,
                "--artifact", "config", "--input", path, "--machine"]).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(result.ExitCode).IsEqualTo(74);
            await Assert.That(result.StandardError).IsEmpty();
            await Assert.That(CliMachineContractVerifier.Validate(result.StandardOutput)).IsEmpty();
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string ShellQuote(string value) => "'" + value.Replace(oldValue: "'", newValue: "'\"'\"'", StringComparison.Ordinal) + "'";

    private static async Task<ProcessResult> ExecuteHostAsync(string executable, IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo(executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        process.Exited += (_, _) => exited.TrySetResult();
        if (!process.Start()) throw new InvalidOperationException("process-start-failed");
        Task<byte[]> output = CliProcessOutput.ReadAllAsync(process.StandardOutput.BaseStream);
        Task<byte[]> error = CliProcessOutput.ReadAllAsync(process.StandardError.BaseStream);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            // Keep the parent's stdin open: a terminal read must reject without EOF.
            await exited.Task.WaitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: true);
            return new(process.ExitCode,
                StandardOutput: await output.WaitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: true),
                StandardError: await error.WaitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: true));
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

    private static async Task<ProcessResult> ExecuteAsync(
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var info = new ProcessStartInfo(Path.Combine(path1: AppContext.BaseDirectory,
            path2: OperatingSystem.IsWindows() ? "Configurator.Cli.exe" : "Configurator.Cli"))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        if (environment is not null)
        {
            foreach ((string name, string value) in environment)
                info.Environment[name] = value;
        }
        using var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        process.Exited += (_, _) => exited.TrySetResult();
        if (!process.Start()) throw new InvalidOperationException("process-start-failed");
        Task<byte[]> output = CliProcessOutput.ReadAllAsync(process.StandardOutput.BaseStream);
        Task<byte[]> error = CliProcessOutput.ReadAllAsync(process.StandardError.BaseStream);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            await exited.Task.WaitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: true);
            return new ProcessResult(process.ExitCode,
                StandardOutput: await output.WaitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: true),
                StandardError: await error.WaitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: true));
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

    private static void ReportCohort(string scenario, string outcome) => Console.WriteLine($"COHORT {scenario} {outcome}");

    private sealed record ProcessResult(int ExitCode, byte[] StandardOutput, byte[] StandardError);

    private sealed class NativeFixture : IDisposable
    {
        private readonly string _directory = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-cli-" + Guid.NewGuid().ToString("N"));
        internal NativeFixture()
        {
            Directory.CreateDirectory(_directory);
            Definition = Path.Combine(path1: _directory, path2: "definition.json");
            Input = Path.Combine(path1: _directory, path2: "answers.json");
            File.WriteAllText(path: Definition, contents: CliFixture.Definition);
            File.WriteAllText(path: Input, contents: CliFixture.Answers);
        }
        internal string Definition { get; }
        internal string Input { get; }
        internal string[] Arguments(string family, string operation, string artifact, params string[] options) =>
            [family, operation, "--definition", Definition, "--artifact", artifact, "--input", Input, .. options];
        public void Dispose() => Directory.Delete(_directory, recursive: true);
    }
}
