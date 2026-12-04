using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;

namespace Configurator.Core.Tests.Definitions;

public sealed class DefinitionImportTests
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
                await Assert.That(JsonElement.DeepEquals(imported.Answers.Values[key], value)).IsTrue();

            using DefinitionArtifact? artifact = DefinitionArtifactComposer.Compose(definition.Preparation, "config", imported.Answers).Artifact;
            await Assert.That(artifact is not null).IsTrue();
            DefinitionImportResult reopened = DefinitionImport.Assess(definition.Preparation, "config", artifact!.Bytes, Empty());
            await Assert.That(reopened.Succeeded).IsTrue();
            await Assert.That(reopened.Answers!.Values.Count).IsEqualTo(expected.Values.Count);
            foreach ((string key, JsonElement value) in expected.Values)
                await Assert.That(JsonElement.DeepEquals(reopened.Answers.Values[key], value)).IsTrue();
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
        await Assert.That(captured.TryConvertValue("LIST", """[""]""", out JsonElement list)).IsTrue();
        await Assert.That(list[0].GetString()).IsEqualTo("");
        await Assert.That(captured.Coverage.Single(item => item.Key == "MAP").Kind)
            .IsEqualTo(DefinitionEditableCoverageKind.Protected);
        await Assert.That(captured.TryConvertValue("MAP", """{"nest":{"private":8}}""", out _)).IsFalse();
        await Assert.That(captured.TryConvertValue("PORTS", "7|-2", out JsonElement ports)).IsTrue();
        await Assert.That(ports[1].GetInt32()).IsEqualTo(-2);
        var entries = captured.FormatValues(answers);
        await Assert.That(entries.ContainsKey("MAP")).IsFalse();
        await Assert.That(entries["LIST"]).IsEqualTo("[]");
        await Assert.That(entries["PORTS"]).IsEqualTo("7|-2");
    }

    [Test]
    public async Task UnaddressableTargetPointersRefuseWithoutThrowing()
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["outputs"]!["service.json"]!["projection"]!["members"] = new JsonObject
        {
            [new string('x', 65_536)] = JsonNode.Parse(
                """{"op":"copy","reference":{"scope":"root","path":"/service.name"}}""")
        };
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        await Assert.That(DefinitionImport.CanImport(definition.Preparation, "config")).IsFalse();
        DefinitionImportResult result = DefinitionImport.Assess(definition.Preparation, "config", "{}"u8.ToArray(), Empty());
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Answers).IsNull();
        await Assert.That(result.Diagnostic).IsNull();
    }

    [Test]
    public async Task NestedCopiesReconstructExactPointersAndRoundTripIndependentBytes()
    {
        foreach ((string format, string bytes) in new[]
        {
            ("json", """{"out":{"literal/name":"host","tilde~name":7}}"""),
            ("yaml", "\"out\":\n  \"literal/name\": \"host\"\n  \"tilde~name\": 7\n")
        })
        {
            Definition definition = NestedDefinition(format);
            DefinitionImportResult result = DefinitionImport.Assess(definition.Preparation, "nested",
                Encoding.UTF8.GetBytes(bytes), Empty());
            await Assert.That(result.Succeeded).IsTrue();
            await Assert.That(JsonElement.DeepEquals(result.Answers!.Values["options"],
                JsonSerializer.SerializeToElement(new Dictionary<string, object>
                {
                    ["db/host"] = "host",
                    ["~port"] = 7
                }))).IsTrue();
            await Assert.That(result.ProvidedFields.SequenceEqual(["options"])).IsTrue();
            DefinitionArtifactResult roundTrip = DefinitionArtifactComposer.Compose(definition.Preparation, "nested", result.Answers);
            await Assert.That(roundTrip.Succeeded).IsTrue();
            await Assert.That(Encoding.UTF8.GetString(roundTrip.Artifact!.Bytes.Span)).IsEqualTo(bytes);
        }
    }

    [Test]
    public async Task NestedImportMergesSiblingsAndProtectsConflictsAndExplicitOmissions()
    {
        Definition definition = NestedDefinition("json");
        var current = new AnswerSnapshot(8, new Dictionary<string, JsonElement>
        {
            ["options"] = JsonSerializer.SerializeToElement(new Dictionary<string, object>
            {
                ["db/host"] = "old",
                ["~port"] = 9
            })
        });
        byte[] bytes = """{"out":{"literal/name":"new"}}"""u8.ToArray();
        DefinitionImportResult conflict = DefinitionImport.Assess(definition.Preparation, "nested", bytes, current);
        await Assert.That(conflict.Code).IsEqualTo("answer-conflict");
        await Assert.That(conflict.Answers).IsNull();
        await Assert.That(current.Values["options"].GetProperty("db/host").GetString()).IsEqualTo("old");
        await Assert.That(current.InputRevision).IsEqualTo(8);
        DefinitionImportResult replaced = DefinitionImport.Assess(definition.Preparation, "nested", bytes, current,
            new HashSet<string>(StringComparer.Ordinal) { "options" });
        await Assert.That(replaced.Succeeded).IsTrue();
        await Assert.That(replaced.Answers!.Values["options"].GetProperty("db/host").GetString()).IsEqualTo("new");
        await Assert.That(replaced.Answers.Values["options"].GetProperty("~port").GetInt32()).IsEqualTo(9);
        foreach (string pointer in new[] { "/options", "/options/db~1host" })
        {
            var omitted = new AnswerSnapshot(8, new Dictionary<string, JsonElement>(),
                [DefinitionPath.Parse(pointer)]);
            DefinitionImportResult result = DefinitionImport.Assess(definition.Preparation, "nested", bytes, omitted,
                new HashSet<string>(StringComparer.Ordinal) { "options" });
            await Assert.That(result.Code).IsEqualTo("answer-conflict");
            await Assert.That(result.Answers).IsNull();
            await Assert.That(omitted.Omitted.Contains(DefinitionPath.Parse(pointer))).IsTrue();
        }
    }

    [Test]
    public async Task UnknownNestedInputRejectsAtomicallyWithoutPrivateDiagnostics()
    {
        Definition definition = NestedDefinition("json");
        foreach (string input in new[]
        {
            """{"out":{"literal/name":"host","synthetic-private-key":"synthetic-private-value"}}""",
            """{"out":{"literal/name":"host"},"synthetic-private-key":{}}""",
            """{"out":[]}""",
            """{"out":{"literal/name":"host","literal/name":"other"}}"""
        })
        {
            DefinitionImportResult result = DefinitionImport.Assess(definition.Preparation, "nested",
                Encoding.UTF8.GetBytes(input), Empty());
            await Assert.That(result.Succeeded).IsFalse();
            await Assert.That(result.Answers).IsNull();
            await Assert.That(result.Diagnostic).IsNull();
            await Assert.That(result.ToString()).DoesNotContain("synthetic-private");
        }
    }

    [Test]
    public async Task WholeRootCopyPreservesDeclaredTypedMapEntriesAndRejectsInvalidEntries()
    {
        JsonNode source = JsonNode.Parse(Source)!;
        source["configuration"]!["additionalProperties"] = JsonNode.Parse("""{"type":"integer"}""");
        source["outputs"] = JsonNode.Parse("""
            {"root.json":{"id":"root","format":"json","projection":{"op":"copy","reference":{"scope":"root","path":""}}}}
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        const string bytes = """{"synthetic-private/key":7}""";
        DefinitionImportResult result = DefinitionImport.Assess(definition.Preparation, "root",
            Encoding.UTF8.GetBytes(bytes), Empty());
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(result.Answers!.Values["synthetic-private/key"].GetInt32()).IsEqualTo(7);
        await Assert.That(result.ProvidedFields.Count).IsEqualTo(0);
        DefinitionArtifactResult composed = DefinitionArtifactComposer.Compose(definition.Preparation, "root", result.Answers);
        await Assert.That(Encoding.UTF8.GetString(composed.Artifact!.Bytes.Span)).IsEqualTo(bytes);
        DefinitionImportResult invalid = DefinitionImport.Assess(definition.Preparation, "root",
            """{"synthetic-private/key":"invalid"}"""u8.ToArray(), Empty());
        await Assert.That(invalid.Succeeded).IsFalse();
        await Assert.That(invalid.Answers).IsNull();
        await Assert.That(invalid.Diagnostic).IsNull();
        var current = new AnswerSnapshot(2, new Dictionary<string, JsonElement>
        {
            ["synthetic-private/key"] = JsonSerializer.SerializeToElement(8)
        });
        DefinitionImportResult conflict = DefinitionImport.Assess(definition.Preparation, "root",
            Encoding.UTF8.GetBytes(bytes), current);
        await Assert.That(conflict.Code).IsEqualTo("answer-conflict");
        await Assert.That(conflict.Diagnostic).IsNull();
    }

    [Test]
    public async Task NestedDotenvCopiesRestoreDeclaredScalarTypes()
    {
        Definition definition = NestedDefinition("dotenv");
        DefinitionImportResult result = DefinitionImport.Assess(definition.Preparation, "nested",
            "HOST=host\nPORT=7\n"u8.ToArray(), Empty());
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(result.Answers!.Values["options"].GetProperty("db/host").GetString()).IsEqualTo("host");
        await Assert.That(result.Answers.Values["options"].GetProperty("~port").GetInt32()).IsEqualTo(7);
        await Assert.That(DefinitionImport.Assess(definition.Preparation, "nested",
            "PORT=07\n"u8.ToArray(), Empty()).Succeeded).IsFalse();
    }

    [Test]
    public async Task SourceOverlapAndArrayIndexMappingsHaveNoInverse()
    {
        foreach (string members in new[]
        {
            """{"a":{"op":"copy","reference":{"scope":"root","path":"/options"}},"b":{"op":"copy","reference":{"scope":"root","path":"/options/db~1host"}}}""",
            """{"a":{"op":"copy","reference":{"scope":"root","path":"/options/db~1host"}},"b":{"op":"copy","reference":{"scope":"root","path":"/options"}}}""",
            """{"a":{"op":"copy","reference":{"scope":"root","path":"/options"}},"b":{"op":"copy","reference":{"scope":"root","path":"/options"}}}""",
            """{"a":{"op":"copy","reference":{"scope":"root","path":"/tags/0"}}}"""
        })
        {
            JsonNode source = NestedSource("json");
            source["outputs"]!["nested.json"]!["projection"]!["members"] = JsonNode.Parse(members);
            Definition definition = DefinitionFixture.Parse(source.ToJsonString());
            await Assert.That(DefinitionImport.CanImport(definition.Preparation, "nested")).IsFalse();
            await Assert.That(DefinitionImport.Assess(definition.Preparation, "nested",
                """{"a":"host"}"""u8.ToArray(), Empty()).Answers).IsNull();
        }
    }

    [Test]
    public async Task CoreCandidateValidationOwnsNestedSourceApplicability()
    {
        JsonNode source = NestedSource("json");
        source["configuration"]!["properties"]!["options"]!["properties"]!["db/host"]!["x-configurator"] =
            JsonNode.Parse("""
                {"sensitivity":"public","applicableWhen":{"op":"equals","reference":{"scope":"root","path":"/enabled"},"value":true}}
                """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        foreach (bool enabled in new[] { false, true })
        {
            var current = new AnswerSnapshot(3, new Dictionary<string, JsonElement>
            {
                ["enabled"] = JsonSerializer.SerializeToElement(enabled)
            });
            DefinitionImportResult result = DefinitionImport.Assess(definition.Preparation, "nested",
                """{"out":{"literal/name":"host"}}"""u8.ToArray(), current);
            await Assert.That(result.Succeeded).IsEqualTo(enabled);
            if (!enabled) await Assert.That(result.Answers).IsNull();
        }
    }

    [Test]
    public async Task WholeCopiesProtectOmittedDescendantsAndRejectUndeclaredMembers()
    {
        JsonNode source = NestedSource("json");
        source["outputs"]!["nested.json"]!["projection"] = JsonNode.Parse("""
            {"op":"object","members":{"out":{"op":"copy","reference":{"scope":"root","path":"/options"}}}}
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        var omitted = new AnswerSnapshot(4, new Dictionary<string, JsonElement>(),
            [DefinitionPath.Parse("/options/db~1host")]);
        DefinitionImportResult conflict = DefinitionImport.Assess(definition.Preparation, "nested",
            """{"out":{"db/host":"host"}}"""u8.ToArray(), omitted,
            new HashSet<string>(StringComparer.Ordinal) { "options" });
        await Assert.That(conflict.Code).IsEqualTo("answer-conflict");
        await Assert.That(conflict.Answers).IsNull();
        DefinitionImportResult sibling = DefinitionImport.Assess(definition.Preparation, "nested",
            """{"out":{"~port":7}}"""u8.ToArray(), omitted);
        await Assert.That(sibling.Succeeded).IsTrue();
        await Assert.That(sibling.Answers!.Omitted.Contains(DefinitionPath.Parse("/options/db~1host"))).IsTrue();
        DefinitionImportResult unknown = DefinitionImport.Assess(definition.Preparation, "nested",
            """{"out":{"synthetic-private-key":"synthetic-private-value"}}"""u8.ToArray(), Empty());
        await Assert.That(unknown.Succeeded).IsFalse();
        await Assert.That(unknown.Answers).IsNull();
        await Assert.That(unknown.Diagnostic!.RelativePath.Count).IsEqualTo(0);
        await Assert.That(unknown.Diagnostic.ToString()).DoesNotContain("synthetic-private");
    }

    [Test]
    public async Task WholeArraysLiteralNumericPropertiesAndIdentityRepeatsImport()
    {
        JsonNode source = NestedSource("json");
        source["configuration"]!["properties"]!["options"]!["properties"]!["0"] =
            JsonNode.Parse("""{"type":"string"}""");
        source["outputs"]!["nested.json"]!["projection"] = JsonNode.Parse("""
            {"op":"object","members":{
             "array":{"op":"copy","reference":{"scope":"root","path":"/tags"}},
             "literal":{"op":"copy","reference":{"scope":"root","path":"/options/0"}}}}
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        DefinitionImportResult result = DefinitionImport.Assess(definition.Preparation, "nested",
            """{"array":["one","two"],"literal":"zero"}"""u8.ToArray(), Empty());
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(result.Answers!.Values["tags"].GetArrayLength()).IsEqualTo(2);
        await Assert.That(result.Answers.Values["options"].GetProperty("0").GetString()).IsEqualTo("zero");
        source["outputs"]!["nested.json"]!["projection"]!["members"]!["array"] = JsonNode.Parse("""
            {"op":"repeat","reference":{"scope":"root","path":"/tags"},
             "item":{"op":"copy","reference":{"scope":"item","path":""}}}
            """);
        Definition repeated = DefinitionFixture.Parse(source.ToJsonString());
        await Assert.That(DefinitionImport.CanImport(repeated.Preparation, "nested")).IsTrue();
        await Assert.That(DefinitionImport.Assess(repeated.Preparation, "nested",
            """{"array":["one"]}"""u8.ToArray(), Empty()).Answers!.Values["tags"].GetRawText()).IsEqualTo("""["one"]""");
    }

    private static Definition NestedDefinition(string format) => DefinitionFixture.Parse(NestedSource(format).ToJsonString());

    private static JsonNode NestedSource(string format)
    {
        JsonNode source = JsonNode.Parse(Source)!;
        source["configuration"]!["properties"]!["options"] = JsonNode.Parse("""
            {"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
             "properties":{"db/host":{"type":"string"},"~port":{"type":"integer"}}}
            """);
        source["outputs"] = format == "dotenv" ? JsonNode.Parse("""
            {"nested.env":{"id":"nested","format":"dotenv",
             "bindings":{"HOST":{"scope":"root","path":"/options/db~1host"},"PORT":{"scope":"root","path":"/options/~0port"}}}}
            """) : JsonNode.Parse("""
            {"nested.json":{"id":"nested","format":"json",
             "projection":{"op":"object","members":{"out":{"op":"object","members":{
              "literal/name":{"op":"copy","reference":{"scope":"root","path":"/options/db~1host"}},
              "tilde~name":{"op":"copy","reference":{"scope":"root","path":"/options/~0port"}}}}}}}}
            """);
        if (format != "dotenv") source["outputs"]!["nested.json"]!["format"] = format;
        return source;
    }

    [Test]
    public async Task InvalidNestedImportRetainsOnlyTheAdmittedLiteralDiagnosticPath()
    {
        JsonNode source = JsonNode.Parse(Source)!;
        source["configuration"]!["properties"]!["options"] = JsonNode.Parse("""
        {"type":"object","title":"Options","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
         "properties":{"db.host":{"type":"string","title":"Host","maxLength":3,"x-configurator":{"sensitivity":"public"}}}}
        """);
        source["outputs"]!["config.json"]!["projection"]!["members"]!["options"] = JsonNode.Parse(
            """{"op":"copy","reference":{"scope":"root","path":"/options"}}""");
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        DefinitionImportResult result = DefinitionImport.Assess(definition.Preparation, "config",
            """{"enabled":true,"options":{"db.host":"synthetic-private-import"}}"""u8.ToArray(), Empty());
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Answers).IsNull();
        await Assert.That(result.Diagnostic!.FieldId).IsEqualTo("options");
        await Assert.That(result.Diagnostic.Location).IsNull();
        await Assert.That(result.Schema!.FieldId).IsEqualTo("options");
        await Assert.That(result.Schema.RelativePath.Count).IsEqualTo(1);
        await Assert.That(result.Schema.RelativePath[0]).IsEqualTo("db.host");
        await Assert.That(result.ToString()).DoesNotContain("synthetic-private-import");
    }

    [Test]
    public async Task NestedAnswerConflictsReportAllowlistedSchemaPathAcrossAllFiveShapesWithoutLeakingPrivateKeys()
    {
        // Shape 1 & 4: leaf-projected conflict & omitted ancestor under leaf import
        Definition leafDefinition = NestedDefinition("json");
        AnswerSnapshot leafCurrent = new(1, new Dictionary<string, JsonElement>
        {
            ["options"] = JsonSerializer.SerializeToElement(new Dictionary<string, object?>
            {
                ["db/host"] = "existing-canary-host"
            })
        });
        DefinitionImportResult leafConflict = DefinitionImport.Assess(
            leafDefinition.Preparation,
            "nested",
            """{"out":{"literal/name":"synthetic-canary-secret"}}"""u8.ToArray(),
            leafCurrent);
        await Assert.That(leafConflict.Succeeded).IsFalse();
        await Assert.That(leafConflict.Code).IsEqualTo("answer-conflict");
        await Assert.That(leafConflict.Diagnostic!.FieldId).IsEqualTo("options");
        await Assert.That(leafConflict.Diagnostic.Location).IsNull();
        await Assert.That(leafConflict.Schema!.FieldId).IsEqualTo("options");
        await Assert.That(leafConflict.Schema.RelativePath).IsEquivalentTo(["db/host"]);
        await Assert.That(leafConflict.ToString()).DoesNotContain("synthetic-canary-secret");

        AnswerSnapshot omittedAncestor = new(1, new Dictionary<string, JsonElement>(), [DefinitionPath.Parse("/options")]);
        DefinitionImportResult omittedAncestorConflict = DefinitionImport.Assess(
            leafDefinition.Preparation,
            "nested",
            """{"out":{"literal/name":"synthetic-canary-secret"}}"""u8.ToArray(),
            omittedAncestor);
        await Assert.That(omittedAncestorConflict.Succeeded).IsFalse();
        await Assert.That(omittedAncestorConflict.Code).IsEqualTo("answer-conflict");
        await Assert.That(omittedAncestorConflict.Diagnostic!.Location).IsNull();
        await Assert.That(omittedAncestorConflict.Schema!.FieldId).IsEqualTo("options");
        await Assert.That(omittedAncestorConflict.Schema.RelativePath).IsEquivalentTo(["db/host"]);

        // Shapes 2, 3, 5 & dynamic map privacy boundary
        JsonNode deepSource = JsonNode.Parse(Source)!;
        deepSource["configuration"]!["properties"]!["options"] = JsonNode.Parse("""
            {"type":"object","title":"Options","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
             "properties":{
               "db":{"type":"object","title":"Database","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
                 "properties":{
                   "host":{"type":"string","title":"Database host","x-configurator":{"sensitivity":"public"}},
                   "port":{"type":"integer","title":"Database port","x-configurator":{"sensitivity":"public"}}}},
               "labels":{"type":"object","title":"Labels","additionalProperties":{"type":"string","x-configurator":{"sensitivity":"public"}},"x-configurator":{"sensitivity":"public"}}}}
            """);
        deepSource["outputs"] = JsonNode.Parse("""
            {"whole.json":{"id":"whole","format":"json",
               "projection":{"op":"object","members":{"options":{"op":"copy","reference":{"scope":"root","path":"/options"}}}}},
             "deep.json":{"id":"deep","format":"json",
               "projection":{"op":"object","members":{"host":{"op":"copy","reference":{"scope":"root","path":"/options/db/host"}}}}}}
            """);
        Definition deepDefinition = DefinitionFixture.Parse(deepSource.ToJsonString());

        // Shape 2: whole-object conflict differing on declared inner property options.db.host
        AnswerSnapshot wholeCurrent = new(1, new Dictionary<string, JsonElement>
        {
            ["options"] = JsonDocument.Parse("""{"db":{"host":"old.example","port":5432}}""").RootElement.Clone()
        });
        DefinitionImportResult wholeConflict = DefinitionImport.Assess(
            deepDefinition.Preparation,
            "whole",
            """{"options":{"db":{"host":"synthetic-canary-secret","port":5432}}}"""u8.ToArray(),
            wholeCurrent);
        await Assert.That(wholeConflict.Succeeded).IsFalse();
        await Assert.That(wholeConflict.Code).IsEqualTo("answer-conflict");
        await Assert.That(wholeConflict.Diagnostic!.Location).IsNull();
        await Assert.That(wholeConflict.Schema!.FieldId).IsEqualTo("options");
        await Assert.That(wholeConflict.Schema.RelativePath).IsEquivalentTo(["db", "host"]);
        await Assert.That(wholeConflict.ToString()).DoesNotContain("synthetic-canary-secret");

        // Shape 3: omitted child under whole-object import
        AnswerSnapshot omittedChild = new(1, new Dictionary<string, JsonElement>(), [DefinitionPath.Parse("/options/db/host")]);
        DefinitionImportResult omittedChildConflict = DefinitionImport.Assess(
            deepDefinition.Preparation,
            "whole",
            """{"options":{"db":{"host":"synthetic-canary-secret"}}}"""u8.ToArray(),
            omittedChild);
        await Assert.That(omittedChildConflict.Succeeded).IsFalse();
        await Assert.That(omittedChildConflict.Code).IsEqualTo("answer-conflict");
        await Assert.That(omittedChildConflict.Diagnostic!.Location).IsNull();
        await Assert.That(omittedChildConflict.Schema!.FieldId).IsEqualTo("options");
        await Assert.That(omittedChildConflict.Schema.RelativePath).IsEquivalentTo(["db", "host"]);

        // Shape 5: intermediate scalar-vs-object collision at options.db
        AnswerSnapshot scalarIntermediate = new(1, new Dictionary<string, JsonElement>
        {
            ["options"] = JsonDocument.Parse("""{"db":"scalar-existing-canary"}""").RootElement.Clone()
        });
        DefinitionImportResult intermediateConflict = DefinitionImport.Assess(
            deepDefinition.Preparation,
            "deep",
            """{"host":"synthetic-canary-secret"}"""u8.ToArray(),
            scalarIntermediate);
        await Assert.That(intermediateConflict.Succeeded).IsFalse();
        await Assert.That(intermediateConflict.Code).IsEqualTo("answer-conflict");
        await Assert.That(intermediateConflict.Diagnostic!.Location).IsNull();
        await Assert.That(intermediateConflict.Schema!.FieldId).IsEqualTo("options");
        await Assert.That(intermediateConflict.Schema.RelativePath).IsEquivalentTo(["db"]);
        await Assert.That(intermediateConflict.ToString()).DoesNotContain("scalar-existing-canary");

        // Privacy worst break: conflict inside dynamic map (additionalProperties) must stop before private map key.
        AnswerSnapshot mapCurrent = new(1, new Dictionary<string, JsonElement>
        {
            ["options"] = JsonDocument.Parse("""{"labels":{"synthetic-private-map-key":"old"}}""").RootElement.Clone()
        });
        DefinitionImportResult mapConflict = DefinitionImport.Assess(
            deepDefinition.Preparation,
            "whole",
            """{"options":{"labels":{"synthetic-private-map-key":"synthetic-canary-secret"}}}"""u8.ToArray(),
            mapCurrent);
        await Assert.That(mapConflict.Succeeded).IsFalse();
        await Assert.That(mapConflict.Code).IsEqualTo("answer-conflict");
        await Assert.That(mapConflict.Diagnostic!.Location).IsNull();
        await Assert.That(mapConflict.Schema!.FieldId).IsEqualTo("options");
        await Assert.That(mapConflict.Schema.RelativePath).IsEquivalentTo(["labels"]);
        await Assert.That(mapConflict.Schema.RelativePath).DoesNotContain("synthetic-private-map-key");
        await Assert.That(mapConflict.ToString()).DoesNotContain("synthetic-private-map-key");
        await Assert.That(mapConflict.ToString()).DoesNotContain("synthetic-canary-secret");
    }

    [Test]
    public async Task DirectCopyPrefillsWithoutRevealingValuesInResultText()
    {
        Definition definition = Definition();
        DefinitionImportResult result = DefinitionImport.Assess(definition.Preparation, "config",
            """{"name":"private-import-marker","enabled":true}"""u8.ToArray(), Empty());

        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(result.Answers!.InputRevision).IsEqualTo(1);
        await Assert.That(result.Answers.Values["service.name"].GetString()).IsEqualTo("private-import-marker");
        await Assert.That(result.ProvidedFields.Count).IsEqualTo(2);
        await Assert.That(result.ProvidedFields).Contains("enabled");
        await Assert.That(result.ProvidedFields).Contains("service.name");
        await Assert.That(DefinitionImport.CanImport(definition.Preparation, "config")).IsTrue();
        await Assert.That(DefinitionImport.CanImport(definition.Preparation, "transformed")).IsTrue();
        await Assert.That(result.ToString()).DoesNotContain("private-import-marker");
    }

    [Test]
    public async Task AmbiguousInvalidAndUnsupportedInputLeavesAnswersUnchanged()
    {
        Definition definition = Definition();
        foreach (byte[] bytes in new[]
        {
            """{"name":"one","name":"two"}"""u8.ToArray(),
            """{"name":"private-import-marker","extra":1}"""u8.ToArray(),
            """{"name":42}"""u8.ToArray(),
            "{bad}"u8.ToArray(),
            new byte[4_194_305]
        })
        {
            DefinitionImportResult result = DefinitionImport.Assess(definition.Preparation, "config", bytes, Empty());
            await Assert.That(result.Succeeded).IsFalse();
            await Assert.That(result.Answers).IsNull();
            await Assert.That(result.ToString()).DoesNotContain("private-import-marker");
        }

        DefinitionImportResult transformed = DefinitionImport.Assess(definition.Preparation, "transformed",
            """{"enabled":true}"""u8.ToArray(), Empty());
        await Assert.That(transformed.Succeeded).IsFalse();
        DefinitionImportResult conditional = DefinitionImport.Assess(definition.Preparation, "conditional",
            """{"enabled":true}"""u8.ToArray(), Empty());
        await Assert.That(conditional.Succeeded).IsFalse();
        DefinitionImportResult repeated = DefinitionImport.Assess(definition.Preparation, "repeated",
            """{"enabled":true}"""u8.ToArray(), Empty());
        await Assert.That(repeated.Succeeded).IsFalse();
    }

    [Test]
    public async Task DotenvAndYamlUseDeclaredFieldTypes()
    {
        Definition definition = Definition();
        DefinitionImportResult dotenv = DefinitionImport.Assess(definition.Preparation, "environment",
            "ENABLED=true\nNAME=private-import-marker\nCOUNT=7\nRATE=1.5\n"u8.ToArray(), Empty());
        await Assert.That(dotenv.Succeeded).IsTrue();
        await Assert.That(dotenv.Answers!.Values["enabled"].ValueKind).IsEqualTo(JsonValueKind.True);
        await Assert.That(dotenv.Answers.Values["service.name"].GetString()).IsEqualTo("private-import-marker");
        await Assert.That(dotenv.Answers.Values["count"].GetInt64()).IsEqualTo(7);
        await Assert.That(dotenv.Answers.Values["rate"].GetDecimal()).IsEqualTo(1.5m);
        DefinitionImportResult yaml = DefinitionImport.Assess(definition.Preparation, "yaml",
            "enabled: true\nname: private-import-marker\n"u8.ToArray(), Empty());
        await Assert.That(yaml.Succeeded).IsTrue();
        await Assert.That(yaml.Answers!.Values["enabled"].ValueKind).IsEqualTo(JsonValueKind.True);
        await Assert.That(DefinitionImport.Assess(definition.Preparation, "environment",
            "ENABLED=TRUE\n"u8.ToArray(), Empty()).Succeeded).IsFalse();
        JsonNode unsupported = JsonNode.Parse(Source)!;
        unsupported["outputs"]!["unsupported.env"] = JsonNode.Parse("""
            {"id":"unsupported-env","format":"dotenv","targetUpdateMode":"create","restartRequirement":"none",
             "projection":{"op":"object","members":{
               "TAGS":{"op":"copy","reference":{"scope":"root","path":"/tags"}},
               "ENABLED":{"op":"copy","reference":{"scope":"root","path":"/enabled"}}}}}
            """);
        await Assert.That(() => DefinitionFixture.Parse(unsupported.ToJsonString())).Throws<DefinitionException>();
    }

    [Test]
    public async Task InactiveAndConflictingFieldsRejectTheWholeImport()
    {
        Definition definition = Definition();
        DefinitionImportResult inactive = DefinitionImport.Assess(definition.Preparation, "config",
            """{"name":"private-import-marker","enabled":false}"""u8.ToArray(), Empty());
        await Assert.That(inactive.Succeeded).IsFalse();

        var existing = new AnswerSnapshot(4, new Dictionary<string, JsonElement>
        {
            ["service.name"] = JsonSerializer.SerializeToElement("different")
        });
        DefinitionImportResult conflict = DefinitionImport.Assess(definition.Preparation, "config",
            """{"name":"private-import-marker","enabled":true}"""u8.ToArray(), existing);
        await Assert.That(conflict.Succeeded).IsFalse();
        await Assert.That(conflict.Answers).IsNull();
        await Assert.That(conflict.Diagnostic!.FieldId).IsEqualTo("service.name");
        await Assert.That(conflict.ToString()).DoesNotContain("private-import-marker");
        DefinitionImportResult unknown = DefinitionImport.Assess(definition.Preparation, "config",
            """{"private-import-marker":"private-import-marker"}"""u8.ToArray(), Empty());
        await Assert.That(unknown.Diagnostic).IsNull();
        var unknownCurrent = new AnswerSnapshot(4, new Dictionary<string, JsonElement>
        {
            ["private-import-marker"] = JsonSerializer.SerializeToElement("private-import-marker")
        });
        DefinitionImportResult global = DefinitionImport.Assess(definition.Preparation, "config",
            """{"enabled":true}"""u8.ToArray(), unknownCurrent);
        await Assert.That(global.Succeeded).IsFalse();
        await Assert.That(global.Diagnostic?.FieldId).IsNull();
        await Assert.That(global.Diagnostic).IsNull();
    }

    private static AnswerSnapshot Empty() => new(0, new Dictionary<string, JsonElement>());

    private static Definition Definition() => DefinitionFixture.Parse(Source);

    private const string Source = """
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"2b51dfa0-024c-4d9b-a5ae-e38da01ec862","revision":1},
         "project":{"id":"example.service","name":"Example","publisher":"example"},
         "applicationVersions":["1"],"entryPoints":["setup"],
         "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
          "properties":{
           "enabled":{"type":"boolean","title":"Enabled","x-configurator":{"sensitivity":"public"}},
           "count":{"type":"integer","title":"Count","x-configurator":{"sensitivity":"public"}},
           "rate":{"type":"number","title":"Rate","x-configurator":{"sensitivity":"public"}},
           "tags":{"type":"array","items":{"type":"string"},"title":"Tags","x-configurator":{"sensitivity":"public"}},
           "service.name":{"type":"string","title":"Name","x-configurator":{"sensitivity":"secret",
             "applicableWhen":{"op":"equals","reference":{"scope":"root","path":"/enabled"},"value":true}}}}},
         "outputs":{
          "config.json":{"id":"config","format":"json","targetUpdateMode":"create","restartRequirement":"none",
           "projection":{"op":"object","members":{"name":{"op":"copy","reference":{"scope":"root","path":"/service.name"}},"enabled":{"op":"copy","reference":{"scope":"root","path":"/enabled"}}}}},
          "config.yaml":{"id":"yaml","format":"yaml","targetUpdateMode":"create","restartRequirement":"none",
           "projection":{"op":"object","members":{"name":{"op":"copy","reference":{"scope":"root","path":"/service.name"}},"enabled":{"op":"copy","reference":{"scope":"root","path":"/enabled"}}}}},
          "config.env":{"id":"environment","format":"dotenv","targetUpdateMode":"create","restartRequirement":"none",
           "bindings":{"NAME":{"scope":"root","path":"/service.name"},"ENABLED":{"scope":"root","path":"/enabled"},"COUNT":{"scope":"root","path":"/count"},"RATE":{"scope":"root","path":"/rate"}}},
          "transformed.json":{"id":"transformed","format":"json","targetUpdateMode":"create","restartRequirement":"none",
           "projection":{"op":"object","members":{"name":{"op":"literal","value":"fixed"},"enabled":{"op":"copy","reference":{"scope":"root","path":"/enabled"}}}}},
          "conditional.json":{"id":"conditional","format":"json","targetUpdateMode":"create","restartRequirement":"none",
           "projection":{"op":"object","members":{"name":{"op":"copy","reference":{"scope":"root","path":"/service.name"},"when":{"op":"exists","reference":{"scope":"root","path":"/enabled"}}},"enabled":{"op":"copy","reference":{"scope":"root","path":"/enabled"}}}}},
          "repeated.json":{"id":"repeated","format":"json","targetUpdateMode":"create","restartRequirement":"none",
           "projection":{"op":"object","members":{"name":{"op":"copy","reference":{"scope":"root","path":"/enabled"}},"enabled":{"op":"copy","reference":{"scope":"root","path":"/enabled"}}}}}}}
        """;
}
