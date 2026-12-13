using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Cli.Tests;

internal sealed partial class CliDefinitionTests
{
    [Test]
    public async Task CompilerFailuresRetainPublicSourceLocationsWithoutUnknownKeysOrValues()
    {
        using var files = new DefinitionTestDirectory();
        string path = files.Path("configurator.json");
        await File.WriteAllTextAsync(path: path, contents: CurrentSource.Replace(oldValue: "\"type\":\"string\"",
            newValue: "\"type\":\"string\",\"synthetic-private-key\":\"synthetic-private-value\"", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await io.RunAsync("definition", "check", "--source", path, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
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
        await Assert.That(await io.RunAsync("schema", "export", "--kind", kind, "--machine").ConfigureAwait(continueOnCapturedContext: true))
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
        await File.WriteAllTextAsync(path: path, contents: CurrentSource).ConfigureAwait(continueOnCapturedContext: true);
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await io.RunAsync("definition", "lint", "--source", path, "--machine",
            "--detail", "diagnostics", "--limit", "1").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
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
        await Assert.That(await InitializeAsync(io, files).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.yaml");
        byte[] changed = Encoding.UTF8.GetBytes((await File.ReadAllTextAsync(source).ConfigureAwait(continueOnCapturedContext: true)).Replace(oldValue: "Example Service", newValue: "Changed Service", StringComparison.Ordinal));
        await File.WriteAllBytesAsync(source, changed).ConfigureAwait(continueOnCapturedContext: true);

        CliExitCode exit = await io.RunAsync("definition", "revise", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That((await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(changed)).IsTrue();
        await Assert.That(exit).IsEqualTo(CliExitCode.Usage);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("output-required");
    }

    [Test]
    public async Task InitUsesYamlPersistsIdentityAndBuildsImmutableCanonicalRelease()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.yaml");
        byte[] initial = await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(Encoding.UTF8.GetString(initial)).Contains("urn:islamu:configurator:authoring:v0.0.1");
        await Assert.That(await InitializeAsync(io, files).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
        await Assert.That((await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(initial)).IsTrue();
        await Assert.That(await io.RunAsync("definition", "check", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        using (JsonDocument receipt = JsonDocument.Parse(io.StandardOutput))
        {
            await Assert.That(receipt.RootElement.GetProperty("authoringContractVersion").GetString()).IsEqualTo("0.0.1");
            await Assert.That(receipt.RootElement.GetProperty("runtimeSchemaVersion").GetString()).IsEqualTo("0.0.1");
        }
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string release = files.Path("dist/configurator/revisions/1.json");
        Definition definition = DefinitionCodec.ParseJson(await File.ReadAllBytesAsync(release).ConfigureAwait(continueOnCapturedContext: true));
        await Assert.That(definition.Revision).IsEqualTo(1);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        using JsonDocument repeated = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(repeated.RootElement.GetProperty("artifacts")[0].GetProperty("writeStatus").GetString()).IsEqualTo("none");
    }

    [Test]
    public async Task ChangedContentRequiresRevisionAndPreservesAllOtherSourceText()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.yaml");
        string original = await File.ReadAllTextAsync(source).ConfigureAwait(continueOnCapturedContext: true);
        string changed = "# café Δ retain this comment\r\n" + original.Replace(oldValue: "Example Service", newValue: "Updated Service", StringComparison.Ordinal).Replace(oldValue: "\n", newValue: "\r\n", StringComparison.Ordinal);
        File.WriteAllBytes(source, [0xef, 0xbb, 0xbf, .. Encoding.UTF8.GetBytes(changed)]);
        await Assert.That(await io.RunAsync("definition", "check", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--output", files.Path("escape.json"), "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
        await Assert.That(File.Exists(files.Path("escape.json"))).IsFalse();
        byte[] captured = await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true);
        string candidate = files.Path("candidate.yaml");
        await Assert.That(await io.RunAsync("definition", "revise", "--root", files.Root, "--output", candidate, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        byte[] expected = [0xef, 0xbb, 0xbf, .. Encoding.UTF8.GetBytes(changed.Replace(oldValue: "\"revision\": 1", newValue: "\"revision\": 2", StringComparison.Ordinal))];
        await Assert.That((await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(captured)).IsTrue();
        await Assert.That((await File.ReadAllBytesAsync(candidate).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(expected)).IsTrue();
        await Assert.That(await io.RunAsync("definition", "build", "--source", candidate, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That(DefinitionCodec.ParseJson(await File.ReadAllBytesAsync(files.Path("dist/configurator/revisions/2.json")).ConfigureAwait(continueOnCapturedContext: true)).Revision).IsEqualTo(2);
        await Assert.That(await io.RunAsync("definition", "revise", "--source", candidate, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That((await File.ReadAllBytesAsync(candidate).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(expected)).IsTrue();
        await Assert.That((await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(captured)).IsTrue();
    }

    [Test]
    public async Task EnvScaffoldingCopiesOnlyKeysAndDiagnosticsNeverExposeValuesOrPaths()
    {
        using var files = new DefinitionTestDirectory();
        string example = files.Path(".env.example");
        await File.WriteAllTextAsync(path: example, contents: "SERVICE_TOKEN=synthetic-private-value-sentinel\nSERVICE_NAME=synthetic-other-value\n").ConfigureAwait(continueOnCapturedContext: true);
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files, "--from-env-example", example).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string source = await File.ReadAllTextAsync(files.Path("configurator.yaml")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(source).Contains("SERVICE_TOKEN");
        await Assert.That(source.Contains("synthetic-private-value-sentinel", StringComparison.Ordinal)).IsFalse();
        await Assert.That(source.Contains("synthetic-other-value", StringComparison.Ordinal)).IsFalse();
        await Assert.That(source.Contains("default", StringComparison.Ordinal)).IsFalse();
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        await Assert.That(await InitializeAsync(io, files, "--from-env-example", example).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
        string diagnostics = Encoding.UTF8.GetString(io.StandardOutput);
        await Assert.That(diagnostics.Contains(files.Root, StringComparison.Ordinal)).IsFalse();
        await Assert.That(diagnostics.Contains("synthetic-private-value-sentinel", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task ForkHasNewFamilyAndDoesNotChangeOriginal()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files, "--format", "json").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string original = files.Path("configurator.json");
        byte[] bytes = await File.ReadAllBytesAsync(original).ConfigureAwait(continueOnCapturedContext: true);
        string fork = files.Path("fork/configurator.json");
        await Assert.That(await io.RunAsync("definition", "init", "--fork-from", original, "--output", fork, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That((await File.ReadAllBytesAsync(original).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(bytes)).IsTrue();
        await Assert.That(DefinitionSourceCodec.ParseJson(await File.ReadAllBytesAsync(fork).ConfigureAwait(continueOnCapturedContext: true)).FamilyId)
            .IsNotEqualTo(DefinitionSourceCodec.ParseJson(bytes).FamilyId);
    }

    [Test]
    public async Task SchemaImportIsStrictAndAcknowledgmentReportsBoundedDifferences()
    {
        using var files = new DefinitionTestDirectory();
        string schema = files.Path("schema.json");
        await File.WriteAllTextAsync(path: schema, contents: """{"type":"object","additionalProperties":false,"properties":{"port":{"type":"integer","minimum":1,"maximum":65535}}}""").ConfigureAwait(continueOnCapturedContext: true);
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files, "--from-schema", schema).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
        await Assert.That(File.Exists(files.Path("configurator.yaml"))).IsFalse();
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("schema-numeric-bounded-domain");
        await Assert.That(await InitializeAsync(io, files, "--from-schema", schema, "--accept-bounded-semantics").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("schema-numeric-bounded-domain");
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
    }

    [Test]
    public async Task SchemaReferencesCannotReadOutsideRootOrThroughSymlinks()
    {
        using var files = new DefinitionTestDirectory();
        string schema = files.Path("schema.json");
        await File.WriteAllTextAsync(path: schema, contents: """{"type":"object","additionalProperties":false,"properties":{"x":{"$ref":"../outside.json"}}}""").ConfigureAwait(continueOnCapturedContext: true);
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files, "--from-schema", schema, "--accept-bounded-semantics").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
        await File.WriteAllTextAsync(path: files.Path("target.json"), contents: """{"type":"boolean"}""").ConfigureAwait(continueOnCapturedContext: true);
        File.CreateSymbolicLink(path: files.Path("reference.json"), pathToTarget: files.Path("target.json"));
        await File.WriteAllTextAsync(path: schema, contents: """{"type":"object","additionalProperties":false,"properties":{"x":{"$ref":"reference.json"}}}""").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await InitializeAsync(io, files, "--from-schema", schema).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput).Contains(files.Root, StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task ExplicitAnchorsBindHistoryAndMissingOrMismatchedAnchorsReject()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files, "--format", "json").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.json");
        byte[] original = await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await io.RunAsync("definition", "revise", "--source", source, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
        await Assert.That((await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(original)).IsTrue();
        await Assert.That(await io.RunAsync("definition", "check", "--source", source, "--against", files.Path("missing.json"), "--machine").ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(CliExitCode.Data);
        string anchor = files.Path("canonical.json");
        await Assert.That(await io.RunAsync("definition", "build", "--source", source, "--output", anchor, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        JsonObject changed = JsonNode.Parse(original)!.AsObject();
        changed["project"]!["name"] = "Changed Service";
        await File.WriteAllTextAsync(path: source, contents: changed.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await io.RunAsync("definition", "check", "--source", source, "--against", anchor, "--machine").ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(CliExitCode.Data);
        string candidate = files.Path("candidate.json");
        byte[] changedBytes = await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await io.RunAsync("definition", "revise", "--source", source, "--against", anchor, "--output", candidate, "--machine").ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "revise", "--source", source, "--against", anchor, "--output", candidate, "--machine").ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(CliExitCode.Data);
        await Assert.That(DefinitionSourceCodec.ParseJson(await File.ReadAllBytesAsync(candidate).ConfigureAwait(continueOnCapturedContext: true)).Revision).IsEqualTo(2);
        await Assert.That((await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(changedBytes)).IsTrue();
    }

    [Test]
    public async Task RevisionOverflowRejectsWithoutChangingSource()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files, "--format", "json").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.json");
        JsonObject document = JsonNode.Parse(await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true))!.AsObject();
        document["identity"]!["revision"] = long.MaxValue;
        byte[] priorBytes = Encoding.UTF8.GetBytes(document.ToJsonString());
        string anchor = files.Path("maximum.json");
        await File.WriteAllBytesAsync(anchor, DefinitionSourceCodec.ParseJson(priorBytes).CanonicalBytes.ToArray()).ConfigureAwait(continueOnCapturedContext: true);
        document["project"]!["name"] = "Changed Service";
        byte[] changed = Encoding.UTF8.GetBytes(document.ToJsonString());
        await File.WriteAllBytesAsync(source, changed).ConfigureAwait(continueOnCapturedContext: true);
        CliExitCode exit = await io.RunAsync("definition", "revise", "--source", source, "--against", anchor,
            "--output", files.Path("candidate.json"), "--machine").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(exit).IsEqualTo(CliExitCode.Data);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("definition-revision-overflow");
        await Assert.That((await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(changed)).IsTrue();
    }

    [Test]
    public async Task ExplicitAnchorsCannotReplaceKnownRevisionHistory()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files, "--format", "json").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string source = files.Path("configurator.json");
        string recorded = files.Path("dist/configurator/revisions/1.json");
        byte[] originalAnchor = await File.ReadAllBytesAsync(recorded).ConfigureAwait(continueOnCapturedContext: true);
        JsonObject edited = JsonNode.Parse(await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true))!.AsObject();
        edited["project"]!["name"] = "Changed Service";
        byte[] changed = Encoding.UTF8.GetBytes(edited.ToJsonString());
        await File.WriteAllBytesAsync(source, changed).ConfigureAwait(continueOnCapturedContext: true);
        string substituted = files.Path("substituted.json");
        await File.WriteAllBytesAsync(substituted, DefinitionSourceCodec.ParseJson(changed).CanonicalBytes.ToArray()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await io.RunAsync("definition", "check", "--root", files.Root, "--against", substituted, "--machine").ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(CliExitCode.Data);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--against", substituted, "--output", files.Path("alternate.json"), "--machine").ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(CliExitCode.Data);
        await Assert.That(File.Exists(files.Path("alternate.json"))).IsFalse();
        await Assert.That(await io.RunAsync("definition", "revise", "--root", files.Root, "--against", substituted, "--machine").ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(CliExitCode.Data);
        await Assert.That((await File.ReadAllBytesAsync(recorded).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(originalAnchor)).IsTrue();
        await Assert.That((await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(changed)).IsTrue();
    }

    [Test]
    public async Task CheckBindsSanitizedDetailViewToCompiledDefinitionAndReportsPreparationOnlyAfterCompilation()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files, "--format", "json").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That(await io.RunAsync("definition", "check", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        using JsonDocument original = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(original.RootElement.GetProperty("preparation").GetString()).IsEqualTo("ready");
        string source = files.Path("configurator.json");
        JsonObject changed = JsonNode.Parse(await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true))!.AsObject();
        changed["project"]!["name"] = "Changed Service";
        await File.WriteAllTextAsync(path: source, contents: changed.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await io.RunAsync("definition", "check", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        using JsonDocument revised = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(revised.RootElement.GetProperty("detailDigest").GetString())
            .IsNotEqualTo(original.RootElement.GetProperty("detailDigest").GetString());
        await File.WriteAllTextAsync(path: source, contents: "invalid").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await io.RunAsync("definition", "check", "--root", files.Root, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
        using JsonDocument invalid = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(invalid.RootElement.GetProperty("preparation").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(File.Exists(files.Path("dist/configurator/revisions/1.json"))).IsFalse();
    }

    [Test]
    public async Task IdMapPreparationFailurePublishesNeitherOutput()
    {
        using var files = new DefinitionTestDirectory();
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await InitializeAsync(io, files).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await File.WriteAllTextAsync(path: files.Path("not-a-directory"), contents: "occupied").ConfigureAwait(continueOnCapturedContext: true);
        string definition = files.Path("canonical.json");
        string map = files.Path("not-a-directory/id-map.json");
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--output", definition,
            "--id-map", map, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Io);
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
        await Assert.That(await InitializeAsync(io, files).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string definition = files.Path("canonical.json");
        string map = files.Path("id-map.json");
        await File.WriteAllTextAsync(path: map, contents: "editor-owned").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--output", definition,
            "--id-map", map, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
        await Assert.That(DefinitionCodec.ParseJson(await File.ReadAllBytesAsync(definition).ConfigureAwait(continueOnCapturedContext: true)).Revision).IsEqualTo(1);
        await Assert.That(await File.ReadAllTextAsync(map).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("editor-owned");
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
        await Assert.That(await InitializeAsync(io, files).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string definition = files.Path("canonical.json");
        string map = files.Path("id-map.json");
        Directory.CreateDirectory(map);
        await Assert.That(await io.RunAsync("definition", "build", "--root", files.Root, "--output", definition,
            "--id-map", map, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Io);
        await Assert.That(DefinitionCodec.ParseJson(await File.ReadAllBytesAsync(definition).ConfigureAwait(continueOnCapturedContext: true)).Revision).IsEqualTo(1);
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
        await Assert.That(await InitializeAsync(io, files).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string definition = files.Path("canonical.json");
        string map = files.Path("id-map.json");
        string[] arguments = ["definition", "build", "--root", files.Root, "--output", definition,
            "--id-map", map, "--machine"];
        CliExitCode exit = await new CliApplication().RunAsync(new(arguments, CliMode.Machine,
            new(io, output: io, error: io, new PublicDefinitionFiles(), maximumOutputBytes: 1, maximumBytes: 4 * 1024 * 1024))).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(exit).IsEqualTo(CliExitCode.Io);
        await Assert.That(File.Exists(definition)).IsFalse();
        await Assert.That(File.Exists(map)).IsFalse();
    }

    private static Task<CliExitCode> InitializeAsync(CliFixture io, DefinitionTestDirectory files, params string[] extra) =>
        io.RunAsync(["definition", "init", "--root", files.Root, "--project-id", "example.service", "--name", "Example Service",
            "--application-version", "1.0.0", "--machine", .. extra]);
}
