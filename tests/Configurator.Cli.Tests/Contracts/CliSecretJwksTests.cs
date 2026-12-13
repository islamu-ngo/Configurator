using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Configurator.Cli.Tests;

internal sealed class CliSecretJwksTests
{
    [Test]
    [Arguments("ES256", "P-256")]
    [Arguments("ES384", "P-384")]
    [Arguments("ES512", "P-521")]
    [Arguments("RS256", null)]
    [Arguments("PS256", null)]
    public async Task SecretGenerateWritesAThumbprintIdentifiedSigningJwks(string algorithm, string? curve)
    {
        var specification = new JsonObject
        {
            ["kind"] = "private-key",
            ["acquisition"] = "local",
            ["algorithm"] = algorithm,
            ["encoding"] = "jwks",
            ["generation"] = new JsonObject()
        };
        if (curve is not null) specification["constraints"] = new JsonObject { ["curve"] = curve };
        CliFixture io = Fixture("signingKeys", specification);
        await Assert.That(await io.RunAsync("secret", "generate", "--definition", "definition.json", "--pointer", "/signingKeys",
            "--input", "answers.json", "--output", "new.json", "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();

        using JsonDocument answers = JsonDocument.Parse(io.Files["new.json"]);
        string jwks = answers.RootElement.GetProperty("values").GetProperty("signingKeys").GetString()!;
        JsonObject root = JsonNode.Parse(jwks)!.AsObject();
        await Assert.That(root.Count).IsEqualTo(1);
        JsonArray keys = root["keys"]!.AsArray();
        await Assert.That(keys.Count).IsEqualTo(1);
        JsonObject key = keys[0]!.AsObject();
        await Assert.That(Text(key, "kty")).IsEqualTo(curve is null ? "RSA" : "EC");
        await Assert.That(Text(key, "alg")).IsEqualTo(algorithm);
        await Assert.That(Text(key, "use")).IsEqualTo("sig");
        await Assert.That(Text(key, "kid")).IsEqualTo(Thumbprint(key));
        string receipt = Encoding.UTF8.GetString(io.StandardOutput);
        await Assert.That(receipt.Contains(Text(key, "d"), StringComparison.Ordinal)).IsFalse();
        await Assert.That(receipt.Contains(Text(key, "kid"), StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task TamperedJwksAnswerIsRefusedWithAValueFreeDiagnostic()
    {
        using ECDsa native = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ECParameters parameters = native.ExportParameters(includePrivateParameters: true);
        byte[] x = parameters.Q.X!;
        x[^1] ^= 1;
        string privateScalar = Base64Url.EncodeToString(parameters.D!);
        CryptographicOperations.ZeroMemory(parameters.D);
        var key = new JsonObject
        {
            ["kty"] = "EC",
            ["alg"] = "ES256",
            ["crv"] = "P-256",
            ["x"] = Base64Url.EncodeToString(x),
            ["y"] = Base64Url.EncodeToString(parameters.Q.Y!),
            ["d"] = privateScalar,
            ["use"] = "sig"
        };
        key["kid"] = Thumbprint(key);
        string tampered = new JsonObject { ["keys"] = new JsonArray(key) }.ToJsonString();
        CliFixture io = Fixture("signingKeys", JsonNode.Parse("""
            {"kind":"private-key","acquisition":"existing","algorithm":"ES256","encoding":"jwks","constraints":{"curve":"P-256"}}
            """)!.AsObject());
        io.Files["answers.json"] = Encoding.UTF8.GetBytes(new JsonObject
        {
            ["answerContractVersion"] = "0.0.1",
            ["values"] = new JsonObject { ["service.name"] = "private-answer-marker", ["signingKeys"] = tampered },
            ["omitted"] = new JsonArray()
        }.ToJsonString());

        await Assert.That(await io.ArtifactAsync("validate").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Validation);
        string receipt = Encoding.UTF8.GetString(io.StandardOutput);
        await Assert.That(Codes(io.StandardOutput).Contains("secret-key-format-invalid")).IsTrue();
        await Assert.That(receipt.Contains(privateScalar, StringComparison.Ordinal)).IsFalse();
        await Assert.That(receipt.Contains("private-answer-marker", StringComparison.Ordinal)).IsFalse();
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
    }

    [Test]
    public async Task BlockingConstraintEmitsSeverityConstraintIdAndTargets()
    {
        CliFixture io = ConstraintFixture("error");
        await Assert.That(await io.ArtifactAsync("validate").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Validation);
        JsonElement diagnostic = ConstraintDiagnostic(io.StandardOutput);
        await Assert.That(diagnostic.GetProperty("severity").GetString()).IsEqualTo("error");
        await Assert.That(diagnostic.GetProperty("constraintId").GetString()).IsEqualTo("name-must-change");
        JsonElement targets = diagnostic.GetProperty("targets");
        await Assert.That(targets.ValueKind).IsEqualTo(JsonValueKind.Array);
        await Assert.That(targets.GetArrayLength()).IsEqualTo(1);
        await Assert.That(targets[0].GetRawText().Contains("service.name", StringComparison.Ordinal)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput).Contains("private-answer-marker", StringComparison.Ordinal)).IsFalse();
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
    }

    [Test]
    public async Task AdvisoryConstraintRemainsVisibleAsAWarningWithoutBlocking()
    {
        CliFixture io = ConstraintFixture("warning");
        await Assert.That(await io.ArtifactAsync("validate").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        JsonElement diagnostic = ConstraintDiagnostic(io.StandardOutput);
        await Assert.That(diagnostic.GetProperty("severity").GetString()).IsEqualTo("warning");
        await Assert.That(diagnostic.GetProperty("constraintId").GetString()).IsEqualTo("name-must-change");
        await Assert.That(diagnostic.GetProperty("targets").GetArrayLength()).IsEqualTo(1);
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
    }

    private static CliFixture Fixture(string name, JsonObject specification)
    {
        var io = new CliFixture();
        JsonNode definition = JsonNode.Parse(CliFixture.Definition)!;
        definition["configuration"]!["properties"]![name] = new JsonObject
        {
            ["type"] = "string",
            ["x-configurator"] = new JsonObject { ["secret"] = specification }
        };
        io.Files["definition.json"] = Encoding.UTF8.GetBytes(definition.ToJsonString());
        return io;
    }

    private static CliFixture ConstraintFixture(string severity)
    {
        var io = new CliFixture();
        JsonNode definition = JsonNode.Parse(CliFixture.Definition)!;
        definition["configuration"]!["x-configurator"]!["constraints"] = new JsonArray(new JsonObject
        {
            ["id"] = "name-must-change",
            ["severity"] = severity,
            ["targets"] = new JsonArray("/service.name"),
            ["assert"] = new JsonObject
            {
                ["op"] = "notEquals",
                ["reference"] = new JsonObject { ["scope"] = "root", ["path"] = "/service.name" },
                ["value"] = "private-answer-marker"
            }
        });
        io.Files["definition.json"] = Encoding.UTF8.GetBytes(definition.ToJsonString());
        return io;
    }

    private static JsonElement ConstraintDiagnostic(byte[] output)
    {
        using JsonDocument receipt = JsonDocument.Parse(output);
        foreach (JsonElement diagnostic in receipt.RootElement.GetProperty("diagnostics").EnumerateArray())
            if (diagnostic.TryGetProperty("constraintId", out _)) return diagnostic.Clone();
        throw new InvalidOperationException("Expected one constraint diagnostic in the machine receipt.");
    }

    private static string[] Codes(byte[] output)
    {
        using JsonDocument receipt = JsonDocument.Parse(output);
        return receipt.RootElement.GetProperty("diagnostics").EnumerateArray()
            .Select(diagnostic => diagnostic.GetProperty("code").GetString()!).ToArray();
    }

    private static string Text(JsonObject key, string member) => key[member]!.GetValue<string>();

    /// <summary>RFC 7638 section 3.2: required public members only, lexicographic order, no whitespace, SHA-256, base64url.</summary>
    private static string Thumbprint(JsonObject key)
    {
        string canonical = Text(key, "kty") == "EC"
            ? "{\"crv\":\"" + Text(key, "crv") + "\",\"kty\":\"EC\",\"x\":\"" + Text(key, "x") + "\",\"y\":\"" + Text(key, "y") + "\"}"
            : "{\"e\":\"" + Text(key, "e") + "\",\"kty\":\"RSA\",\"n\":\"" + Text(key, "n") + "\"}";
        return Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
