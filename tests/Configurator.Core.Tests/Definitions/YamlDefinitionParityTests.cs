using System.Text;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Core.Tests.Definitions;

internal sealed class YamlDefinitionParityTests
{
    [Test]
    public async Task ExactDecimalAndExponentScalarsShareJsonIdentity()
    {
        foreach (string number in new[] { "0.5", "5e-1", "-0", "1e-28" })
        {
            // Literal projections let numeric identity be tested without an integer revision constraint.
            string json = DefinitionFixture.Json.Replace(oldValue: "\"op\":\"copy\",\"reference\":{\"scope\":\"root\",\"path\":\"/service.name\"}",
                newValue: "\"op\":\"literal\",\"value\":" + number, StringComparison.Ordinal);
            Definition expected = DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(json));
            string yaml = json.Replace(oldValue: "\"value\":" + number, newValue: "value: " + number, StringComparison.Ordinal);
            await Assert.That(DefinitionSourceCodec.ParseYaml(Encoding.UTF8.GetBytes(yaml)).Digest).IsEqualTo(expected.Digest);
        }
    }

    [Test]
    public async Task TypedMappingKeysAndEmptyPlainScalarsReject()
    {
        foreach (string key in new[] { "true", "false", "null", "0", "0.5", "5e-1" })
        {
            string yaml = DefinitionFixture.Json.Replace(oldValue: "\"name\":", newValue: key + ":", StringComparison.Ordinal);
            await Assert.That(() => DefinitionSourceCodec.ParseYaml(Encoding.UTF8.GetBytes(yaml)))
                .Throws<DefinitionException>();
        }
        string empty = DefinitionFixture.Json.Replace(oldValue: "\"path\":\"/service.name\"", newValue: "\"path\":", StringComparison.Ordinal);
        await Assert.That(() => DefinitionSourceCodec.ParseYaml(Encoding.UTF8.GetBytes(empty)))
            .Throws<DefinitionException>();
    }

    [Test]
    public async Task QuotedNullKeyRemainsAnOrdinaryString()
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        JsonObject members = source["outputs"]!["service.json"]!["projection"]!["members"]!.AsObject();
        JsonNode value = members["name"]!;
        members.Remove("name");
        members["null"] = value;
        string json = source.ToJsonString();
        await Assert.That(DefinitionSourceCodec.ParseYaml(Encoding.UTF8.GetBytes(json)).Digest)
            .IsEqualTo(DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(json)).Digest);
    }

    [Test]
    [Arguments("TrUe")]
    [Arguments("FALSE")]
    [Arguments("NuLl")]
    [Arguments("yEs")]
    [Arguments("nO")]
    [Arguments("On")]
    [Arguments("oFF")]
    [Arguments("~")]
    [Arguments(".NaN")]
    [Arguments(".InF")]
    [Arguments("+.INF")]
    [Arguments("-.inf")]
    public async Task AmbiguousPlainTokensRequireQuoting(string token)
    {
        await Assert.That(() => DefinitionProfile.CanonicalizeYaml(Encoding.UTF8.GetBytes($"value: {token}")))
            .Throws<DefinitionException>();
        byte[] quoted = DefinitionProfile.CanonicalizeYaml(Encoding.UTF8.GetBytes($"value: '{token}'"));
        await Assert.That(JsonNode.Parse(quoted)?["value"]?.GetValue<string>()).IsEqualTo(token);
    }

    [Test]
    public async Task JsonPrimitivesAndNonAsciiLookalikesKeepTheirScalarKinds()
    {
        const string yaml = "a: true\nb: false\nc: null\nd: ye\u017f\ne: .\u0131nf";
        const string json = """{"a":true,"b":false,"c":null,"d":"ye\u017F","e":".\u0131nf"}""";
        byte[] canonical = DefinitionProfile.CanonicalizeYaml(Encoding.UTF8.GetBytes(yaml));
        await Assert.That(Encoding.UTF8.GetString(canonical)).IsEqualTo(json);
    }

    [Test]
    public async Task UnsupportedNumbersAndYamlAuthorityReject()
    {
        foreach (string scalar in new[] { "1e-29", "1e29", "12345678901234567890123456789", "01", "+1", ".nan", "0x12", "1_000", "" })
        {
            string yaml = DefinitionFixture.Json.Replace(oldValue: "\"op\":\"copy\",\"reference\":{\"scope\":\"root\",\"path\":\"/service.name\"}",
                newValue: "\"op\":\"literal\", value: " + scalar, StringComparison.Ordinal);
            await Assert.That(() => DefinitionSourceCodec.ParseYaml(Encoding.UTF8.GetBytes(yaml)))
                .Throws<DefinitionException>();
        }
        foreach (string yaml in new[] { "a: &anchor value\nb: *anchor", "a: !custom value", "%YAML 1.2\n---\na: value", "<<: value", "'<<': value", "---\na: one\n---\nb: two", "a: one\na: two", "a: one\nA: two" })
            await Assert.That(() => DefinitionSourceCodec.ParseYaml(Encoding.UTF8.GetBytes(yaml))).Throws<DefinitionException>();
    }

    [Test]
    public async Task ExactDataKeysRemainDistinctWhileExactDuplicatesReject()
    {
        const string properties = """
            "A":{"type":"string"},"a":{"type":"string"},
            "\u00e9":{"type":"string"},"e\u0301":{"type":"string"},
            """;
        string source = DefinitionFixture.Json.Replace(oldValue: "\"properties\":{", newValue: "\"properties\":{" + properties, StringComparison.Ordinal);
        Definition json = DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(source));
        Definition yaml = DefinitionSourceCodec.ParseYaml(Encoding.UTF8.GetBytes(source));
        await Assert.That(json.Digest).IsEqualTo(yaml.Digest);
        await Assert.That(json.Preparation.Configuration.Properties.Count).IsEqualTo(5);
        await Assert.That(json.Preparation.Configuration.Properties.ContainsKey("A")).IsTrue();
        await Assert.That(json.Preparation.Configuration.Properties.ContainsKey("a")).IsTrue();
        await Assert.That(json.Preparation.Configuration.Properties.ContainsKey("\u00e9")).IsTrue();
        await Assert.That(json.Preparation.Configuration.Properties.ContainsKey("e\u0301")).IsTrue();
        string duplicate = source.Replace(oldValue: "\"a\":{\"type\":\"string\"}", newValue: "\"A\":{\"type\":\"string\"}", StringComparison.Ordinal);
        await Assert.That(() => DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(duplicate))).Throws<DefinitionException>();
        await Assert.That(() => DefinitionSourceCodec.ParseYaml(Encoding.UTF8.GetBytes(duplicate))).Throws<DefinitionException>();
    }
}
