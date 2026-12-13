using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Cli.Tests;

internal sealed partial class CliDefinitionTests
{
    [Test]
    public async Task ActualProgramCreatesCandidateWithoutReplacingPublicSource()
    {
        using var files = new DefinitionTestDirectory();
        await ExecuteAsync(["definition", "init", "--root", files.Root, "--project-id", "example.service",
            "--name", "Example Service", "--application-version", "1.0.0", "--machine"]).ConfigureAwait(continueOnCapturedContext: true);
        await ExecuteAsync(["definition", "build", "--root", files.Root, "--machine"]).ConfigureAwait(continueOnCapturedContext: true);
        string source = files.Path("configurator.yaml");
        string original = await File.ReadAllTextAsync(source).ConfigureAwait(continueOnCapturedContext: true);
        byte[] changed = Encoding.UTF8.GetBytes("# source comment\r\n"
            + original.Replace(oldValue: "Example Service", newValue: "Candidate Service", StringComparison.Ordinal));
        await File.WriteAllBytesAsync(source, changed).ConfigureAwait(continueOnCapturedContext: true);
        string candidate = files.Path("candidate.yaml");
        byte[] receipt = await ExecuteAsync(["definition", "revise", "--root", files.Root, "--output", candidate, "--machine"]).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That((await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(changed)).IsTrue();
        await Assert.That(DefinitionSourceCodec.ParseYaml(await File.ReadAllBytesAsync(candidate).ConfigureAwait(continueOnCapturedContext: true)).Revision).IsEqualTo(2);
        await Assert.That(Encoding.UTF8.GetString(receipt).Contains(files.Root, StringComparison.Ordinal)).IsFalse();
        using JsonDocument result = JsonDocument.Parse(receipt);
        await Assert.That(result.RootElement.GetProperty("artifacts")[0].GetProperty("writeStatus").GetString()).IsEqualTo("written");

        static async Task<byte[]> ExecuteAsync(string[] arguments)
        {
            var start = new ProcessStartInfo(Path.Combine(path1: AppContext.BaseDirectory, path2: OperatingSystem.IsWindows() ? "Configurator.Cli.exe" : "Configurator.Cli"))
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
            if (!process.Start()) throw new InvalidOperationException("cli-start-failed");
            try
            {
                process.StandardInput.Close();
                Task<byte[]> stdout = CliProcessOutput.ReadAllAsync(process.StandardOutput.BaseStream, timeout.Token);
                Task<byte[]> stderr = CliProcessOutput.ReadAllAsync(process.StandardError.BaseStream, timeout.Token);
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: true);
                byte[][] streams = await Task.WhenAll(stdout, stderr).WaitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(process.ExitCode).IsEqualTo(0);
                await Assert.That(streams[1]).IsEmpty();
                byte[] receipt = streams[0];
                await Assert.That(CliMachineContractVerifier.Validate(receipt)).IsEmpty();
                return receipt;
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
                }
            }
        }
    }

    [Test]
    public async Task EditorSaveDuringCandidateCommitPreservesBothIndependentSources()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.yaml");
        string candidate = files.Path("candidate.yaml");
        string changed = (await File.ReadAllTextAsync(source).ConfigureAwait(continueOnCapturedContext: true)).Replace(oldValue: "Example Service", newValue: "Candidate Service", StringComparison.Ordinal);
        await File.WriteAllTextAsync(path: source, contents: changed).ConfigureAwait(continueOnCapturedContext: true);
        byte[] expected = Encoding.UTF8.GetBytes(changed.Replace(oldValue: "\"revision\": 1", newValue: "\"revision\": 2", StringComparison.Ordinal));
        byte[] editorSave = Encoding.UTF8.GetBytes(changed.Replace(oldValue: "Candidate Service", newValue: "New Editor Service", StringComparison.Ordinal));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        io.AuthoringFiles = new ControlledAuthoringFiles
        {
            BeforeCommit = async token =>
            {
                entered.SetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), token).ConfigureAwait(continueOnCapturedContext: true);
            }
        };
        Task<CliExitCode> revision = io.RunAsync("definition", "revise", "--root", files.Root, "--output", candidate, "--machine");
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            await File.WriteAllBytesAsync(source, editorSave).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { release.TrySetResult(); }
        await Assert.That(await revision.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That((await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(editorSave)).IsTrue();
        await Assert.That((await File.ReadAllBytesAsync(candidate).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(expected)).IsTrue();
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
        await Assert.That(await InitializeAsync(io, files).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.yaml");
        byte[] changed = Encoding.UTF8.GetBytes((await File.ReadAllTextAsync(source).ConfigureAwait(continueOnCapturedContext: true)).Replace(oldValue: "Example Service", newValue: "Changed Service", StringComparison.Ordinal));
        await File.WriteAllBytesAsync(source, changed).ConfigureAwait(continueOnCapturedContext: true);
        string output = destination switch
        {
            "source" => source,
            "relative-source" => files.Path("child/../configurator.yaml"),
            "existing" => files.Path("candidate.yaml"),
            "link" => files.Path("linked.yaml"),
            _ => files.Path("other/" + destination)
        };
        if (destination == "existing") await File.WriteAllTextAsync(path: output, contents: "editor-owned").ConfigureAwait(continueOnCapturedContext: true);
        if (destination == "link") File.CreateSymbolicLink(path: output, pathToTarget: source);
        await Assert.That(await io.RunAsync("definition", "revise", "--root", files.Root, "--output", output, "--machine").ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(CliExitCode.Data);
        await Assert.That((await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(changed)).IsTrue();
        if (destination == "existing") await Assert.That(await File.ReadAllTextAsync(output).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("editor-owned");
        if (destination.StartsWith("configurator.", StringComparison.Ordinal)) await Assert.That(File.Exists(output)).IsFalse();
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput).Contains(files.Root, StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task CanonicallyUnchangedCommentsDoNotCreateCandidateOrRewriteSource()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.yaml");
        string original = await File.ReadAllTextAsync(source).ConfigureAwait(continueOnCapturedContext: true);
        string withComments = "# retain comments\r\n" + original.Replace(oldValue: "\n", newValue: "\r\n", StringComparison.Ordinal);
        byte[] comments = [0xef, 0xbb, 0xbf, .. Encoding.UTF8.GetBytes(withComments)];
        await File.WriteAllBytesAsync(source, comments).ConfigureAwait(continueOnCapturedContext: true);
        string candidate = files.Path("candidate.yaml");
        foreach (string[] output in new[] { Array.Empty<string>(), new[] { "--output", candidate } })
        {
            await Assert.That(await io.RunAsync(["definition", "revise", "--root", files.Root, "--machine", .. output]).ConfigureAwait(continueOnCapturedContext: true))
                .IsEqualTo(CliExitCode.Success);
            await Assert.That((await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(comments)).IsTrue();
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
        await Assert.That(await InitializeAsync(io, files).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.yaml");
        string anchor = files.Path("dist/configurator/revisions/1.json");
        byte[] original = await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true);
        string schema = files.Path("schema.json");
        string reference = files.Path("reference.json");
        string example = files.Path(".env.example");
        await File.WriteAllTextAsync(path: schema, contents: """{"type":"object","additionalProperties":false,"properties":{"enabled":{"$ref":"reference.json"}}}""").ConfigureAwait(continueOnCapturedContext: true);
        await File.WriteAllTextAsync(path: reference, contents: """{"type":"boolean"}""").ConfigureAwait(continueOnCapturedContext: true);
        await File.WriteAllTextAsync(path: example, contents: "SERVICE_NAME=synthetic-value-not-for-diagnostics\n").ConfigureAwait(continueOnCapturedContext: true);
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
            "fork" => await io.RunAsync("definition", "init", "--fork-from", source, "--output", files.Path("fork.yaml"), "--machine").ConfigureAwait(continueOnCapturedContext: true),
            "environment" => await InitializeAsync(io, files, "--from-env-example", example, "--output", files.Path("scaffold.yaml")).ConfigureAwait(continueOnCapturedContext: true),
            "schema" or "schema-reference" => await InitializeAsync(io, files, "--from-schema", schema, "--output", files.Path("scaffold.yaml")).ConfigureAwait(continueOnCapturedContext: true),
            "initial-exists" => await InitializeAsync(io, files).ConfigureAwait(continueOnCapturedContext: true),
            "staging" => await io.RunAsync("definition", "build", "--source", source, "--output", files.Path("candidate.json"), "--machine").ConfigureAwait(continueOnCapturedContext: true),
            _ => await io.RunAsync("definition", "check", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)
        };
        await Assert.That(exit).IsEqualTo(CliExitCode.Io);
        await Assert.That(boundary.Rejected).IsTrue();
        await Assert.That((await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(original)).IsTrue();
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
        await Assert.That(await InitializeAsync(io, files).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Io);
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
        await Assert.That(await InitializeAsync(io, files).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.yaml");
        byte[] original = await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true);
        string anchor = files.Path("dist/configurator/revisions/1.json");
        await File.AppendAllTextAsync(path: anchor, contents: new string(' ', original.Length + 1)).ConfigureAwait(continueOnCapturedContext: true);
        string example = files.Path(".env.example");
        await File.WriteAllTextAsync(path: example, contents: "SERVICE_NAME=synthetic-value\n").ConfigureAwait(continueOnCapturedContext: true);
        string schema = files.Path("schema.json");
        await File.WriteAllTextAsync(path: schema, contents: """{"type":"object","additionalProperties":false,"properties":{"enabled":{"$ref":"reference.json"}}}""").ConfigureAwait(continueOnCapturedContext: true);
        await File.WriteAllTextAsync(path: files.Path("reference.json"), contents: """{"type":"boolean"}""" + new string(' ', 512)).ConfigureAwait(continueOnCapturedContext: true);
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
            "fork" => await io.RunAsync("definition", "init", "--fork-from", source, "--output", files.Path("fork.yaml"), "--machine").ConfigureAwait(continueOnCapturedContext: true),
            "environment" or "staging" => await InitializeAsync(io, files, "--from-env-example", example, "--output", files.Path("candidate.yaml")).ConfigureAwait(continueOnCapturedContext: true),
            "schema" or "schema-reference" => await InitializeAsync(io, files, "--from-schema", schema, "--output", files.Path("candidate.yaml")).ConfigureAwait(continueOnCapturedContext: true),
            _ => await io.RunAsync("definition", "check", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)
        };
        await Assert.That(exit).IsEqualTo(CliExitCode.Data);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("definition-source-bound");
        await Assert.That((await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(original)).IsTrue();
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
        await File.WriteAllTextAsync(path: schema, contents: root).ConfigureAwait(continueOnCapturedContext: true);
        await File.WriteAllTextAsync(path: reference, contents: child).ConfigureAwait(continueOnCapturedContext: true);
        var boundary = new ControlledAuthoringFiles();
        var io = new CliFixture { AuthoringFiles = boundary, MaximumBytes = 128 };
        await Assert.That(await InitializeAsync(io, files, "--from-schema", schema).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("schema-reference-bound");
        await Assert.That(boundary.Returned.All(bytes => bytes.Span.IndexOfAnyExcept((byte)0) < 0)).IsTrue();

        var properties = new JsonObject();
        for (int index = 0; index < 64; index++)
        {
            string name = "reference" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".json";
            properties["field" + index.ToString(System.Globalization.CultureInfo.InvariantCulture)] = new JsonObject { ["$ref"] = name };
            await File.WriteAllTextAsync(path: files.Path(name), contents: """{"type":"boolean"}""").ConfigureAwait(continueOnCapturedContext: true);
        }
        await File.WriteAllTextAsync(path: schema, contents: new JsonObject { ["type"] = "object", ["additionalProperties"] = false, ["properties"] = properties }.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
        io.MaximumBytes = 4 * 1024 * 1024;
        await Assert.That(await InitializeAsync(io, files, "--from-schema", schema).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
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
            return _native.DiscoverSourceAsync(root: root, source: source, cancellationToken);
        }

        public async ValueTask<CliInputBuffer> ReadAsync(string path, int maximumBytes, CancellationToken cancellationToken)
        {
            Reject(Path.GetFullPath(path) == DenyReadPath);
            CliInputBuffer input = await _native.ReadAsync(path, maximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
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
                if (beforeCommit is not null) await beforeCommit(cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
                return await native.CommitAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            }
            public void Dispose() => native.Dispose();
        }
    }
}
