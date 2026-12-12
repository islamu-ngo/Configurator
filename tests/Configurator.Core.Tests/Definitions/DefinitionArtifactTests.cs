using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Core.Tests.Definitions;

internal sealed class DefinitionArtifactTests
{

    [Test]
    public async Task CompoundBindingsAreAdmittedAndRetainBothModesThroughCanonicalRead()
    {
        Definition baseline = DefinitionFixture.Parse(CompoundSource().ToJsonString());
        await Assert.That(baseline.Preparation.Artifacts.Single().Projection.GetProperty("op").GetString()).IsEqualTo("object");

        Definition authored = CompoundDefinition("compose");
        Definition canonical = DefinitionCodec.ParseJson(authored.CanonicalBytes);
        JsonElement members = canonical.Preparation.Artifacts.Single().Projection.GetProperty("members");
        await Assert.That(members.GetProperty("LIST").GetProperty("encoding").GetString()).IsEqualTo("json");
        JsonElement ports = members.GetProperty("PORTS");
        await Assert.That(ports.GetProperty("op").GetString()).IsEqualTo("copy");
        await Assert.That(ports.GetProperty("reference").GetProperty("path").GetString()).IsEqualTo("/ports");
        await Assert.That(ports.GetProperty("encoding").GetString()).IsEqualTo("delimiter");
        await Assert.That(ports.GetProperty("separator").GetString()).IsEqualTo("|");
        await Assert.That(members.GetProperty("PLAIN").TryGetProperty("encoding", out _)).IsFalse();
        await Assert.That(canonical.Preparation.RequiredCapabilities.Contains("projection.dotenv-compound", StringComparer.Ordinal)).IsTrue();
        JsonNode missingCapability = JsonNode.Parse(canonical.CanonicalBytes.Span)!;
        JsonArray capabilities = missingCapability["requiredCapabilities"]!.AsArray();
        capabilities.Remove(capabilities.Single(item => item!.GetValue<string>() == "projection.dotenv-compound"));
        await Assert.That(() => DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(missingCapability.ToJsonString())))
            .Throws<DefinitionException>();
    }

    [Test]
    [Arguments("json-member")]
    [Arguments("dotenv-root")]
    [Arguments("nested-object")]
    [Arguments("list-item")]
    [Arguments("repeat-item")]
    public async Task CompoundCopyEncodingIsRestrictedToDirectDotenvMembers(string placement)
    {
        Definition definition = placement == "json-member"
            ? DefinitionFixture.Parse(CompoundSource().ToJsonString())
            : CompoundDefinition("compose");
        JsonNode runtime = JsonNode.Parse(definition.CanonicalBytes.Span)!;
        JsonNode artifact = runtime["artifacts"]![0]!;
        JsonNode copy = JsonNode.Parse("""
            {"op":"copy","reference":{"scope":"root","path":"/ports"},"encoding":"delimiter","separator":"|"}
            """)!;
        if (placement == "dotenv-root")
            artifact["projection"] = copy;
        else
            artifact["projection"]!["members"]!["PORTS"] = placement switch
            {
                "json-member" => copy,
                "nested-object" => new JsonObject { ["op"] = "object", ["members"] = new JsonObject { ["INNER"] = copy } },
                "list-item" => new JsonObject { ["op"] = "list", ["items"] = new JsonArray(copy) },
                "repeat-item" => new JsonObject
                {
                    ["op"] = "repeat",
                    ["reference"] = new JsonObject { ["scope"] = "root", ["path"] = "/ports" },
                    ["item"] = copy
                },
                _ => throw new ArgumentOutOfRangeException(nameof(placement))
            };

        DefinitionException? error = null;
        try { _ = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(runtime.ToJsonString())); }
        catch (DefinitionException exception) { error = exception; }
        await Assert.That(error?.Code).IsEqualTo("member-unsupported");
    }

    [Test]
    public async Task NativeCompoundBindingsAndProtectedDerivationShareOneArtifact()
    {
        JsonNode source = CompoundDotenvSource("docker-run");
        source["configuration"]!["properties"]!["gate"] = JsonNode.Parse(
            """{"type":"string","x-configurator":{"sensitivity":"secret"}}""");
        JsonNode bindings = source["outputs"]!["service.env"]!["bindings"]!;
        bindings["CALCULATED"] = JsonNode.Parse("""
            {"derive":{"op":"literal","value":"sample"},
             "when":{"op":"exists","reference":{"scope":"root","path":"/gate"}}}
            """);
        bindings["OPTIONAL"]!["when"] = JsonNode.Parse("""
            {"op":"exists","reference":{"scope":"root","path":"/gate"}}
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        foreach (bool supplied in new[] { false, true })
        {
            AnswerSnapshot answers = DefinitionFixture.Answers(supplied
                ? """{"list":[],"map":{},"plain":"plain","ports":[7],"gate":"sample"}"""
                : """{"list":[],"map":{},"plain":"plain","ports":[7]}""");
            DefinitionEditableProjection scope = DefinitionImport.CaptureEditableScope(definition.Preparation, "config", answers);
            await Assert.That(scope.TryConvertValue(key: "PORTS", text: "7|8", out JsonElement ports)).IsTrue();
            await Assert.That(ports[1].GetInt32()).IsEqualTo(8);
            await Assert.That(scope.TryConvertValue(key: "CALCULATED", text: "sample", out _)).IsFalse();
            await Assert.That(scope.Coverage.Single(item => item.Key == "CALCULATED").Kind)
                .IsEqualTo(DefinitionEditableCoverageKind.ReadOnly);
            await Assert.That(scope.Coverage.Single(item => item.Key == "OPTIONAL").Kind)
                .IsEqualTo(DefinitionEditableCoverageKind.Protected);
            await Assert.That(DefinitionImport.CanImport(definition.Preparation, "config")).IsFalse();
            DefinitionArtifactResult result = DefinitionArtifactComposer.Compose(definition.Preparation, "config", answers);
            using DefinitionArtifact? artifact = result.Artifact;
            if (!supplied)
            {
                await Assert.That(artifact).IsNull();
                await Assert.That(result.Diagnostics.Single().Code).IsEqualTo("expression-unavailable");
                continue;
            }
            await Assert.That(artifact is not null).IsTrue();
            await Assert.That(Encoding.UTF8.GetString(artifact!.Bytes.Span))
                .IsEqualTo("CALCULATED=sample\nLIST=[]\nMAP={}\nPLAIN=plain\nPORTS=7\n");
        }
    }

    [Test]
    public async Task CompoundAdmissionRejectsInvalidDelimiterDeclarations()
    {
        foreach (string declaration in new[]
        {
            """{"from":"/ports","encoding":"delimiter"}""",
            """{"from":"/ports","encoding":"delimiter","separator":""}""",
            """{"from":"/ports","encoding":"delimiter","separator":"\n"}""",
            """{"from":"/ports","encoding":"delimiter","separator":"12345678901234567"}""",
            """{"from":"/map","encoding":"delimiter","separator":"|"}""",
            """{"from":"/ports","encoding":"json","separator":"|"}""",
            """{"from":"/ports","encoding":"unknown"}""",
            "\"/ports\""
        })
        {
            JsonNode source = CompoundDotenvSource("compose");
            source["outputs"]!["service.env"]!["bindings"]!["PORTS"] = JsonNode.Parse(declaration);
            await Assert.That(() => DefinitionFixture.Parse(source.ToJsonString())).Throws<DefinitionException>();
        }
    }

    internal static Definition CompoundDefinition(string dialect, bool protectedLeaf = false)
    {
        JsonNode source = CompoundDotenvSource(dialect);
        if (protectedLeaf)
            source["configuration"]!["properties"]!["map"]!["properties"]!["nest"]!["additionalProperties"]!
                ["x-configurator"]!["sensitivity"] = "sensitive";
        return DefinitionFixture.Parse(source.ToJsonString());
    }

    private static JsonNode CompoundDotenvSource(string dialect)
    {
        JsonNode source = CompoundSource();
        JsonNode outputs = JsonNode.Parse("""
            {"service.env":{"id":"config","format":"dotenv","bindings":{
              "LIST":{"from":"/list","encoding":"json"},
              "MAP":{"from":"/map","encoding":"json"},
              "OPTIONAL":{"from":"/optional","encoding":"json"},
              "LABELS":{"from":"/labels","encoding":"delimiter","separator":"$"},
              "PORTS":{"from":"/ports","encoding":"delimiter","separator":"|"},
              "OVERLAP":{"from":"/overlap","encoding":"delimiter","separator":"aa"},
              "PLAIN":"/plain"
            }}}
            """)!;
        outputs["service.env"]!["environmentDialect"] = dialect;
        source["outputs"] = outputs;
        return source;
    }

    private static JsonNode CompoundSource()
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"] = JsonNode.Parse("""
            {
              "type":"object","additionalProperties":false,
              "required":["list","map","plain"],"x-configurator":{"sensitivity":"public"},
              "properties":{
                "list":{"type":"array","maxItems":4,"items":{"type":"string","maxLength":9000,"x-configurator":{"sensitivity":"public"}},"x-configurator":{"sensitivity":"public"}},
                "map":{"type":"object","additionalProperties":false,"properties":{
                  "nest":{"type":"object","maxProperties":4,"additionalProperties":{"type":"integer","x-configurator":{"sensitivity":"public"}},
                          "x-configurator":{"sensitivity":"public"}}
                },"x-configurator":{"sensitivity":"public"}},
                "optional":{"type":"array","maxItems":2,"items":{"type":"integer","x-configurator":{"sensitivity":"public"}},"x-configurator":{"sensitivity":"public"}},
                "labels":{"type":"array","maxItems":4,"items":{"type":"string","x-configurator":{"sensitivity":"public"}},"x-configurator":{"sensitivity":"public"}},
                "ports":{"type":"array","maxItems":4,"items":{"type":"integer","x-configurator":{"sensitivity":"public"}},"x-configurator":{"sensitivity":"public"}},
                "overlap":{"type":"array","maxItems":4,"items":{"type":"string","x-configurator":{"sensitivity":"public"}},"x-configurator":{"sensitivity":"public"}},
                "plain":{"type":"string","x-configurator":{"sensitivity":"public"}}
              }
            }
            """);
        source["outputs"]!["service.json"]!["projection"]!["members"] = JsonNode.Parse("""
            {"LIST":{"op":"copy","reference":{"scope":"root","path":"/list"}},
             "MAP":{"op":"copy","reference":{"scope":"root","path":"/map"}},
             "PLAIN":{"op":"copy","reference":{"scope":"root","path":"/plain"}}}
            """);
        return source;
    }
    [Test]
    public async Task DeclaredCompoundDotenvWritesLiteralDestinationBytes()
    {
        AnswerSnapshot answers = DefinitionFixture.Answers("""
            {"labels":["north","south"],"list":["$HOME",""],"map":{"nest":{"z":2,"a":1}},
             "overlap":["left","right"],"plain":"[]","ports":[7,-2]}
            """);

        foreach ((string dialect, byte[] expected) in new[]
        {
            ("docker-run", "LABELS=north$south\nLIST=[\"$HOME\",\"\"]\nMAP={\"nest\":{\"a\":1,\"z\":2}}\nOVERLAP=leftaaright\nPLAIN=[]\nPORTS=7|-2\n"u8.ToArray()),
            ("compose", "LABELS=\"north$$south\"\nLIST=\"[\\\"$$HOME\\\",\\\"\\\"]\"\nMAP=\"{\\\"nest\\\":{\\\"a\\\":1,\\\"z\\\":2}}\"\nOVERLAP=\"leftaaright\"\nPLAIN=\"[]\"\nPORTS=\"7|-2\"\n"u8.ToArray())
        })
        {
            Definition definition = CompoundDefinition(dialect);
            DefinitionArtifactResult result = DefinitionArtifactComposer.Compose(definition.Preparation, "config", answers);
            using DefinitionArtifact? artifact = result.Artifact;
            await Assert.That(result.Succeeded).IsTrue();
            await Assert.That(artifact!.Bytes.ToArray().SequenceEqual(expected)).IsTrue();
        }
    }

    [Test]
    public async Task DeclaredCompoundDotenvCannotPrepareInvalidOrMissingValues()
    {
        Definition definition = CompoundDefinition("docker-run");
        using DefinitionArtifact? valid = DefinitionArtifactComposer.Compose(definition.Preparation, "config",
            DefinitionFixture.Answers("""{"list":[],"map":{},"plain":""}""")).Artifact;
        await Assert.That(valid is not null).IsTrue();
        foreach (string json in new[]
        {
            """{"map":{},"plain":""}""",
            """{"list":["before\nafter"],"map":{},"plain":""}""",
            """{"list":[],"map":{},"plain":"","labels":["north$south"]}""",
            """{"list":[],"map":{},"plain":"","labels":[]}""",
            """{"list":[],"map":{},"plain":"","labels":[""]}""",
            """{"list":[],"map":{},"plain":"","labels":["north",""]}""",
            """{"list":[],"map":{},"plain":"","labels":["before\nafter"]}""",
            """{"list":[],"map":{},"plain":"","overlap":["xa","b"]}""",
            "{\"list\":[\"" + new string('x', 8189) + "\"],\"map\":{},\"plain\":\"\"}"
        })
        {
            DefinitionArtifactResult result = DefinitionArtifactComposer.Compose(definition.Preparation, "config",
                DefinitionFixture.Answers(json));
            using DefinitionArtifact? artifact = result.Artifact;
            await Assert.That(artifact).IsNull();
        }
    }

    [Test]
    public async Task ExportedSecretSchemasCloseEachProfileAndPreserveWorkCeilings()
    {
        foreach (string exported in new[] { DefinitionSchema.Generate(), DefinitionAuthoringSchema.Generate() })
        {
            JsonNode extension = JsonNode.Parse(exported)!["$defs"]!["node"]!["properties"]!["x-configurator"]!["properties"]!;
            await Assert.That(extension["credential"] is null).IsTrue();
            JsonNode[] profiles = extension["secret"]!["oneOf"]!.AsArray().Select(node => node!).ToArray();
            JsonNode Profile(string kind) => profiles.Single(node => node["properties"]!["kind"]!["enum"]![0]!.GetValue<string>() == kind);
            JsonNode password = Profile("password");
            await Assert.That(password["additionalProperties"]!.GetValue<bool>()).IsFalse();
            await Assert.That(password["properties"]!["generation"]!["properties"]!["length"]!["maximum"]!.GetValue<int>()).IsEqualTo(1024);
            await Assert.That(password["properties"]!["algorithm"] is null).IsTrue();
            await Assert.That(Profile("connection-string")["properties"]!["generation"] is null).IsTrue();
            JsonNode argon = profiles.Single(node => node["properties"]!["algorithm"]?["enum"]?[0]?.GetValue<string>() == "argon2id");
            JsonNode costs = argon["properties"]!["constraints"]!["properties"]!;
            await Assert.That(costs["memoryKiB"]!["minimum"]!.GetValue<int>()).IsEqualTo(19456);
            await Assert.That(costs["memoryKiB"]!["maximum"]!.GetValue<int>()).IsEqualTo(65536);
            await Assert.That(costs["iterations"]!["maximum"]!.GetValue<int>()).IsEqualTo(6);
            await Assert.That(argon["then"]!["properties"]!["acquisition"]!["enum"]![0]!.GetValue<string>()).IsEqualTo("local");
        }
    }

    [Test]
    public async Task ExportedPredicateSchemasShareTheRootAndItemReferenceContract()
    {
        foreach (string exported in new[] { DefinitionSchema.Generate(), DefinitionAuthoringSchema.Generate() })
        {
            using JsonDocument schema = JsonDocument.Parse(exported);
            JsonElement definitions = schema.RootElement.GetProperty("$defs");
            await Assert.That(definitions.GetProperty("reference").GetProperty("properties").GetProperty("scope")
                .GetProperty("enum").EnumerateArray().Select(scope => scope.GetString()).SequenceEqual(["root", "item"])).IsTrue();
            foreach (JsonElement predicate in definitions.GetProperty("predicate").GetProperty("oneOf").EnumerateArray())
                if (predicate.GetProperty("properties").TryGetProperty("reference", out JsonElement reference))
                    await Assert.That(reference.TryGetProperty("$ref", out JsonElement shared) &&
                        shared.GetString() == "#/$defs/reference").IsTrue();
        }
    }

    [Test]
    public async Task SerializerIncompatibleMarkdownRejectsBeforeAnswerCollection()
    {
        foreach (string projection in new[]
        {
            """{"op":"literal","value":42}""",
            """{"op":"list","items":[{"op":"literal","value":42}]}""",
            """{"op":"copy","reference":{"scope":"root","path":"/service.name"}}"""
        })
        {
            JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
            source["outputs"] = JsonNode.Parse("""
                {"notes.md":{"id":"notes","format":"markdown","projection":{"op":"omit"}}}
                """);
            source["outputs"]!["notes.md"]!["projection"] = JsonNode.Parse(projection);
            await Assert.That(() => DefinitionFixture.Parse(source.ToJsonString())).Throws<DefinitionException>();
        }
    }

    [Test]
    public async Task RepeatedItemConditionsUseTheSameTypedPredicateKernel()
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"]!["required"] = new JsonArray("rows");
        source["configuration"]!["properties"] = JsonNode.Parse("""
            {"rows":{"type":"array","items":{"type":"object","additionalProperties":false,
             "required":["enabled","name"],"properties":{
              "enabled":{"type":"boolean"},"name":{"type":"string"}}}}}
            """);
        source["outputs"] = JsonNode.Parse("""
            {"rows.json":{"id":"rows","format":"json","projection":{
             "op":"repeat","reference":{"scope":"root","path":"/rows"},
             "item":{"op":"copy","reference":{"scope":"item","path":"/name"},
              "when":{"op":"equals","reference":{"scope":"item","path":"/enabled"},"value":true}}}}}
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        DefinitionArtifactResult result = DefinitionArtifactComposer.Compose(definition.Preparation, "rows",
            DefinitionFixture.Answers("""{"rows":[{"enabled":true,"name":"one"},{"enabled":false,"name":"two"}]}"""));
        using DefinitionArtifact? artifact = result.Artifact;
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(artifact!.Bytes.Span)).IsEqualTo("""["one"]""");
    }

    [Test]
    public async Task NullableRepeatSourceRejectsBeforeAValidNullCanReachTheSerializer()
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"]!["required"] = new JsonArray("rows");
        source["configuration"]!["properties"] = JsonNode.Parse("""
            {"rows":{"type":["array","null"],"items":{"type":"string"}}}
            """);
        source["outputs"]!["service.json"]!["projection"] = JsonNode.Parse("""
            {"op":"repeat","reference":{"scope":"root","path":"/rows"},
             "item":{"op":"copy","reference":{"scope":"item","path":""}}}
            """);
        await Assert.That(() => DefinitionFixture.Parse(source.ToJsonString())).Throws<DefinitionException>();
    }

    [Test]
    public async Task CheckedNeutralSampleProducesIndependentNativeBytesAndReadiness()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(path1: root.FullName,
            path2: "examples", path3: "minimal-self-hosted", path4: "setup-definition.json"))) root = root.Parent;
        string sample = Path.Combine(path1: root?.FullName ?? throw new InvalidOperationException("Neutral sample missing."),
            path2: "examples", path3: "minimal-self-hosted");
        Definition definition = DefinitionCodec.ParseJson(await File.ReadAllBytesAsync(
            Path.Combine(path1: sample, path2: "setup-definition.json")).ConfigureAwait(continueOnCapturedContext: false));
        AnswerSnapshot answers = AnswerSnapshotCodec.ParseJson(await File.ReadAllBytesAsync(
            Path.Combine(path1: sample, path2: "answers", path3: "complete.json")).ConfigureAwait(continueOnCapturedContext: false));

        await Assert.That(DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"service.name":""}""")).IsReady).IsFalse();
        await Assert.That(DefinitionValidator.Validate(definition.Preparation, answers).IsReady).IsTrue();
        AnswerSnapshot publicOnly = DefinitionFixture.Answers(
            """{"service.mode":"extended","metrics.enabled":true}""");
        DefinitionValidationResult partial = DefinitionValidator.Validate(definition.Preparation, publicOnly);
        await Assert.That(partial.IsReady).IsFalse();
        await Assert.That(partial.Fields.Single(field => field.Id.ToString() == "service.credential").IsRequired).IsTrue();
        await Assert.That(partial.Fields.Single(field => field.Id.ToString() == "service.credential").IsProvided).IsFalse();
        foreach ((string artifactId, string expectedFile) in new[]
        {
            ("environment", "environment.env"),
            ("configuration", "service.json"),
            ("configuration-yaml", "service.yaml")
        })
        {
            DefinitionArtifactResult result = DefinitionArtifactComposer.Compose(definition.Preparation, artifactId, answers);
            await Assert.That(result.Succeeded).IsTrue();
            byte[] expected = await File.ReadAllBytesAsync(Path.Combine(path1: sample, path2: "expected", path3: expectedFile)).ConfigureAwait(continueOnCapturedContext: false);
            await Assert.That(result.Artifact!.Bytes.Span.SequenceEqual(expected)).IsTrue();
            await Assert.That(result.Artifact.Digest).IsEqualTo(Configurator.Core.ArtifactDigest.Compute(result.Artifact.Bytes.Span));
            await Assert.That(result.Artifact.Sensitivity).IsEqualTo(ArtifactSensitivity.Restricted);
        }
    }

    [Test]
    public async Task NeutralProjectionProducesPinnedJsonBytesAndInputRevision()
    {
        Definition definition = DefinitionFixture.Parse();
        DefinitionArtifactResult result = DefinitionArtifactComposer.Compose(definition.Preparation, "config", DefinitionFixture.Answers());
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(result.Artifact!.Bytes.Span)).IsEqualTo("""{"name":"sample"}""");
        await Assert.That(result.Artifact.InputRevision).IsEqualTo(7L);
        await Assert.That(result.Artifact.Digest).IsEqualTo(Configurator.Core.ArtifactDigest.Compute(result.Artifact.Bytes.Span));
        await Assert.That(result.Artifact.Sensitivity).IsEqualTo(ArtifactSensitivity.Restricted);
    }

    [Test]
    public async Task MissingRequiredFieldsRemainVisibleAndCannotRender()
    {
        Definition definition = DefinitionFixture.Parse();
        DefinitionValidationResult validation = DefinitionValidator.Validate(definition.Preparation, DefinitionFixture.Answers("{}"));
        await Assert.That(validation.IsReady).IsFalse();
        await Assert.That(validation.Fields.Single().HasError).IsTrue();
        await Assert.That(DefinitionArtifactComposer.Compose(definition.Preparation, "config", DefinitionFixture.Answers("{}")).Artifact)
            .IsNull();
    }

    [Test]
    public async Task NativeFormatsPreserveValueTypingAndCannotInjectSyntax()
    {
        foreach ((string format, string expected) in new[]
        {
            ("json", """{"NAME":"line # text"}"""),
            ("yaml", "\"NAME\": \"line # text\"\n"),
            ("dotenv", "NAME=line # text\n")
        })
        {
            Definition definition = DefinitionFixture.Parse(DefinitionFixture.Json
                .Replace(oldValue: "\"format\":\"json\"", newValue: $"\"format\":\"{format}\"", StringComparison.Ordinal)
                .Replace(oldValue: "\"name\":{\"op\"", newValue: "\"NAME\":{\"op\"", StringComparison.Ordinal));
            DefinitionArtifactResult result = DefinitionArtifactComposer.Compose(definition.Preparation, "config",
                DefinitionFixture.Answers("""{"service.name":"line # text"}"""));
            await Assert.That(result.Succeeded).IsTrue();
            await Assert.That(Encoding.UTF8.GetString(result.Artifact!.Bytes.Span)).IsEqualTo(expected);
        }
    }
}
