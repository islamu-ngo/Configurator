using System.Text;
using System.Text.Json;
using Configurator.Artifacts.Composition;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;

namespace Configurator.Cli.Tests;

public sealed class DefinitionProjectRootTests
{
    [Test]
    public async Task BuildPublishesOneCanonicalDefinitionFromOnlyTheDeclaredClosure()
    {
        using var files = new DefinitionTestDirectory();
        WriteProject(files);
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        CliExitCode exit = await io.RunAsync("definition", "build", "--root", files.Root, "--machine");
        using var receipt = JsonDocument.Parse(io.StandardOutput);
        string destination = files.Path("dist/configurator/revisions/1.json");
        if (!OperatingSystem.IsLinux())
        {
            await Assert.That(exit).IsEqualTo(CliExitCode.Data);
            await Assert.That(receipt.RootElement.GetProperty("diagnostics")[0].GetProperty("code").GetString())
                .IsEqualTo("definition-project-unsupported-filesystem");
            await Assert.That(File.Exists(destination)).IsFalse();
            return;
        }

        await Assert.That(exit).IsEqualTo(CliExitCode.Success);
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        byte[] canonical = File.ReadAllBytes(destination);
        Definition definition = DefinitionCodec.ParseJson(canonical);
        await Assert.That(string.Join(",", definition.Preparation.Configuration.Properties.Keys.Order(StringComparer.Ordinal))).IsEqualTo("host,port");
        await Assert.That(Encoding.UTF8.GetString(canonical)).DoesNotContain("fragment.yml");
        await Assert.That(receipt.RootElement.GetProperty("artifacts")[0].GetProperty("digest").GetString()).IsEqualTo(definition.Digest.Value);
        await Assert.That(receipt.RootElement.GetProperty("artifacts")[0].GetProperty("writeStatus").GetString()).IsEqualTo("written");

        await Assert.That(await io.RunAsync("definition", "check", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "lint", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "inspect", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "diff", "--root", files.Root, "--against", destination, "--machine"))
            .IsEqualTo(CliExitCode.Success);
        string fixtures = files.Path("fixtures.json");
        File.WriteAllText(fixtures, """
            {"fixtureContractVersion":"0.0.1","cases":[{"id":"uses-fragment","kind":"prepare",
             "answers":{"answerContractVersion":"0.0.1","values":{"port":8080},"omitted":[]},
             "expect":{"ready":true}}]}
            """);
        await Assert.That(await io.RunAsync("definition", "test", "--root", files.Root, "--fixtures", fixtures, "--machine"))
            .IsEqualTo(CliExitCode.Success);
        using var tested = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(tested.RootElement.GetProperty("fixtureReport").GetProperty("passedCases").GetInt32()).IsEqualTo(1);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        using var repeat = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(repeat.RootElement.GetProperty("artifacts")[0].GetProperty("writeStatus").GetString()).IsEqualTo("none");
    }

    [Test]
    public async Task SingleDocumentAtFlagshipSizeDoesNotEnterTheProjectFileLimit()
    {
        using var files = new DefinitionTestDirectory();
        string standalone = Root.Replace("\"includes\":[{\"path\":\"./fragment.yml\"}],", "", StringComparison.Ordinal);
        const int flagshipBytes = 925_361;
        // Keep this test independent of the later flagship layout migration.
        File.WriteAllText(files.Path("configurator.json"), standalone.PadRight(flagshipBytes));
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine"))
            .IsEqualTo(CliExitCode.Success);
        using var receipt = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(receipt.RootElement.GetProperty("artifacts")[0].GetProperty("writeStatus").GetString())
            .IsEqualTo("written");
        var definition = DefinitionCodec.ParseJson(File.ReadAllBytes(files.Path("dist/configurator/revisions/1.json")));
        await Assert.That(string.Join(",", definition.Preparation.Configuration.Properties.Keys)).IsEqualTo("host");
    }

    [Test]
    public async Task ProjectRevisionChangesOnlyTheRootTokenAndLeavesPublishedBytesImmutable()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var files = new DefinitionTestDirectory();
        WriteProject(files);
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        string published = files.Path("dist/configurator/revisions/1.json");
        byte[] initial = File.ReadAllBytes(published);
        string editedFragment = Fragment.Replace("integer", "number", StringComparison.Ordinal);
        File.WriteAllText(files.Path("fragment.yml"), editedFragment);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Data);
        string draft = files.Path("revised.json");
        await Assert.That(await io.RunAsync("definition", "revise", "--root", files.Root, "--output", draft, "--machine"))
            .IsEqualTo(CliExitCode.Success);
        using var receipt = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(receipt.RootElement.GetProperty("artifacts")[0].GetProperty("writeStatus").GetString()).IsEqualTo("written");
        await Assert.That(File.ReadAllText(draft)).IsEqualTo(Root.Replace("\"revision\":1", "\"revision\":2", StringComparison.Ordinal));
        await Assert.That(File.ReadAllText(files.Path("configurator.json"))).IsEqualTo(Root);
        await Assert.That(File.ReadAllText(files.Path("fragment.yml"))).IsEqualTo(editedFragment);
        await Assert.That(File.ReadAllBytes(published).AsSpan().SequenceEqual(initial)).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ChangedClosureAtNativeBarrierCannotPublish(bool revise)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var files = new DefinitionTestDirectory();
        WriteProject(files);
        string release = files.Path("dist/configurator/revisions/1.json");
        byte[]? initial = null;
        if (revise)
        {
            var baseline = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
            await Assert.That(await baseline.RunAsync("definition", "build", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
            initial = File.ReadAllBytes(release);
            File.WriteAllText(files.Path("fragment.yml"), Fragment.Replace("integer", "number", StringComparison.Ordinal));
        }
        string output = revise ? files.Path("draft.json") : release;
        var io = new CliFixture
        {
            AuthoringFiles = new PublicDefinitionFiles(new MutationBarrier(files.Path("fragment.yml")))
        };
        await Assert.That(await io.RunAsync("definition", revise ? "revise" : "build", "--root", files.Root,
            "--output", output, "--machine")).IsEqualTo(CliExitCode.Data);
        using var receipt = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(receipt.RootElement.GetProperty("diagnostics")[0].GetProperty("code").GetString())
            .IsEqualTo("definition-source-changed");
        await Assert.That(receipt.RootElement.GetProperty("artifacts").GetArrayLength()).IsEqualTo(0);
        await Assert.That(File.Exists(output)).IsFalse();
        await Assert.That(File.ReadAllText(files.Path("configurator.json"))).IsEqualTo(Root);
        if (initial is not null) await Assert.That(File.ReadAllBytes(release).AsSpan().SequenceEqual(initial)).IsTrue();
    }

    [Test]
    public async Task NativeAndStoreFacadesAgreeButStorePolicyRefusesReservedNamesBeforeOpening()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var files = new DefinitionTestDirectory();
        WriteProject(files);
        string entry = files.Path("configurator.json");
        var reserved = new HashSet<string>(StringComparer.Ordinal) { "curation.json", "releases" };
        var store = await AuthoringProjectCompiler.CaptureDeclaredAsync(entry, reserved, CancellationToken.None);
        var compiled = await AuthoringProjectCompiler.CompileAsync(entry, CancellationToken.None);
        await Assert.That(store.Definition.Digest).IsEqualTo(compiled.Digest);
        await Assert.That(string.Join(",", store.DeclaredFiles)).IsEqualTo("configurator.json,fragment.yml");
        // The target does not exist: the policy refusal must precede any attempt to open it.
        File.WriteAllText(entry, Root.Replace("./fragment.yml", "./ReLeAsEs/missing.yml", StringComparison.Ordinal));
        CompositionFailureCode? refusal = null;
        try { _ = await AuthoringProjectCompiler.CaptureDeclaredAsync(entry, reserved, CancellationToken.None); }
        catch (AuthoringProjectCaptureException exception) { refusal = exception.Code; }
        await Assert.That(refusal).IsEqualTo(CompositionFailureCode.UnsafePath);
    }

    [Test]
    public async Task AnswerSchemaAndForkInputsDoNotAcquireProjects()
    {
        using var files = new DefinitionTestDirectory();
        WriteProject(files);
        const string input = "memory-project.json";
        var io = new CliFixture();
        io.Files[input] = Encoding.UTF8.GetBytes(Root);
        await Assert.That(await io.RunAsync("definition", "answer-schema", "--definition", input,
            "--output", "answers.schema.json", "--machine"))
            .IsEqualTo(CliExitCode.Data);
        using var receipt = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(receipt.RootElement.GetProperty("artifacts").GetArrayLength()).IsEqualTo(0);
        await Assert.That(io.Files.ContainsKey("answers.schema.json")).IsFalse();
        var native = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        string fork = files.Path("fork.json");
        await Assert.That(await native.RunAsync("definition", "init", "--fork-from", files.Path("configurator.json"),
            "--output", fork, "--machine")).IsEqualTo(CliExitCode.Data);
        await Assert.That(File.Exists(fork)).IsFalse();
    }

    private sealed class MutationBarrier(string path) : ICompositionPublicationCommitBarrier
    {
        public ValueTask AwaitPublicationCommitAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            File.AppendAllText(path, "\n# synthetic change\n");
            return ValueTask.CompletedTask;
        }
    }

    private static void WriteProject(DefinitionTestDirectory files)
    {
        File.WriteAllText(files.Path("configurator.json"), Root);
        File.WriteAllText(files.Path("fragment.yml"), Fragment);
        File.WriteAllText(files.Path("unlisted.json"), "not a definition");
    }

    private const string Root = """
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"d6788869-273c-4d44-b969-d8a54f6a9caf","revision":1},
         "project":{"id":"example.project","name":"Project"},"applicationVersions":["1"],
         "includes":[{"path":"./fragment.yml"}],
         "configuration":{"type":"object","additionalProperties":false,
          "properties":{"host":{"type":"string"}}},
         "outputs":{"config.json":{"format":"json"}}}
        """;

    private const string Fragment = """
        configuration:
          properties:
            port:
              type: integer
        """;
}
