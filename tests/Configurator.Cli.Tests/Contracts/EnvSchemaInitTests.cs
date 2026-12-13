using System.Globalization;
using System.Text;
using System.Text.Json;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Cli.Tests;

internal sealed class EnvSchemaInitTests
{
    private const string InputPath = "private-path-canary.env.schema";
    private const string Literal = "private-literal-canary";
    private const string Source = "# @sensitive\nPRIVATE_VALUE=" + Literal + "\n";
    private static readonly string[] Metadata =
        ["--project-id", "bulletin", "--name", "Bulletin", "--application-version", "1.0"];

    [Test]
    [Arguments("docker-run", "json")]
    [Arguments("compose", "yaml")]
    public async Task AdmittedSourcePublishesACompilableScaffoldAndCompleteValueSafeReport(string dialect, string format)
    {
        var files = new MemoryAuthoringFiles(Source);
        var io = new CliFixture { AuthoringFiles = files };
        string destination = "new-source." + format;
        await Assert.That(await io.RunAsync(Arguments(dialect: dialect, output: destination)).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That(files.Reads).IsEqualTo(1);
        await Assert.That(files.Preparations).IsEqualTo(1);
        await Assert.That(files.AcceptIdentical).IsFalse();
        await Assert.That(files.Commits).IsEqualTo(1);
        byte[] source = files.Files[destination];
        DefinitionAuthoringDocument parsed = format == "json"
            ? DefinitionAuthoringCodec.ParseJson(source) : DefinitionAuthoringCodec.ParseYaml(source);
        DefinitionAuthoringCompiler.Compile(parsed);
        await Assert.That(parsed.Root.GetProperty("outputs").EnumerateObject().Single().Value
            .GetProperty("environmentDialect").GetString()).IsEqualTo(dialect);
        await Assert.That(Encoding.UTF8.GetString(source)).DoesNotContain(Literal);
        string receipt = Encoding.UTF8.GetString(io.StandardOutput);
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        await Assert.That(receipt).DoesNotContain(Literal);
        await Assert.That(receipt).DoesNotContain(InputPath);
        using JsonDocument document = JsonDocument.Parse(receipt);
        JsonElement rows = document.RootElement.GetProperty("envSchemaReport").GetProperty("transformations");
        JsonElement discarded = rows.EnumerateArray().First(row => row.GetProperty("classification").GetString() == "discarded");
        await Assert.That(discarded.GetProperty("location").GetString()).IsNotNull();
        await Assert.That(discarded.GetProperty("origin").GetProperty("line").GetInt32()).IsEqualTo(2);
    }

    [Test]
    [Arguments("--fork-from=other.json", "definition-fork-options")]
    [Arguments("--from-env-example=other.env", "definition-scaffold-conflict")]
    [Arguments("--from-schema=other.json", "definition-scaffold-conflict")]
    [Arguments("--accept-bounded-semantics", "definition-schema-required")]
    [Arguments("--on-unsupported=skip", "definition-env-schema-policy")]
    [Arguments("--environment-dialect=docker-run", "option-duplicate")]
    public async Task MismatchedRouteFlagsRefuseBeforeAuthoringAccess(string option, string code)
    {
        var files = new MemoryAuthoringFiles(Source);
        var io = new CliFixture { AuthoringFiles = files };
        await Assert.That(await io.RunAsync([.. Arguments(dialect: "compose", output: "new.json"), option]).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Usage);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains(code);
        await Assert.That(files.Reads + files.Preparations + files.Commits).IsEqualTo(0);
    }

    [Test]
    public async Task MissingDialectRefusesBeforeAuthoringAccess()
    {
        var files = new MemoryAuthoringFiles(Source);
        var io = new CliFixture { AuthoringFiles = files };
        await Assert.That(await io.RunAsync(["definition", "init", "--machine", .. Metadata, "--from-env-schema", InputPath]).ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(CliExitCode.Usage);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("definition-env-schema-dialect");
        await Assert.That(files.Reads + files.Preparations + files.Commits).IsEqualTo(0);
    }

    [Test]
    public async Task MissingProjectMetadataRefusesBeforeAuthoringAccess()
    {
        var files = new MemoryAuthoringFiles(Source);
        var io = new CliFixture { AuthoringFiles = files };
        await Assert.That(await io.RunAsync("definition", "init", "--machine", "--from-env-schema", InputPath,
            "--environment-dialect", "compose").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Usage);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("definition-project-metadata-required");
        await Assert.That(files.Reads + files.Preparations + files.Commits).IsEqualTo(0);
    }

    [Test]
    public async Task InitDoesNotTreatExplicitProjectMetadataAsReviewOfPublicSourceScalars()
    {
        var files = new MemoryAuthoringFiles("# private-comment-canary\n# @public\nPUBLIC_VALUE=" + Literal + "\n");
        var io = new CliFixture { AuthoringFiles = files };
        await Assert.That(await io.RunAsync(Arguments(dialect: "compose", output: "new.json")).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string scaffold = Encoding.UTF8.GetString(files.Files["new.json"]);
        await Assert.That(scaffold).DoesNotContain("private-comment-canary");
        await Assert.That(scaffold).DoesNotContain(Literal);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).DoesNotContain(Literal);
    }

    [Test]
    [Arguments(InputPath, InputPath, "definition-output-source-conflict")]
    [Arguments("configurator.yml", "configurator.json", "definition-output-source-conflict")]
    [Arguments(InputPath, "occupied.json", "definition-output-conflict")]
    public async Task KnownPathConflictWinsBeforeReadOrPreparation(string input, string output, string code)
    {
        var files = new MemoryAuthoringFiles(Source);
        files.Files[input] = Encoding.UTF8.GetBytes(Source);
        files.Files["occupied.json"] = [42];
        var io = new CliFixture { AuthoringFiles = files };
        await Assert.That(await io.RunAsync(Arguments(dialect: "compose", output: output, input: input)).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains(code);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).DoesNotContain(input);
        await Assert.That(files.Reads + files.Preparations + files.Commits).IsEqualTo(0);
        await Assert.That(files.Files["occupied.json"][0]).IsEqualTo((byte)42);
    }

    [Test]
    public async Task UnsupportedSourceReturnsStructuredRefusalWithoutEchoOrPublication()
    {
        var files = new MemoryAuthoringFiles("# @import(" + Literal + ")\nKEY=\n");
        var io = new CliFixture { AuthoringFiles = files };
        await Assert.That(await io.RunAsync(Arguments(dialect: "compose", output: "new.json")).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
        await Assert.That(files.Reads).IsEqualTo(1);
        await Assert.That(files.Preparations + files.Commits).IsEqualTo(0);
        string receipt = Encoding.UTF8.GetString(io.StandardOutput);
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        await Assert.That(receipt).DoesNotContain(Literal);
        await Assert.That(receipt).DoesNotContain(InputPath);
        using JsonDocument document = JsonDocument.Parse(receipt);
        await Assert.That(document.RootElement.GetProperty("envSchemaReport").GetProperty("transformations")
            .EnumerateArray().Any(row => row.GetProperty("classification").GetString() == "unsupported")).IsTrue();
    }

    [Test]
    public async Task RequiredReportCapacityRefusesBeforePreparationRatherThanTruncatingToSuccess()
    {
        string source = string.Concat(Enumerable.Range(start: 0, count: 40).Select(i => $"# @sensitive\nKEY_{i}={Literal}\n"));
        var files = new MemoryAuthoringFiles(source);
        var io = new CliFixture { AuthoringFiles = files };
        CliExitCode exit = await new CliApplication().RunAsync(new(Arguments(dialect: "compose", output: "new.json"),
            CliMode.Machine, new(io, output: io, error: io, files, maximumOutputBytes: 16_384, maximumBytes: 65_536))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(exit).IsEqualTo(CliExitCode.Io);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("definition-env-schema-report-bound");
        await Assert.That(files.Reads).IsEqualTo(1);
        await Assert.That(files.Preparations + files.Commits).IsEqualTo(0);
        await Assert.That(await io.RunAsync(Arguments(dialect: "compose", output: "new.json")).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        using JsonDocument document = JsonDocument.Parse(io.StandardOutput);
        JsonElement rows = document.RootElement.GetProperty("envSchemaReport").GetProperty("transformations");
        await Assert.That(rows.EnumerateArray().Count(row => row.GetProperty("classification").GetString() == "discarded"))
            .IsEqualTo(40);
    }

    [Test]
    public async Task ManualSecretPolicyChangesOnlyTheAdmittedApplicationValueAndKeepsLocatorPrivate()
    {
        var files = new MemoryAuthoringFiles("# @public\nAPPLICATION_TOKEN=op('" + Literal + "')\n");
        var io = new CliFixture { AuthoringFiles = files };
        await Assert.That(await io.RunAsync(Arguments(dialect: "compose", output: "new.json")).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).DoesNotContain(Literal);
        await Assert.That(files.Preparations).IsEqualTo(0);
        await Assert.That(await io.RunAsync([.. Arguments(dialect: "compose", output: "new.json"), "--on-unsupported", "manual-secret"]).ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(CliExitCode.Success);
        using JsonDocument source = JsonDocument.Parse(files.Files["new.json"]);
        JsonElement extension = source.RootElement.GetProperty("configuration").GetProperty("properties")
            .GetProperty("APPLICATION_TOKEN").GetProperty("x-configurator");
        await Assert.That(extension.GetProperty("sensitivity").GetString()).IsEqualTo("secret");
        await Assert.That(Encoding.UTF8.GetString(files.Files["new.json"])).DoesNotContain(Literal);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).DoesNotContain(Literal);
    }

    [Test]
    public async Task MachineHelpRegistersOnlyTheActualInitOptions()
    {
        var io = new CliFixture();
        await Assert.That(await io.RunAsync("definition", "init", "--machine", "--help").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        using JsonDocument document = JsonDocument.Parse(io.StandardOutput);
        string[] names = document.RootElement.GetProperty("help").GetProperty("options").EnumerateArray()
            .Where(item => item.GetProperty("requiresValue").GetBoolean())
            .Select(item => item.GetProperty("name").GetString()!).ToArray();
        foreach (string name in new[] { "--from-env-schema", "--environment-dialect", "--on-unsupported" })
            await Assert.That(names.Contains(name, StringComparer.Ordinal)).IsTrue();
    }

    [Test]
    public async Task LeafHelpUsesInvocationCultureWithoutReadingADeclaration()
    {
        var files = new MemoryAuthoringFiles(Source);
        var io = new CliFixture { AuthoringFiles = files };
        CliExitCode exit = await new CliApplication().RunAsync(new(["definition", "init", "--help"],
            CliMode.Text, new(io, output: io, error: io, files, maximumOutputBytes: 65_536, maximumBytes: 65_536), CultureInfo.GetCultureInfo("ar"))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(exit).IsEqualTo(CliExitCode.Success);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("استخدم");
        await Assert.That(files.Reads + files.Preparations).IsEqualTo(0);
    }

    private static string[] Arguments(string dialect, string output, string input = InputPath) =>
        ["definition", "init", "--machine", .. Metadata, "--from-env-schema", input,
            "--environment-dialect", dialect, "--output", output];

    private sealed class MemoryAuthoringFiles(string source) : ICliAuthoringFiles
    {
        internal Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal)
        {
            [InputPath] = Encoding.UTF8.GetBytes(source)
        };
        internal int Reads { get; private set; }
        internal int Preparations { get; private set; }
        internal int Commits { get; private set; }
        internal bool AcceptIdentical { get; private set; }

        public ValueTask<string> DiscoverSourceAsync(string root, string? source, CancellationToken cancellationToken) =>
            throw new InvalidOperationException();

        public async ValueTask<CliInputBuffer> ReadAsync(string path, int maximumBytes, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Reads++;
            byte[] bytes = await ValueTask.FromResult(Files[path]).ConfigureAwait(continueOnCapturedContext: true);
            if (bytes.Length > maximumBytes) throw new IOException();
            return new CliInputBuffer(bytes.ToArray());
        }

        public ValueTask<bool> ExistsAsync(string path, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Files.ContainsKey(Path.GetFileName(path)));

        public ICliPublicFilePreparation PrepareCreate(string path, ReadOnlyMemory<byte> bytes, int maximumBytes, bool acceptIdentical)
        {
            if (bytes.Length > maximumBytes) throw new IOException();
            Preparations++;
            AcceptIdentical = acceptIdentical;
            return new Pending(this, path, bytes);
        }

        private sealed class Pending(MemoryAuthoringFiles owner, string path, ReadOnlyMemory<byte> bytes) : ICliPublicFilePreparation
        {
            private bool _staged;
            public ValueTask StageAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _staged = true;
                return ValueTask.CompletedTask;
            }
            public ValueTask<bool> CommitAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!_staged || !owner.Files.TryAdd(path, bytes.ToArray())) throw new IOException();
                owner.Commits++;
                return ValueTask.FromResult(result: true);
            }
            public void Dispose() { }
        }
    }
}
