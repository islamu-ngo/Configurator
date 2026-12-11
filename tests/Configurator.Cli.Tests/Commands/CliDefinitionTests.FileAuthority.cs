using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

namespace Configurator.Cli.Tests;

public sealed partial class CliDefinitionTests
{
    [Test]
    public async Task ActualProgramCreatesCandidateWithoutReplacingPublicSource()
    {
        using var files = new DefinitionTestDirectory();
        await ExecuteAsync(["definition", "init", "--root", files.Root, "--project-id", "example.service",
            "--name", "Example Service", "--application-version", "1.0.0", "--machine"]);
        await ExecuteAsync(["definition", "build", "--root", files.Root, "--machine"]);
        string source = files.Path("configurator.yaml");
        byte[] changed = Encoding.UTF8.GetBytes("# source comment\r\n" + File.ReadAllText(source).Replace("Example Service", "Candidate Service", StringComparison.Ordinal));
        File.WriteAllBytes(source, changed);
        string candidate = files.Path("candidate.yaml");
        byte[] receipt = await ExecuteAsync(["definition", "revise", "--root", files.Root, "--output", candidate, "--machine"]);
        await Assert.That(File.ReadAllBytes(source).AsSpan().SequenceEqual(changed)).IsTrue();
        await Assert.That(DefinitionSourceCodec.ParseYaml(File.ReadAllBytes(candidate)).Revision).IsEqualTo(2);
        await Assert.That(Encoding.UTF8.GetString(receipt).Contains(files.Root, StringComparison.Ordinal)).IsFalse();
        using JsonDocument result = JsonDocument.Parse(receipt);
        await Assert.That(result.RootElement.GetProperty("artifacts")[0].GetProperty("writeStatus").GetString()).IsEqualTo("written");

        static async Task<byte[]> ExecuteAsync(string[] arguments)
        {
            var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Configurator.Cli.exe" : "Configurator.Cli"))
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            using var process = new Process { StartInfo = start };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var output = new MemoryStream();
            using var error = new MemoryStream();
            if (!process.Start()) throw new InvalidOperationException("cli-start-failed");
            try
            {
                process.StandardInput.Close();
                Task stdout = process.StandardOutput.BaseStream.CopyToAsync(output, timeout.Token);
                Task stderr = process.StandardError.BaseStream.CopyToAsync(error, timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                await Task.WhenAll(stdout, stderr).WaitAsync(timeout.Token);
                await Assert.That(process.ExitCode).IsEqualTo(0);
                await Assert.That(error.Length).IsEqualTo(0);
                byte[] receipt = output.ToArray();
                await Assert.That(CliMachineContractVerifier.Validate(receipt)).IsEmpty();
                return receipt;
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(CancellationToken.None);
                }
            }
        }
    }

    [Test]
    public async Task EditorSaveDuringCandidateCommitPreservesBothIndependentSources()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files)).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.yaml");
        string candidate = files.Path("candidate.yaml");
        string changed = File.ReadAllText(source).Replace("Example Service", "Candidate Service", StringComparison.Ordinal);
        File.WriteAllText(source, changed);
        byte[] expected = Encoding.UTF8.GetBytes(changed.Replace("\"revision\": 1", "\"revision\": 2", StringComparison.Ordinal));
        byte[] editorSave = Encoding.UTF8.GetBytes(changed.Replace("Candidate Service", "New Editor Service", StringComparison.Ordinal));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        io.AuthoringFiles = new ControlledAuthoringFiles
        {
            BeforeCommit = async token =>
            {
                entered.SetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            }
        };
        Task<CliExitCode> revision = io.RunAsync("definition", "revise", "--root", files.Root, "--output", candidate, "--machine");
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            File.WriteAllBytes(source, editorSave);
        }
        finally { release.TrySetResult(); }
        await Assert.That(await revision.WaitAsync(TimeSpan.FromSeconds(10))).IsEqualTo(CliExitCode.Success);
        await Assert.That(File.ReadAllBytes(source).AsSpan().SequenceEqual(editorSave)).IsTrue();
        await Assert.That(File.ReadAllBytes(candidate).AsSpan().SequenceEqual(expected)).IsTrue();
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        using JsonDocument receipt = JsonDocument.Parse(io.StandardOutput);
        JsonElement artifact = receipt.RootElement.GetProperty("artifacts")[0];
        await Assert.That(artifact.GetProperty("writeStatus").GetString()).IsEqualTo("written");
        await Assert.That(artifact.GetProperty("installation").GetString()).IsEqualTo("not-applicable");
        await Assert.That(artifact.GetProperty("verification").GetString()).IsEqualTo("not-applicable");
    }

    [Test]
    [Arguments("source")]
    [Arguments("relative-source")]
    [Arguments("configurator.yaml")]
    [Arguments("configurator.yml")]
    [Arguments("configurator.json")]
    [Arguments("existing")]
    [Arguments("link")]
    public async Task CandidateRefusesSourceDiscoveryExistingAndLinkedDestinations(string destination)
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files)).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.yaml");
        byte[] changed = Encoding.UTF8.GetBytes(File.ReadAllText(source).Replace("Example Service", "Changed Service", StringComparison.Ordinal));
        File.WriteAllBytes(source, changed);
        string output = destination switch
        {
            "source" => source,
            "relative-source" => files.Path("child/../configurator.yaml"),
            "existing" => files.Path("candidate.yaml"),
            "link" => files.Path("linked.yaml"),
            _ => files.Path("other/" + destination)
        };
        if (destination == "existing") File.WriteAllText(output, "editor-owned");
        if (destination == "link") File.CreateSymbolicLink(output, source);
        await Assert.That(await io.RunAsync("definition", "revise", "--root", files.Root, "--output", output, "--machine"))
            .IsEqualTo(CliExitCode.Data);
        await Assert.That(File.ReadAllBytes(source).AsSpan().SequenceEqual(changed)).IsTrue();
        if (destination == "existing") await Assert.That(File.ReadAllText(output)).IsEqualTo("editor-owned");
        if (destination.StartsWith("configurator.", StringComparison.Ordinal)) await Assert.That(File.Exists(output)).IsFalse();
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput).Contains(files.Root, StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task CanonicallyUnchangedCommentsDoNotCreateCandidateOrRewriteSource()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files)).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.yaml");
        byte[] comments = [0xef, 0xbb, 0xbf, .. Encoding.UTF8.GetBytes("# retain comments\r\n" + File.ReadAllText(source).Replace("\n", "\r\n", StringComparison.Ordinal))];
        File.WriteAllBytes(source, comments);
        string candidate = files.Path("candidate.yaml");
        foreach (string[] output in new[] { Array.Empty<string>(), new[] { "--output", candidate } })
        {
            await Assert.That(await io.RunAsync(["definition", "revise", "--root", files.Root, "--machine", .. output]))
                .IsEqualTo(CliExitCode.Success);
            await Assert.That(File.ReadAllBytes(source).AsSpan().SequenceEqual(comments)).IsTrue();
            await Assert.That(File.Exists(candidate)).IsFalse();
            using JsonDocument receipt = JsonDocument.Parse(io.StandardOutput);
            await Assert.That(receipt.RootElement.GetProperty("artifacts")[0].GetProperty("writeStatus").GetString()).IsEqualTo("none");
        }
    }

    [Test]
    [Arguments("discover")]
    [Arguments("source")]
    [Arguments("anchor-exists")]
    [Arguments("anchor-read")]
    [Arguments("fork")]
    [Arguments("environment")]
    [Arguments("schema")]
    [Arguments("schema-reference")]
    [Arguments("initial-exists")]
    [Arguments("staging")]
    public async Task EveryAuthoringFileRouteHonorsInvocationDenial(string route)
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files)).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.yaml");
        string anchor = files.Path("dist/configurator/revisions/1.json");
        byte[] original = File.ReadAllBytes(source);
        string schema = files.Path("schema.json");
        string reference = files.Path("reference.json");
        string example = files.Path(".env.example");
        File.WriteAllText(schema, """{"type":"object","additionalProperties":false,"properties":{"enabled":{"$ref":"reference.json"}}}""");
        File.WriteAllText(reference, """{"type":"boolean"}""");
        File.WriteAllText(example, "SERVICE_NAME=synthetic-value-not-for-diagnostics\n");
        var boundary = new ControlledAuthoringFiles
        {
            DenyDiscovery = route == "discover",
            DenyExistsPath = route switch { "anchor-exists" => anchor, "initial-exists" => source, _ => null },
            DenyReadPath = route switch
            {
                "source" or "fork" => source,
                "anchor-read" => anchor,
                "environment" => example,
                "schema" => schema,
                "schema-reference" => reference,
                _ => null
            },
            DenyPrepare = route == "staging"
        };
        io.AuthoringFiles = boundary;
        CliExitCode exit = route switch
        {
            "fork" => await io.RunAsync("definition", "init", "--fork-from", source, "--output", files.Path("fork.yaml"), "--machine"),
            "environment" => await InitializeAsync(io, files, "--from-env-example", example, "--output", files.Path("scaffold.yaml")),
            "schema" or "schema-reference" => await InitializeAsync(io, files, "--from-schema", schema, "--output", files.Path("scaffold.yaml")),
            "initial-exists" => await InitializeAsync(io, files),
            "staging" => await io.RunAsync("definition", "build", "--source", source, "--output", files.Path("candidate.json"), "--machine"),
            _ => await io.RunAsync("definition", "check", "--root", files.Root, "--machine")
        };
        await Assert.That(exit).IsEqualTo(CliExitCode.Io);
        await Assert.That(boundary.Rejected).IsTrue();
        await Assert.That(File.ReadAllBytes(source).AsSpan().SequenceEqual(original)).IsTrue();
        await Assert.That(File.Exists(files.Path("scaffold.yaml")) || File.Exists(files.Path("fork.yaml")) || File.Exists(files.Path("candidate.json"))).IsFalse();
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        string receipt = Encoding.UTF8.GetString(io.StandardOutput);
        await Assert.That(receipt.Contains(files.Root, StringComparison.Ordinal)).IsFalse();
        await Assert.That(receipt.Contains("synthetic-value-not-for-diagnostics", StringComparison.Ordinal)).IsFalse();
        await Assert.That(boundary.Returned.All(bytes => bytes.Span.IndexOfAnyExcept((byte)0) < 0)).IsTrue();
    }

    [Test]
    public async Task NonAuthoringFixtureCannotAcquireAmbientPublicFileAuthority()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture();
        await Assert.That(await InitializeAsync(io, files)).IsEqualTo(CliExitCode.Io);
        await Assert.That(File.Exists(files.Path("configurator.yaml"))).IsFalse();
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
    }

    [Test]
    [Arguments("source")]
    [Arguments("anchor")]
    [Arguments("fork")]
    [Arguments("environment")]
    [Arguments("schema")]
    [Arguments("schema-reference")]
    [Arguments("staging")]
    public async Task ReducedInvocationLimitBoundsEveryPublicReadAndWrite(string route)
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files)).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.yaml");
        byte[] original = File.ReadAllBytes(source);
        string anchor = files.Path("dist/configurator/revisions/1.json");
        File.AppendAllText(anchor, new string(' ', original.Length + 1));
        string example = files.Path(".env.example");
        File.WriteAllText(example, "SERVICE_NAME=synthetic-value\n");
        string schema = files.Path("schema.json");
        File.WriteAllText(schema, """{"type":"object","additionalProperties":false,"properties":{"enabled":{"$ref":"reference.json"}}}""");
        File.WriteAllText(files.Path("reference.json"), """{"type":"boolean"}""" + new string(' ', 512));
        io.MaximumBytes = route switch
        {
            "source" or "fork" => original.Length - 1,
            "anchor" => original.Length,
            "environment" => 8,
            "schema" => 16,
            "schema-reference" => 256,
            _ => 64
        };
        io.AuthoringFiles = new ControlledAuthoringFiles();
        CliExitCode exit = route switch
        {
            "fork" => await io.RunAsync("definition", "init", "--fork-from", source, "--output", files.Path("fork.yaml"), "--machine"),
            "environment" or "staging" => await InitializeAsync(io, files, "--from-env-example", example, "--output", files.Path("candidate.yaml")),
            "schema" or "schema-reference" => await InitializeAsync(io, files, "--from-schema", schema, "--output", files.Path("candidate.yaml")),
            _ => await io.RunAsync("definition", "check", "--root", files.Root, "--machine")
        };
        await Assert.That(exit).IsEqualTo(CliExitCode.Data);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("definition-source-bound");
        await Assert.That(File.ReadAllBytes(source).AsSpan().SequenceEqual(original)).IsTrue();
        await Assert.That(File.Exists(files.Path("candidate.yaml")) || File.Exists(files.Path("fork.yaml"))).IsFalse();
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
    }

    [Test]
    public async Task SchemaAggregateAndDocumentCeilingsSurviveCapabilityMigration()
    {
        using var files = new DefinitionTestDirectory();
        string schema = files.Path("schema.json");
        string reference = files.Path("reference.json");
        string root = """{"type":"object","additionalProperties":false,"properties":{"enabled":{"$ref":"reference.json"}}}""";
        string child = """{"type":"boolean"}""" + new string(' ', 80);
        File.WriteAllText(schema, root);
        File.WriteAllText(reference, child);
        var boundary = new ControlledAuthoringFiles();
        var io = new CliFixture { AuthoringFiles = boundary, MaximumBytes = 128 };
        await Assert.That(await InitializeAsync(io, files, "--from-schema", schema)).IsEqualTo(CliExitCode.Data);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("schema-reference-bound");
        await Assert.That(boundary.Returned.All(bytes => bytes.Span.IndexOfAnyExcept((byte)0) < 0)).IsTrue();

        var properties = new JsonObject();
        for (int index = 0; index < 64; index++)
        {
            string name = "reference" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".json";
            properties["field" + index.ToString(System.Globalization.CultureInfo.InvariantCulture)] = new JsonObject { ["$ref"] = name };
            File.WriteAllText(files.Path(name), """{"type":"boolean"}""");
        }
        File.WriteAllText(schema, new JsonObject { ["type"] = "object", ["additionalProperties"] = false, ["properties"] = properties }.ToJsonString());
        io.MaximumBytes = 4 * 1024 * 1024;
        await Assert.That(await InitializeAsync(io, files, "--from-schema", schema)).IsEqualTo(CliExitCode.Data);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("schema-reference-bound");
        await Assert.That(File.Exists(files.Path("configurator.yaml"))).IsFalse();
    }

    private sealed class ControlledAuthoringFiles : ICliAuthoringFiles
    {
        private readonly PublicDefinitionFiles _native = new();
        internal bool DenyDiscovery { get; init; }
        internal string? DenyReadPath { get; init; }
        internal string? DenyExistsPath { get; init; }
        internal bool DenyPrepare { get; init; }
        internal Func<CancellationToken, Task>? BeforeCommit { get; init; }
        internal bool Rejected { get; private set; }
        internal List<ReadOnlyMemory<byte>> Returned { get; } = [];

        public ValueTask<string> DiscoverSourceAsync(string root, string? source, CancellationToken cancellationToken)
        {
            Reject(DenyDiscovery);
            return _native.DiscoverSourceAsync(root, source, cancellationToken);
        }

        public async ValueTask<CliInputBuffer> ReadAsync(string path, int maximumBytes, CancellationToken cancellationToken)
        {
            Reject(Path.GetFullPath(path) == DenyReadPath);
            CliInputBuffer input = await _native.ReadAsync(path, maximumBytes, cancellationToken);
            Returned.Add(input.Bytes);
            return input;
        }

        public ValueTask<bool> ExistsAsync(string path, CancellationToken cancellationToken)
        {
            Reject(Path.GetFullPath(path) == DenyExistsPath);
            return _native.ExistsAsync(path, cancellationToken);
        }

        public ICliPublicFilePreparation PrepareCreate(string path, ReadOnlyMemory<byte> bytes, int maximumBytes, bool acceptIdentical)
        {
            Reject(DenyPrepare);
            return new ControlledPreparation(_native.PrepareCreate(path, bytes, maximumBytes, acceptIdentical), BeforeCommit);
        }

        private void Reject(bool denied)
        {
            if (!denied) return;
            Rejected = true;
            throw new UnauthorizedAccessException();
        }

        private sealed class ControlledPreparation(ICliPublicFilePreparation native,
            Func<CancellationToken, Task>? beforeCommit) : ICliPublicFilePreparation
        {
            public ValueTask StageAsync(CancellationToken cancellationToken) => native.StageAsync(cancellationToken);
            public async ValueTask<bool> CommitAsync(CancellationToken cancellationToken)
            {
                if (beforeCommit is not null) await beforeCommit(cancellationToken);
                return await native.CommitAsync(cancellationToken);
            }
            public void Dispose() => native.Dispose();
        }
    }
}
