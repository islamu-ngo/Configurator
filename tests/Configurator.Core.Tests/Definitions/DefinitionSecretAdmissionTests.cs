using System.Text;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Core.Tests.Definitions;

internal sealed class DefinitionSecretAdmissionTests
{
    [Test]
    [Arguments("RS256", "pkcs8-pem", DefinitionSecretAlgorithm.Rs256, DefinitionSecretEncoding.Pkcs8Pem)]
    [Arguments("PS256", "jwk", DefinitionSecretAlgorithm.Ps256, DefinitionSecretEncoding.Jwk)]
    [Arguments("ES256", "pkcs8-pem", DefinitionSecretAlgorithm.Es256, DefinitionSecretEncoding.Pkcs8Pem)]
    public async Task ExactKeyVocabularyPreservesCanonicalIdentityAcrossJsonAndYaml(string algorithm, string encoding,
        DefinitionSecretAlgorithm expectedAlgorithm, DefinitionSecretEncoding expectedEncoding)
    {
        JsonObject source = JsonNode.Parse(DefinitionFixture.Json)!.AsObject();
        JsonObject policy = new() { ["kind"] = "private-key", ["acquisition"] = "existing", ["algorithm"] = algorithm, ["encoding"] = encoding };
        if (algorithm == "ES256") policy["constraints"] = new JsonObject { ["curve"] = "P-256" };
        source["configuration"]!["properties"]!["service.name"]!["x-configurator"] = new JsonObject { ["secret"] = policy };
        Definition json = DefinitionFixture.Parse(source.ToJsonString());
        Definition yaml = DefinitionSourceCodec.ParseYaml(Encoding.UTF8.GetBytes(source.ToJsonString()));
        DefinitionSecretSpecification secret = json.Preparation.Fields.Single().Node.Secret!;
        await Assert.That(secret.Algorithm).IsEqualTo(expectedAlgorithm);
        await Assert.That(secret.Encoding).IsEqualTo(expectedEncoding);
        await Assert.That(yaml.Digest).IsEqualTo(json.Digest);
        if (algorithm == "ES256") await Assert.That(secret.Constraints.Curve).IsEqualTo(DefinitionSecretCurve.P256);
    }

    [Test]
    [Arguments("kind", "\"Password\"")]
    [Arguments("kind", "\"unknown\"")]
    [Arguments("kind", "0")]
    [Arguments("kind", "null")]
    [Arguments("acquisition", "\"Local\"")]
    [Arguments("acquisition", "0")]
    [Arguments("acquisition", "null")]
    [Arguments("algorithm", "\"unknown\"")]
    [Arguments("algorithm", "0")]
    [Arguments("algorithm", "null")]
    [Arguments("encoding", "0")]
    [Arguments("encoding", "null")]
    public async Task ClosedPolicyTokensRejectUnknownCasingNumericAndNull(string member, string token)
    {
        JsonObject source = JsonNode.Parse(DefinitionFixture.Json)!.AsObject();
        JsonObject secret = JsonNode.Parse("""{"kind":"password","acquisition":"existing"}""")!.AsObject();
        secret[member] = JsonNode.Parse(token);
        source["configuration"]!["properties"]!["service.name"]!["x-configurator"] = new JsonObject { ["secret"] = secret };
        await Assert.That(() => DefinitionFixture.Parse(source.ToJsonString())).Throws<DefinitionException>();
    }

    [Test]
    public async Task SecretMetadataEstablishesSensitivityWithoutAnExplicitLabel()
    {
        string json = DefinitionFixture.Json.Replace(oldValue: "\"sensitivity\":\"public\",\"detail\":\"advanced\"",
            newValue: "\"secret\":{\"kind\":\"password\",\"acquisition\":\"existing\"}", StringComparison.Ordinal);
        Definition definition = DefinitionFixture.Parse(json);
        await Assert.That(definition.Preparation.Fields.Single().Sensitivity).IsEqualTo(FieldSensitivity.Secret);
    }

    [Test]
    public async Task ContradictoryPublicSecretDeclarationRejects()
    {
        string json = DefinitionFixture.Json.Replace(oldValue: "\"detail\":\"advanced\"",
            newValue: "\"secret\":{\"kind\":\"password\",\"acquisition\":\"existing\"}", StringComparison.Ordinal);
        await Assert.That(() => DefinitionFixture.Parse(json)).Throws<DefinitionException>();
    }

    [Test]
    [Arguments("public", false)]
    [Arguments("sensitive", false)]
    [Arguments("secret", true)]
    public async Task ReferencesCannotLowerSensitivityOrReplaceAnInheritedPolicy(string sensitivity, bool conflict)
    {
        JsonObject source = JsonNode.Parse(DefinitionFixture.Json)!.AsObject();
        JsonObject configuration = source["configuration"]!.AsObject();
        configuration["$defs"] = JsonNode.Parse("""{"password":{"type":"string","x-configurator":{"secret":{"kind":"password","acquisition":"existing"}}}}""");
        var metadata = new JsonObject { ["sensitivity"] = sensitivity };
        if (conflict) metadata["secret"] = JsonNode.Parse("""{"kind":"password","acquisition":"issuer"}""");
        configuration["properties"]!["service.name"] = new JsonObject { ["$ref"] = "#/$defs/password", ["x-configurator"] = metadata };
        await Assert.That(() => DefinitionFixture.Parse(source.ToJsonString())).Throws<DefinitionException>();
    }

    [Test]
    public async Task OneSecretChildRaisesTheSubtreeFloorWithoutReclassifyingItsPublicSibling()
    {
        JsonObject source = JsonNode.Parse(DefinitionFixture.Json)!.AsObject();
        source["configuration"]!["properties"]!["password"] = JsonNode.Parse(
            """{"type":"string","x-configurator":{"secret":{"kind":"password","acquisition":"existing"}}}""");
        DefinitionNode root = DefinitionFixture.Parse(source.ToJsonString()).Preparation.Configuration;
        await Assert.That(DefinitionSensitivityPolicy.DeclaresSecret(root)).IsFalse();
        await Assert.That(DefinitionSensitivityPolicy.DeclaresSecret(root.Properties["password"])).IsTrue();
        await Assert.That(DefinitionSensitivityPolicy.ContainsSecret(root)).IsTrue();
        await Assert.That(DefinitionSensitivityPolicy.SubtreeSensitivity(root)).IsEqualTo(FieldSensitivity.Secret);
        await Assert.That(DefinitionSensitivityPolicy.SubtreeSensitivity(root.Properties["service.name"]))
            .IsEqualTo(FieldSensitivity.Public);
    }

    [Test]
    public async Task ReferencedSecretRetainsTheSecretFloor()
    {
        JsonObject source = JsonNode.Parse(DefinitionFixture.Json)!.AsObject();
        JsonObject configuration = source["configuration"]!.AsObject();
        configuration["$defs"] = JsonNode.Parse("""{"password":{"type":"string","x-configurator":{"secret":{"kind":"password","acquisition":"existing"}}}}""");
        configuration["properties"]!["service.name"] = new JsonObject { ["$ref"] = "#/$defs/password" };
        await Assert.That(DefinitionFixture.Parse(source.ToJsonString()).Preparation.Fields.Single().Sensitivity).IsEqualTo(FieldSensitivity.Secret);
    }

    [Test]
    [Arguments("{\"type\":\"array\",\"items\":{\"type\":\"string\",\"x-configurator\":{\"secret\":{\"kind\":\"password\",\"acquisition\":\"existing\"}}}}")]
    [Arguments("{\"type\":\"object\",\"additionalProperties\":{\"type\":\"string\",\"x-configurator\":{\"secret\":{\"kind\":\"password\",\"acquisition\":\"existing\"}}}}")]
    public async Task ContainerSensitivityIncludesTypedSecretDescendants(string schema)
    {
        JsonObject source = JsonNode.Parse(DefinitionFixture.Json)!.AsObject();
        source["configuration"]!["properties"]!["service.name"] = JsonNode.Parse(schema);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        await Assert.That(definition.Preparation.Fields.Single().Sensitivity).IsEqualTo(FieldSensitivity.Secret);
        await Assert.That(DefinitionSensitivityPolicy.ContainsSecret(definition.Preparation.Configuration)).IsTrue();
    }

    [Test]
    [Arguments("{\"kind\":\"password\",\"acquisition\":\"local\",\"constraints\":{\"minSymbols\":40},\"generation\":{\"length\":32}}", 80)]
    [Arguments("{\"kind\":\"opaque-token\",\"acquisition\":\"local\",\"encoding\":\"hex\",\"generation\":{\"bytes\":32}}", 32)]
    [Arguments("{\"kind\":\"password-hash\",\"acquisition\":\"local\",\"algorithm\":\"argon2id\",\"constraints\":{\"memoryKiB\":4194304}}", 80)]
    [Arguments("{\"kind\":\"password\",\"acquisition\":\"issuer\",\"generation\":{\"length\":32}}", 80)]
    [Arguments("{\"kind\":\"password\",\"acquisition\":\"existing\",\"constraints\":{\"minSymbols\":1,\"allowedSymbols\":\"!\",\"forbiddenCharacters\":\"!\"}}", 80)]
    [Arguments("{\"kind\":\"digest\",\"acquisition\":\"existing\",\"algorithm\":\"SHA256\",\"encoding\":\"hex\"}", 32)]
    [Arguments("{\"kind\":\"password-hash\",\"acquisition\":\"local\",\"algorithm\":\"argon2id\",\"generation\":{\"input\":\"entered\"}}", 80)]
    public async Task ImpossibleOrHostileRecipesRejectBeforeCollectingAnswers(string secret, int maximum)
    {
        JsonObject source = JsonNode.Parse(DefinitionFixture.Json)!.AsObject();
        JsonObject field = source["configuration"]!["properties"]!["service.name"]!.AsObject();
        field["maxLength"] = maximum;
        field["x-configurator"] = new JsonObject { ["secret"] = JsonNode.Parse(secret) };
        await Assert.That(() => DefinitionFixture.Parse(source.ToJsonString())).Throws<DefinitionException>();
    }

    [Test]
    public async Task GeneratedPasswordInputIsAnAdmittedNestedPolicy()
    {
        JsonObject source = JsonNode.Parse(DefinitionFixture.Json)!.AsObject();
        JsonObject field = source["configuration"]!["properties"]!["service.name"]!.AsObject();
        field["x-configurator"] = JsonNode.Parse("""{"secret":{"kind":"digest","acquisition":"local","algorithm":"SHA256","encoding":"hex","generation":{"input":"generated","password":{"kind":"password","acquisition":"local","generation":{"length":32}}}}}""");
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        await Assert.That(definition.Preparation.Fields.Single().Node.Secret!.Generation!.Password!.Generation!.Length).IsEqualTo(32);
    }
}
