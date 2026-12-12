using System.Text;
using System.Text.Json;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;

namespace Configurator.Core.Tests.Definitions;

internal sealed partial class DefinitionImportTests
{
    [Test]
    public async Task DeclaredCompoundDotenvRoundTripsTypedValuesInBothDialects()
    {
        AnswerSnapshot expected = DefinitionFixture.Answers("""
            {"labels":["north","south"],"list":["$HOME",""],"map":{"nest":{"a":7}},
             "optional":[],"plain":"","ports":[7,-2]}
            """);
        foreach ((string dialect, byte[] input) in new[]
        {
            ("docker-run", "PORTS=7|-2\nLIST=[\"$HOME\", \"\"]\nMAP={ \"nest\": {\"a\":7}}\nOPTIONAL=[]\nPLAIN=\nLABELS=north$south\n"u8.ToArray()),
            ("compose", "PORTS='7|-2'\nLIST='[\"$HOME\", \"\"]'\nMAP='{ \"nest\": {\"a\":7}}'\nOPTIONAL='[]'\nPLAIN=\"\"\nLABELS='north$south'\n"u8.ToArray())
        })
        {
            Definition definition = DefinitionArtifactTests.CompoundDefinition(dialect);
            DefinitionImportResult imported = DefinitionImport.Assess(definition.Preparation, "config", input, Empty());
            await Assert.That(imported.Succeeded).IsTrue();
            await Assert.That(imported.Answers!.Values.Count).IsEqualTo(expected.Values.Count);
            foreach ((string key, JsonElement value) in expected.Values)
                await Assert.That(JsonElement.DeepEquals(element1: imported.Answers.Values[key], element2: value)).IsTrue();

            using DefinitionArtifact? artifact = DefinitionArtifactComposer.Compose(definition.Preparation, "config", imported.Answers).Artifact;
            await Assert.That(artifact is not null).IsTrue();
            DefinitionImportResult reopened = DefinitionImport.Assess(definition.Preparation, "config", artifact!.Bytes, Empty());
            await Assert.That(reopened.Succeeded).IsTrue();
            await Assert.That(reopened.Answers!.Values.Count).IsEqualTo(expected.Values.Count);
            foreach ((string key, JsonElement value) in expected.Values)
                await Assert.That(JsonElement.DeepEquals(element1: reopened.Answers.Values[key], element2: value)).IsTrue();
        }
    }

    [Test]
    public async Task DeclaredCompoundDotenvRefusesMalformedRecordsAtomically()
    {
        Definition definition = DefinitionArtifactTests.CompoundDefinition("docker-run");
        const string prefix = "LIST=[]\nPLAIN=ordinary\n";
        foreach (string map in new[] { "{\"nest\":{\"a\":1}}", "{}" })
        {
            DefinitionImportResult valid = DefinitionImport.Assess(definition.Preparation, "config",
                Encoding.UTF8.GetBytes(prefix + "MAP=" + map + "\n"), Empty());
            await Assert.That(valid.Succeeded).IsTrue();
            await Assert.That(valid.Answers!.Values.ContainsKey("optional")).IsFalse();
        }
        foreach (string map in new[]
        {
            """{"nest":{"a":1,"\u0061":2}}""",
            """{"nest":{"a":1,}}""",
            "{\"nest\":\n{\"a\":1}}",
            "[]", "null", ""
        })
        {
            DefinitionImportResult invalid = DefinitionImport.Assess(definition.Preparation, "config",
                Encoding.UTF8.GetBytes(prefix + "MAP=" + map + "\n"), Empty());
            await Assert.That(invalid.Succeeded).IsFalse();
            await Assert.That(invalid.Answers).IsNull();
        }
    }

    [Test]
    public async Task DelimitedListRejectsEmptyTokensAndNonCanonicalScalarsAtomically()
    {
        Definition definition = DefinitionArtifactTests.CompoundDefinition("docker-run");
        const string prefix = "LIST=[]\nMAP={}\nPLAIN=ordinary\n";
        DefinitionImportResult valid = DefinitionImport.Assess(definition.Preparation, "config",
            Encoding.UTF8.GetBytes(prefix + "PORTS=7\n"), Empty());
        await Assert.That(valid.Succeeded).IsTrue();
        await Assert.That(valid.Answers!.Values["ports"][0].GetInt32()).IsEqualTo(7);
        await Assert.That(valid.Answers.Values.ContainsKey("labels")).IsFalse();
        string max = new('x', 8192);
        DefinitionImportResult atLimit = DefinitionImport.Assess(definition.Preparation, "config",
            Encoding.UTF8.GetBytes(prefix + "LABELS=" + max + "\n"), Empty());
        await Assert.That(atLimit.Succeeded).IsTrue();
        await Assert.That(atLimit.Answers!.Values["labels"][0].GetString()).IsEqualTo(max);
        await Assert.That(DefinitionImport.Assess(definition.Preparation, "config",
            Encoding.UTF8.GetBytes(prefix + "LABELS=" + max + "x\n"), Empty()).Answers).IsNull();
        foreach (string portLine in new[] { "PORTS=", "PORTS=|7", "PORTS=7|", "PORTS=7||8", "PORTS=07|8", "PORTS=7|\n8" })
        {
            DefinitionImportResult invalid = DefinitionImport.Assess(definition.Preparation, "config",
                Encoding.UTF8.GetBytes(prefix + portLine + "\n"), Empty());
            await Assert.That(invalid.Succeeded).IsFalse();
            await Assert.That(invalid.Answers).IsNull();
        }
    }

    [Test]
    public async Task DeclaredCompoundDotenvEnforcesDecodedTextAndValueBytes()
    {
        Definition definition = DefinitionArtifactTests.CompoundDefinition("docker-run");
        const string suffix = "\nMAP={}\nPLAIN=ordinary\n";
        string atLimit = new('x', 8188); // The four JSON brackets/quotes are part of the 8192-byte value.
        DefinitionImportResult valid = DefinitionImport.Assess(definition.Preparation, "config",
            Encoding.UTF8.GetBytes("LIST=[\"" + atLimit + "\"]" + suffix), Empty());
        await Assert.That(valid.Succeeded).IsTrue();
        await Assert.That(valid.Answers!.Values["list"][0].GetString()!.Length).IsEqualTo(8188);
        foreach (string list in new[] { "[\"" + atLimit + "x\"]", """["before\nafter"]""", "[null]" })
        {
            DefinitionImportResult invalid = DefinitionImport.Assess(definition.Preparation, "config",
                Encoding.UTF8.GetBytes("LIST=" + list + suffix), Empty());
            await Assert.That(invalid.Succeeded).IsFalse();
            await Assert.That(invalid.Answers).IsNull();
        }
    }

    [Test]
    public async Task CompoundDotenvEditorDoesNotExposeAContainerWithProtectedDescendants()
    {
        Definition definition = DefinitionArtifactTests.CompoundDefinition("docker-run", protectedLeaf: true);
        AnswerSnapshot answers = DefinitionFixture.Answers("""
            {"list":[],"map":{"nest":{"private":7}},"plain":"ordinary","ports":[7,-2]}
            """);
        DefinitionEditableProjection captured = DefinitionImport.CaptureEditableScope(definition.Preparation, "config", answers);
        await Assert.That(captured.TryConvertValue(key: "LIST", text: """[""]""", out JsonElement list)).IsTrue();
        await Assert.That(list[0].GetString()).IsEqualTo("");
        await Assert.That(captured.Coverage.Single(item => item.Key == "MAP").Kind)
            .IsEqualTo(DefinitionEditableCoverageKind.Protected);
        await Assert.That(captured.TryConvertValue(key: "MAP", text: """{"nest":{"private":8}}""", out _)).IsFalse();
        await Assert.That(captured.TryConvertValue(key: "PORTS", text: "7|-2", out JsonElement ports)).IsTrue();
        await Assert.That(ports[1].GetInt32()).IsEqualTo(-2);
        var entries = captured.FormatValues(answers);
        await Assert.That(entries.ContainsKey("MAP")).IsFalse();
        await Assert.That(entries["LIST"]).IsEqualTo("[]");
        await Assert.That(entries["PORTS"]).IsEqualTo("7|-2");
    }
}
