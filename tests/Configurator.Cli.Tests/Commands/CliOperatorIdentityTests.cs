using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Configurator.Cli.Tests;

internal sealed class CliOperatorIdentityTests
{
    [Test]
    public async Task CatalogueAndImportUseTheGeneratedIdForALiteralRevisionKey()
    {
        const string id = "f-fce281f66d7ce17c737359d95ec65e23eb0f0063f1e90fdce1452e2e3f3bade2";
        var io = new CliFixture();
        JsonNode definition = JsonNode.Parse(CliFixture.Definition)!;
        JsonObject properties = definition["configuration"]!["properties"]!.AsObject();
        properties["expected/revision"] = properties["expectedRevision"]!.DeepClone();
        properties.Remove("expectedRevision");
        definition["outputs"]!["request.json"]!["projection"]!["members"]!["expectedRevision"]!["reference"]!["path"] =
            "/expected~1revision";
        io.Files["definition.json"] = Encoding.UTF8.GetBytes(definition.ToJsonString());

        await Assert.That(await io.RunAsync("catalogue", "describe", "--definition", "definition.json",
            "--key", id, "--output", "description.json", "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        using JsonDocument description = JsonDocument.Parse(io.Files["description.json"]);
        await Assert.That(description.RootElement.GetProperty("id").GetString()).IsEqualTo(id);
        await Assert.That(await io.ArtifactAsync(operation: "import", artifact: "request", "--output", "request.json",
            "--expected-revision", "absent", "--revision-field", id).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        using JsonDocument request = JsonDocument.Parse(io.Files["request.json"]);
        await Assert.That(request.RootElement.GetProperty("expectedRevision").GetString()).IsEqualTo("absent");
    }

    [Test]
    public async Task MalformedGeneratedFieldIdsAreUsageErrors()
    {
        var io = new CliFixture();
        await Assert.That(await io.RunAsync("catalogue", "describe", "--definition", "definition.json",
            "--key", "f-not-canonical", "--dry-run", "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Usage);
        await Assert.That(DiagnosticCode(io)).IsEqualTo("catalogue-key-invalid");
        await Assert.That(await io.ArtifactAsync(operation: "import", artifact: "request", "--dry-run",
            "--expected-revision", "absent", "--revision-field", "f-not-canonical").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Usage);
        await Assert.That(DiagnosticCode(io)).IsEqualTo("identifier-invalid");
    }

    [Test]
    public async Task ValidGeneratedFieldIdsMustBelongToTheDefinition()
    {
        string id = "f-" + new string('a', 64);
        var io = new CliFixture();
        await Assert.That(await io.RunAsync("catalogue", "describe", "--definition", "definition.json",
            "--key", id, "--dry-run", "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Validation);
        await Assert.That(DiagnosticCode(io)).IsEqualTo("catalogue-key-unknown");
        await Assert.That(await io.ArtifactAsync(operation: "import", artifact: "request", "--dry-run",
            "--expected-revision", "absent", "--revision-field", id).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Blocked);
        await Assert.That(DiagnosticCode(io)).IsEqualTo("revision-projection-required");
    }

    private static string? DiagnosticCode(CliFixture io)
    {
        using JsonDocument receipt = JsonDocument.Parse(io.StandardOutput);
        return receipt.RootElement.GetProperty("diagnostics")[0].GetProperty("code").GetString();
    }

    [Test]
    public async Task ImportPreservesExplicitRevisionThroughDeclaredProjection()
    {
        var io = new CliFixture();
        string revision = new('a', 64);
        await Assert.That(await io.ArtifactAsync(operation: "import", artifact: "request", "--output", "request.json",
            "--expected-revision", revision, "--revision-field", "expectedRevision").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        using JsonDocument request = JsonDocument.Parse(io.Files["request.json"]);
        await Assert.That(request.RootElement.GetProperty("expectedRevision").GetString()).IsEqualTo(revision);
        await Assert.That(request.RootElement.GetProperty("name").GetString()).IsEqualTo("private-answer-marker");
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).DoesNotContain(revision);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).DoesNotContain("private-answer-marker");
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
    }

    [Test]
    public async Task MissingConflictingUnsupportedAndInactiveRevisionFailClosed()
    {
        var io = new CliFixture();
        await Assert.That(await io.ArtifactAsync(operation: "import", artifact: "request", "--dry-run").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Usage);
        await Assert.That(await io.ArtifactAsync(operation: "create", artifact: "request", "--dry-run").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Blocked);
        await Assert.That(await io.ArtifactAsync(operation: "import", artifact: "config", "--dry-run", "--expected-revision", "absent",
            "--revision-field", "expectedRevision").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Blocked);
        io.Files["answers.json"] = """{"answerContractVersion":"0.0.1","values":{"service.name":"private-answer-marker","expectedRevision":"different"},"omitted":[]}"""u8.ToArray();
        await Assert.That(await io.ArtifactAsync(operation: "import", artifact: "request", "--dry-run", "--expected-revision", "absent",
            "--revision-field", "expectedRevision").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Validation);
        io.Files["answers.json"] = Encoding.UTF8.GetBytes(CliFixture.Answers);
        JsonNode definition = JsonNode.Parse(CliFixture.Definition)!;
        definition["configuration"]!["properties"]!["expectedRevision"]!["x-configurator"]!["applicableWhen"] =
            JsonNode.Parse("""{"op":"equals","reference":{"scope":"root","path":"/enabled"},"value":false}""");
        io.Files["definition.json"] = Encoding.UTF8.GetBytes(definition.ToJsonString());
        await Assert.That(await io.ArtifactAsync(operation: "import", artifact: "request", "--dry-run", "--expected-revision", "absent",
            "--revision-field", "expectedRevision").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Blocked);
        await Assert.That(io.Files.Keys).IsEquivalentTo(["definition.json", "answers.json", "baseline.json"]);
    }

    [Test]
    public async Task ImportDryRunValidatesWithoutWritingAndInvalidRevisionIsUsage()
    {
        var io = new CliFixture();
        await Assert.That(await io.ArtifactAsync(operation: "import", artifact: "request", "--dry-run", "--expected-revision", "absent",
            "--revision-field", "expectedRevision").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That(io.Files.Keys).IsEquivalentTo(["definition.json", "answers.json", "baseline.json"]);
        await Assert.That(await io.ArtifactAsync(operation: "import", artifact: "request", "--dry-run", "--expected-revision", "BAD",
            "--revision-field", "expectedRevision").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Usage);
    }
}
