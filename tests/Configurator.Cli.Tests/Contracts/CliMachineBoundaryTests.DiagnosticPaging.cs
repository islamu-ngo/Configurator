using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Configurator.Cli.Tests;

internal sealed partial class CliMachineBoundaryTests
{
    [Test]
    public async Task FramedReceiptIncludesTheLastNewlineInItsUtf8Limit()
    {
        var route = new CliReceiptContext { Family = "catalogue", Operation = "list" };
        var artifact = CliResults.Artifact(kind: "catalogue", mediaType: "application/json",
            "[]"u8.ToArray(), sensitivity: "public", pathIntent: "output", writeStatus: "not-attempted");
        CliCommandResult Payload(string padding) => CliResults.Success([artifact with { Id = "é例" + padding }]);

        int fixedBytes = CliMachineOutput.Serialize(route, Payload(""), 65_536).Length;
        string remaining = new('a', 65_536 - fixedBytes);
        byte[] receipt = CliMachineOutput.Serialize(route, Payload(remaining), 65_536);
        await Assert.That(receipt.Length).IsEqualTo(65_536);
        await Assert.That(receipt[^1]).IsEqualTo((byte)'\n');
        using JsonDocument document = JsonDocument.Parse(receipt);
        await Assert.That(document.RootElement.GetProperty("artifacts")[0].GetProperty("id").GetString()).IsEqualTo("é例" + remaining);
        await Assert.That(() => CliMachineOutput.Serialize(route, Payload(remaining + "a"), 65_536)).Throws<IOException>();
    }

    [Test]
    [Arguments("validate", CliExitCode.Incomplete)]
    [Arguments("bundle-check", CliExitCode.Validation)]
    public async Task DiagnosticPagesAccountExactlyAndRejectChangedViews(string operation, CliExitCode expected)
    {
        var fixture = new CliFixture();
        JsonObject definition = JsonNode.Parse(CliFixture.Definition)!.AsObject();
        var fields = new JsonObject();
        var required = new JsonArray();
        for (int index = 0; index < 40; index++)
        {
            string name = "field" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            fields[name] = new JsonObject
            {
                ["type"] = "string",
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" },
                ["title"] = "Field"
            };
            required.Add(name);
        }
        definition["configuration"]!["properties"] = fields;
        definition["configuration"]!["required"] = required;
        definition["outputs"] = new JsonObject
        {
            ["output.json"] = new JsonObject
            {
                ["id"] = "config",
                ["format"] = "json",
                ["targetUpdateMode"] = "create",
                ["restartRequirement"] = "none",
                ["projection"] = new JsonObject { ["op"] = "literal", ["value"] = new JsonObject() }
            }
        };
        fixture.Files["definition.json"] = Encoding.UTF8.GetBytes(definition.ToJsonString());
        fixture.Files["answers.json"] = """{"answerContractVersion":"0.0.1","values":{},"omitted":[]}"""u8.ToArray();
        string[] arguments = ["artifact", operation, "--definition", "definition.json", "--artifact", "config",
            "--input", "answers.json", "--machine", "--detail", "diagnostics", "--limit", "16"];
        await Assert.That(await fixture.RunAsync(arguments).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(expected);
        using JsonDocument first = JsonDocument.Parse(fixture.StandardOutput);
        await Assert.That(first.RootElement.GetProperty("diagnosticsTotal").GetInt32()).IsEqualTo(40);
        await Assert.That(first.RootElement.GetProperty("diagnosticsOmitted").GetInt32()).IsEqualTo(24);
        await Assert.That(first.RootElement.GetProperty("detail").GetProperty("diagnostics").GetArrayLength()).IsEqualTo(16);
        string digest = first.RootElement.GetProperty("detailDigest").GetString()!;
        string[] continuation = [.. arguments, "--offset", "16", "--expected-detail-digest", digest];
        await Assert.That(await fixture.RunAsync(continuation).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(expected);
        await Assert.That(CliMachineContractVerifier.Validate(fixture.StandardOutput)).IsEmpty();
        fixture.Files["answers.json"] = """{"answerContractVersion":"0.0.1","values":{"field0":"synthetic"},"omitted":[]}"""u8.ToArray();
        await Assert.That(await fixture.RunAsync(continuation).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
        using JsonDocument mismatch = JsonDocument.Parse(fixture.StandardOutput);
        await Assert.That(mismatch.RootElement.GetProperty("diagnostics")[0].GetProperty("code").GetString()).IsEqualTo("detail-digest-mismatch");
    }

    [Test]
    public async Task EscapedPublicDiagnosticsRespectSharedByteBudgetAndMakePageProgress()
    {
        var command = new CliReceiptContext
        {
            Family = "artifact",
            Operation = "validate",
            Detail = "diagnostics"
        };
        CliCommandResult result = CliResults.Failure(CliExitCode.Validation, "public-failure") with
        {
            Diagnostics = Enumerable.Range(start: 0, count: 1024).Select(_ =>
                new CliMachineDiagnostic(Code: "public-failure", Path: "/" + new string('\uFFFF', 255), Severity: "error")).ToArray()
        };
        byte[] bytes = CliMachineOutput.Serialize(command, result, 65_536);
        await Assert.That(bytes.Length <= 65_536).IsTrue();
        await Assert.That(CliMachineContractVerifier.Validate(bytes)).IsEmpty();
        using JsonDocument document = JsonDocument.Parse(bytes);
        JsonElement root = document.RootElement;
        int inline = root.GetProperty("diagnostics").GetArrayLength();
        int page = root.GetProperty("detail").GetProperty("diagnostics").GetArrayLength();
        await Assert.That(page > 0).IsTrue();
        await Assert.That(inline + root.GetProperty("diagnosticsOmitted").GetInt32()).IsEqualTo(1024);
        int optionalBytes = Encoding.UTF8.GetByteCount(root.GetProperty("detail").GetRawText())
            + root.GetProperty("diagnostics").EnumerateArray().Sum(item => Encoding.UTF8.GetByteCount(item.GetRawText()));
        await Assert.That(optionalBytes <= 8192).IsTrue();
        string digest = root.GetProperty("detailDigest").GetString()!;
        byte[] next = CliMachineOutput.Serialize(command with { Offset = page, ExpectedDetailDigest = digest }, result, 65_536);
        using JsonDocument continuation = JsonDocument.Parse(next);
        await Assert.That(continuation.RootElement.GetProperty("detail").GetProperty("offset").GetInt32()).IsEqualTo(page);
        await Assert.That(continuation.RootElement.GetProperty("detail").GetProperty("diagnostics").GetArrayLength() > 0).IsTrue();
    }
}
