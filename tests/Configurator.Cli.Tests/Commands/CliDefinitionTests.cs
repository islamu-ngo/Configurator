using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

namespace Configurator.Cli.Tests;

public sealed partial class CliDefinitionTests
{
    [Test]
    public async Task CompilerFailuresRetainPublicSourceLocationsWithoutUnknownKeysOrValues()
    {
        using var files = new DefinitionTestDirectory();
        string path = files.Path("configurator.json");
        File.WriteAllText(path, CurrentSource.Replace("\"type\":\"string\"",
            "\"type\":\"string\",\"synthetic-private-key\":\"synthetic-private-value\"", StringComparison.Ordinal));
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await io.RunAsync("definition", "check", "--source", path, "--machine")).IsEqualTo(CliExitCode.Data);
        using JsonDocument output = JsonDocument.Parse(io.StandardOutput);
        JsonElement diagnostic = output.RootElement.GetProperty("diagnostics")[0];
        await Assert.That(diagnostic.GetProperty("code").GetString()).IsEqualTo("member-unsupported");
        await Assert.That(diagnostic.GetProperty("source").GetProperty("schemaPath").GetString())
            .IsEqualTo("/configuration/properties/value");
        await Assert.That(diagnostic.GetProperty("source").GetProperty("startLine").GetInt32() > 0).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).DoesNotContain("synthetic-private");
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).DoesNotContain(files.Root);
    }

    [Test]
    [Arguments("authoring", "urn:islamu:configurator:authoring:v0.0.1")]
    [Arguments("runtime", "urn:islamu:configurator:setup-definition:v0.0.1")]
    [Arguments("answers", "urn:islamu:configurator:answers:v0.0.1")]
    [Arguments("command", "urn:islamu:configurator:cli:v0.0.1")]
    [Arguments("fixtures", "urn:islamu:configurator:fixtures:v0.0.1")]
    [Arguments("store-curation", "urn:islamu:configurator:store-curation:v0.0.1")]
    public async Task SchemaDiscoveryUsesOnlyBuiltInPublicMetadataWithoutFileAuthority(string kind, string id)
    {
        var io = new CliFixture();
        await Assert.That(await io.RunAsync("schema", "export", "--kind", kind, "--machine"))
            .IsEqualTo(CliExitCode.Success);
        using JsonDocument output = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(output.RootElement.GetProperty("schemaVersion").GetString()).IsEqualTo("islamu-configurator-command/v0.0.1");
        JsonElement schema = output.RootElement.GetProperty("schema");
        await Assert.That(schema.GetProperty("kind").GetString()).IsEqualTo(kind);
        await Assert.That(schema.GetProperty("id").GetString()).IsEqualTo(id);
        if (schema.GetProperty("document").TryGetProperty("$id", out JsonElement documentId))
            await Assert.That(documentId.GetString()).IsEqualTo(id);
        await Assert.That(schema.GetProperty("authoringContractVersion").GetString()).IsEqualTo("0.0.1");
        await Assert.That(schema.GetProperty("runtimeSchemaVersion").GetString()).IsEqualTo("0.0.1");
        await Assert.That(schema.GetProperty("answerContractVersion").GetString()).IsEqualTo("0.0.1");
        await Assert.That(schema.GetProperty("capabilities").EnumerateArray().Any(item => item.GetString() == "predicate.item")).IsTrue();
    }

    [Test]
    public async Task LintWarningsRemainDistinctFromAdmissionAndUseBoundedDiagnosticContinuation()
    {
        using var files = new DefinitionTestDirectory();
        string path = files.Path("configurator.json");
        File.WriteAllText(path, CurrentSource);
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await io.RunAsync("definition", "lint", "--source", path, "--machine",
            "--detail", "diagnostics", "--limit", "1")).IsEqualTo(CliExitCode.Success);
        using JsonDocument output = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(output.RootElement.GetProperty("diagnostics").EnumerateArray().Any(item =>
            item.GetProperty("code").GetString() == "default-is-descriptive" &&
            item.GetProperty("severity").GetString() == "warning")).IsTrue();
        await Assert.That(output.RootElement.GetProperty("detail").GetProperty("diagnostics").GetArrayLength()).IsEqualTo(1);
        await Assert.That(output.RootElement.GetProperty("diagnostics").EnumerateArray().Any(item =>
            item.GetProperty("severity").GetString() == "error")).IsFalse();
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).DoesNotContain("synthetic-public-default");
    }

    private const string CurrentSource = """
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"d6788869-273c-4d44-b969-d8a54f6a9caf","revision":1},
         "project":{"id":"example","name":"Authoring"},"applicationVersions":["1"],
         "configuration":{"type":"object","additionalProperties":false,
          "x-configurator":{"sensitivity":"public"},"properties":{
           "value":{"type":"string","default":"synthetic-public-default","x-configurator":{"sensitivity":"public"}}}},
         "outputs":{"config.json":{"format":"json"}}}
        """;

    [Test]
    public async Task ChangedRevisionWithoutOutputNeverMutatesSource()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files)).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.yaml");
        byte[] changed = Encoding.UTF8.GetBytes(File.ReadAllText(source).Replace("Example Service", "Changed Service", StringComparison.Ordinal));
        File.WriteAllBytes(source, changed);

        CliExitCode exit = await io.RunAsync("definition", "revise", "--root", files.Root, "--machine");

        await Assert.That(File.ReadAllBytes(source).AsSpan().SequenceEqual(changed)).IsTrue();
        await Assert.That(exit).IsEqualTo(CliExitCode.Usage);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("output-required");
    }

    [Test]
    public async Task InitUsesYamlPersistsIdentityAndBuildsImmutableCanonicalRelease()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files)).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.yaml");
        byte[] initial = File.ReadAllBytes(source);
        await Assert.That(Encoding.UTF8.GetString(initial)).Contains("urn:islamu:configurator:authoring:v0.0.1");
        await Assert.That(await InitializeAsync(io, files)).IsEqualTo(CliExitCode.Data);
        await Assert.That(File.ReadAllBytes(source).AsSpan().SequenceEqual(initial)).IsTrue();
        await Assert.That(await io.RunAsync("definition", "check", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        using (JsonDocument receipt = JsonDocument.Parse(io.StandardOutput))
        {
            await Assert.That(receipt.RootElement.GetProperty("authoringContractVersion").GetString()).IsEqualTo("0.0.1");
            await Assert.That(receipt.RootElement.GetProperty("runtimeSchemaVersion").GetString()).IsEqualTo("0.0.1");
        }
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        string release = files.Path("dist/configurator/revisions/1.json");
        Definition definition = DefinitionCodec.ParseJson(File.ReadAllBytes(release));
        await Assert.That(definition.Revision).IsEqualTo(1);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        using JsonDocument repeated = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(repeated.RootElement.GetProperty("artifacts")[0].GetProperty("writeStatus").GetString()).IsEqualTo("none");
    }

    [Test]
    public async Task ChangedContentRequiresRevisionAndPreservesAllOtherSourceText()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files)).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.yaml");
        string original = File.ReadAllText(source);
        string changed = "# café Δ retain this comment\r\n" + original.Replace("Example Service", "Updated Service", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);
        File.WriteAllBytes(source, [0xef, 0xbb, 0xbf, .. Encoding.UTF8.GetBytes(changed)]);
        await Assert.That(await io.RunAsync("definition", "check", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Data);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--output", files.Path("escape.json"), "--machine")).IsEqualTo(CliExitCode.Data);
        await Assert.That(File.Exists(files.Path("escape.json"))).IsFalse();
        byte[] captured = File.ReadAllBytes(source);
        string candidate = files.Path("candidate.yaml");
        await Assert.That(await io.RunAsync("definition", "revise", "--root", files.Root, "--output", candidate, "--machine")).IsEqualTo(CliExitCode.Success);
        byte[] expected = [0xef, 0xbb, 0xbf, .. Encoding.UTF8.GetBytes(changed.Replace("\"revision\": 1", "\"revision\": 2", StringComparison.Ordinal))];
        await Assert.That(File.ReadAllBytes(source).AsSpan().SequenceEqual(captured)).IsTrue();
        await Assert.That(File.ReadAllBytes(candidate).AsSpan().SequenceEqual(expected)).IsTrue();
        await Assert.That(await io.RunAsync("definition", "build", "--source", candidate, "--machine")).IsEqualTo(CliExitCode.Success);
        await Assert.That(DefinitionCodec.ParseJson(File.ReadAllBytes(files.Path("dist/configurator/revisions/2.json"))).Revision).IsEqualTo(2);
        await Assert.That(await io.RunAsync("definition", "revise", "--source", candidate, "--machine")).IsEqualTo(CliExitCode.Success);
        await Assert.That(File.ReadAllBytes(candidate).AsSpan().SequenceEqual(expected)).IsTrue();
        await Assert.That(File.ReadAllBytes(source).AsSpan().SequenceEqual(captured)).IsTrue();
    }

    [Test]
    public async Task EnvScaffoldingCopiesOnlyKeysAndDiagnosticsNeverExposeValuesOrPaths()
    {
        using var files = new DefinitionTestDirectory();
        string example = files.Path(".env.example");
        File.WriteAllText(example, "SERVICE_TOKEN=synthetic-private-value-sentinel\nSERVICE_NAME=synthetic-other-value\n");
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files, "--from-env-example", example)).IsEqualTo(CliExitCode.Success);
        string source = File.ReadAllText(files.Path("configurator.yaml"));
        await Assert.That(source).Contains("SERVICE_TOKEN");
        await Assert.That(source.Contains("synthetic-private-value-sentinel", StringComparison.Ordinal)).IsFalse();
        await Assert.That(source.Contains("synthetic-other-value", StringComparison.Ordinal)).IsFalse();
        await Assert.That(source.Contains("default", StringComparison.Ordinal)).IsFalse();
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        await Assert.That(await InitializeAsync(io, files, "--from-env-example", example)).IsEqualTo(CliExitCode.Data);
        string diagnostics = Encoding.UTF8.GetString(io.StandardOutput);
        await Assert.That(diagnostics.Contains(files.Root, StringComparison.Ordinal)).IsFalse();
        await Assert.That(diagnostics.Contains("synthetic-private-value-sentinel", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task ForkHasNewFamilyAndDoesNotChangeOriginal()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files, "--format", "json")).IsEqualTo(CliExitCode.Success);
        string original = files.Path("configurator.json");
        byte[] bytes = File.ReadAllBytes(original);
        string fork = files.Path("fork/configurator.json");
        await Assert.That(await io.RunAsync("definition", "init", "--fork-from", original, "--output", fork, "--machine")).IsEqualTo(CliExitCode.Success);
        await Assert.That(File.ReadAllBytes(original).AsSpan().SequenceEqual(bytes)).IsTrue();
        await Assert.That(DefinitionSourceCodec.ParseJson(File.ReadAllBytes(fork)).FamilyId)
            .IsNotEqualTo(DefinitionSourceCodec.ParseJson(bytes).FamilyId);
    }

    [Test]
    public async Task SchemaImportIsStrictAndAcknowledgmentReportsBoundedDifferences()
    {
        using var files = new DefinitionTestDirectory();
        string schema = files.Path("schema.json");
        File.WriteAllText(schema, """{"type":"object","additionalProperties":false,"properties":{"port":{"type":"integer","minimum":1,"maximum":65535}}}""");
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files, "--from-schema", schema)).IsEqualTo(CliExitCode.Data);
        await Assert.That(File.Exists(files.Path("configurator.yaml"))).IsFalse();
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("schema-numeric-bounded-domain");
        await Assert.That(await InitializeAsync(io, files, "--from-schema", schema, "--accept-bounded-semantics")).IsEqualTo(CliExitCode.Success);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("schema-numeric-bounded-domain");
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
    }

    [Test]
    public async Task SchemaReferencesCannotReadOutsideRootOrThroughSymlinks()
    {
        using var files = new DefinitionTestDirectory();
        string schema = files.Path("schema.json");
        File.WriteAllText(schema, """{"type":"object","additionalProperties":false,"properties":{"x":{"$ref":"../outside.json"}}}""");
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files, "--from-schema", schema, "--accept-bounded-semantics")).IsEqualTo(CliExitCode.Data);
        File.WriteAllText(files.Path("target.json"), """{"type":"boolean"}""");
        File.CreateSymbolicLink(files.Path("reference.json"), files.Path("target.json"));
        File.WriteAllText(schema, """{"type":"object","additionalProperties":false,"properties":{"x":{"$ref":"reference.json"}}}""");
        await Assert.That(await InitializeAsync(io, files, "--from-schema", schema)).IsEqualTo(CliExitCode.Data);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput).Contains(files.Root, StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task ExplicitAnchorsBindHistoryAndMissingOrMismatchedAnchorsReject()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files, "--format", "json")).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.json");
        byte[] original = File.ReadAllBytes(source);
        await Assert.That(await io.RunAsync("definition", "revise", "--source", source, "--machine")).IsEqualTo(CliExitCode.Data);
        await Assert.That(File.ReadAllBytes(source).AsSpan().SequenceEqual(original)).IsTrue();
        await Assert.That(await io.RunAsync("definition", "check", "--source", source, "--against", files.Path("missing.json"), "--machine"))
            .IsEqualTo(CliExitCode.Data);
        string anchor = files.Path("canonical.json");
        await Assert.That(await io.RunAsync("definition", "build", "--source", source, "--output", anchor, "--machine")).IsEqualTo(CliExitCode.Success);
        JsonObject changed = JsonNode.Parse(original)!.AsObject();
        changed["project"]!["name"] = "Changed Service";
        File.WriteAllText(source, changed.ToJsonString());
        await Assert.That(await io.RunAsync("definition", "check", "--source", source, "--against", anchor, "--machine"))
            .IsEqualTo(CliExitCode.Data);
        string candidate = files.Path("candidate.json");
        byte[] changedBytes = File.ReadAllBytes(source);
        await Assert.That(await io.RunAsync("definition", "revise", "--source", source, "--against", anchor, "--output", candidate, "--machine"))
            .IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "revise", "--source", source, "--against", anchor, "--output", candidate, "--machine"))
            .IsEqualTo(CliExitCode.Data);
        await Assert.That(DefinitionSourceCodec.ParseJson(File.ReadAllBytes(candidate)).Revision).IsEqualTo(2);
        await Assert.That(File.ReadAllBytes(source).AsSpan().SequenceEqual(changedBytes)).IsTrue();
    }

    [Test]
    public async Task RevisionOverflowRejectsWithoutChangingSource()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files, "--format", "json")).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.json");
        JsonObject document = JsonNode.Parse(File.ReadAllBytes(source))!.AsObject();
        document["identity"]!["revision"] = long.MaxValue;
        byte[] priorBytes = Encoding.UTF8.GetBytes(document.ToJsonString());
        string anchor = files.Path("maximum.json");
        File.WriteAllBytes(anchor, DefinitionSourceCodec.ParseJson(priorBytes).CanonicalBytes.ToArray());
        document["project"]!["name"] = "Changed Service";
        byte[] changed = Encoding.UTF8.GetBytes(document.ToJsonString());
        File.WriteAllBytes(source, changed);
        await Assert.That(await io.RunAsync("definition", "revise", "--source", source, "--against", anchor, "--output", files.Path("candidate.json"), "--machine")).IsEqualTo(CliExitCode.Data);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("definition-revision-overflow");
        await Assert.That(File.ReadAllBytes(source).AsSpan().SequenceEqual(changed)).IsTrue();
    }

    [Test]
    public async Task ExplicitAnchorsCannotReplaceKnownRevisionHistory()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files, "--format", "json")).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.json");
        string recorded = files.Path("dist/configurator/revisions/1.json");
        byte[] originalAnchor = File.ReadAllBytes(recorded);
        JsonObject edited = JsonNode.Parse(File.ReadAllBytes(source))!.AsObject();
        edited["project"]!["name"] = "Changed Service";
        byte[] changed = Encoding.UTF8.GetBytes(edited.ToJsonString());
        File.WriteAllBytes(source, changed);
        string substituted = files.Path("substituted.json");
        File.WriteAllBytes(substituted, DefinitionSourceCodec.ParseJson(changed).CanonicalBytes.ToArray());
        await Assert.That(await io.RunAsync("definition", "check", "--root", files.Root, "--against", substituted, "--machine"))
            .IsEqualTo(CliExitCode.Data);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--against", substituted, "--output", files.Path("alternate.json"), "--machine"))
            .IsEqualTo(CliExitCode.Data);
        await Assert.That(File.Exists(files.Path("alternate.json"))).IsFalse();
        await Assert.That(await io.RunAsync("definition", "revise", "--root", files.Root, "--against", substituted, "--machine"))
            .IsEqualTo(CliExitCode.Data);
        await Assert.That(File.ReadAllBytes(recorded).AsSpan().SequenceEqual(originalAnchor)).IsTrue();
        await Assert.That(File.ReadAllBytes(source).AsSpan().SequenceEqual(changed)).IsTrue();
    }

    [Test]
    public async Task CheckBindsSanitizedDetailViewToCompiledDefinitionAndReportsPreparationOnlyAfterCompilation()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files, "--format", "json")).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "check", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        using JsonDocument original = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(original.RootElement.GetProperty("preparation").GetString()).IsEqualTo("ready");
        string source = files.Path("configurator.json");
        JsonObject changed = JsonNode.Parse(File.ReadAllBytes(source))!.AsObject();
        changed["project"]!["name"] = "Changed Service";
        File.WriteAllText(source, changed.ToJsonString());
        await Assert.That(await io.RunAsync("definition", "check", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Success);
        using JsonDocument revised = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(revised.RootElement.GetProperty("detailDigest").GetString())
            .IsNotEqualTo(original.RootElement.GetProperty("detailDigest").GetString());
        File.WriteAllText(source, "invalid");
        await Assert.That(await io.RunAsync("definition", "check", "--root", files.Root, "--machine")).IsEqualTo(CliExitCode.Data);
        using JsonDocument invalid = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(invalid.RootElement.GetProperty("preparation").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(File.Exists(files.Path("dist/configurator/revisions/1.json"))).IsFalse();
    }

    [Test]
    public async Task IdMapPreparationFailurePublishesNeitherOutput()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files)).IsEqualTo(CliExitCode.Success);
        File.WriteAllText(files.Path("not-a-directory"), "occupied");
        string definition = files.Path("canonical.json");
        string map = files.Path("not-a-directory/id-map.json");
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--output", definition,
            "--id-map", map, "--machine")).IsEqualTo(CliExitCode.Io);
        await Assert.That(File.Exists(definition)).IsFalse();
        await Assert.That(File.Exists(map)).IsFalse();
        using JsonDocument receipt = JsonDocument.Parse(io.StandardOutput);
        JsonElement artifacts = receipt.RootElement.GetProperty("artifacts");
        await Assert.That(artifacts.GetArrayLength()).IsEqualTo(2);
        await Assert.That(artifacts[0].GetProperty("writeStatus").GetString()).IsEqualTo("not-attempted");
        await Assert.That(artifacts[1].GetProperty("writeStatus").GetString()).IsEqualTo("not-attempted");
    }

    [Test]
    public async Task IdMapCommitConflictPreservesWrittenDefinitionAndConflictReceipt()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files)).IsEqualTo(CliExitCode.Success);
        string definition = files.Path("canonical.json");
        string map = files.Path("id-map.json");
        File.WriteAllText(map, "editor-owned");
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--output", definition,
            "--id-map", map, "--machine")).IsEqualTo(CliExitCode.Data);
        await Assert.That(DefinitionCodec.ParseJson(File.ReadAllBytes(definition)).Revision).IsEqualTo(1);
        await Assert.That(File.ReadAllText(map)).IsEqualTo("editor-owned");
        using JsonDocument receipt = JsonDocument.Parse(io.StandardOutput);
        JsonElement artifacts = receipt.RootElement.GetProperty("artifacts");
        await Assert.That(artifacts.GetArrayLength()).IsEqualTo(2);
        await Assert.That(artifacts[0].GetProperty("writeStatus").GetString()).IsEqualTo("written");
        await Assert.That(artifacts[1].GetProperty("writeStatus").GetString()).IsEqualTo("conflict");
    }

    [Test]
    public async Task UntypedCommitFailurePreservesWrittenPrefixAndUncertainAttempt()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files)).IsEqualTo(CliExitCode.Success);
        string definition = files.Path("canonical.json");
        string map = files.Path("id-map.json");
        Directory.CreateDirectory(map);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--output", definition,
            "--id-map", map, "--machine")).IsEqualTo(CliExitCode.Io);
        await Assert.That(DefinitionCodec.ParseJson(File.ReadAllBytes(definition)).Revision).IsEqualTo(1);
        await Assert.That(Directory.Exists(map)).IsTrue();
        using JsonDocument receipt = JsonDocument.Parse(io.StandardOutput);
        JsonElement artifacts = receipt.RootElement.GetProperty("artifacts");
        await Assert.That(artifacts.GetArrayLength()).IsEqualTo(2);
        await Assert.That(artifacts[0].GetProperty("writeStatus").GetString()).IsEqualTo("written");
        await Assert.That(artifacts[1].GetProperty("writeStatus").GetString()).IsEqualTo("unknown");
    }

    [Test]
    public async Task ImpossibleReceiptBudgetRejectsBeforePublicOutput()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files)).IsEqualTo(CliExitCode.Success);
        string definition = files.Path("canonical.json");
        string map = files.Path("id-map.json");
        string[] arguments = ["definition", "build", "--root", files.Root, "--output", definition,
            "--id-map", map, "--machine"];
        CliExitCode exit = await new CliApplication().RunAsync(new(arguments, CliMode.Machine,
            new(io, io, io, new PublicDefinitionFiles(), 1, 4 * 1024 * 1024)));
        await Assert.That(exit).IsEqualTo(CliExitCode.Io);
        await Assert.That(File.Exists(definition)).IsFalse();
        await Assert.That(File.Exists(map)).IsFalse();
    }

    private static Task<CliExitCode> InitializeAsync(CliFixture io, DefinitionTestDirectory files, params string[] extra) =>
        io.RunAsync(["definition", "init", "--root", files.Root, "--project-id", "example.service", "--name", "Example Service",
            "--application-version", "1.0.0", "--machine", .. extra]);
}
