namespace Configurator.Core.Tests.Definitions;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

internal sealed class DefinitionExpressionTests
{
    private static JsonObject Source() => JsonNode.Parse("""
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"7ffc4ce1-ce94-4cec-9aa3-f6239233ec32","revision":1},
         "project":{"id":"fixture","name":"Fixture"},"applicationVersions":["1"],
         "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
           "properties":{"gate":{"type":"string","x-configurator":{"sensitivity":"public"}},
             "label":{"type":"string","x-configurator":{"sensitivity":"public"}},
             "target":{"type":"string","x-configurator":{"sensitivity":"public","suggestedFrom":{"pointer":"/label",
               "when":{"op":"exists","reference":{"scope":"root","path":"/gate"}}}}}}},
         "outputs":{"card.json":{"id":"card","format":"json","projection":{"op":"copy","reference":{"scope":"root","path":"/label"}}}}}
        """)!.AsObject();
    private static JsonObject Meta(JsonObject doc, string key) =>
        doc["configuration"]!["properties"]![key]!["x-configurator"]!.AsObject();
    private static Definition Compile(JsonObject source) => DefinitionAuthoringCompiler.Compile(
        DefinitionAuthoringCodec.ParseJson(JsonSerializer.SerializeToUtf8Bytes(source)));

    [Test]
    public async Task PublicExpressionWritesOnlyTheExpectedRestrictedOutput()
    {
        JsonObject source = Source();
        var answers = new AnswerSnapshot(1, new Dictionary<string, JsonElement> { ["label"] = JsonSerializer.SerializeToElement("sample") });
        using var direct = DefinitionArtifactComposer.Compose(Compile(source).Preparation, "card", answers).Artifact;
        await Assert.That(direct is not null && direct.Bytes.Span.SequenceEqual("\"sample\""u8)).IsTrue();
        source["outputs"]!["card.json"]!["projection"] = JsonNode.Parse("""
            {"op":"derive","expression":{"op":"concat","operands":[{"op":"literal","value":"copy-"},
              {"op":"upper","operands":[{"op":"ref","reference":{"scope":"root","path":"/label"}}]}]}}
            """);
        Definition? definition = null;
        try { definition = Compile(source); }
        catch (DefinitionException ex) when (ex.Code == "projection-operation") { }
        await Assert.That(definition is not null).IsTrue();
        using var artifact = DefinitionArtifactComposer.Compose(definition!.Preparation, "card", answers).Artifact;
        await Assert.That(artifact is not null && artifact.Bytes.Span.SequenceEqual("\"copy-SAMPLE\""u8)).IsTrue();
        await Assert.That(answers.Values.Count).IsEqualTo(1);
    }

    [Test]
    public async Task AuthoredLowercaseProducesInvariantUnicodeOutput()
    {
        JsonObject source = Source();
        source["outputs"]!["card.json"]!["projection"] = JsonNode.Parse("""
            {"op":"derive","expression":{"op":"lower","operands":[
              {"op":"ref","reference":{"scope":"root","path":"/label"}}]}}
            """);
        Definition definition = Compile(source);
        var answers = new AnswerSnapshot(0, new Dictionary<string, JsonElement>
        {
            ["label"] = JsonSerializer.SerializeToElement("I É \U00010400")
        });

        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        DefinitionArtifactResult result;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            result = DefinitionArtifactComposer.Compose(definition.Preparation, "card", answers);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }

        using var artifact = result.Artifact;
        await Assert.That(result.Succeeded).IsTrue();
        using JsonDocument output = JsonDocument.Parse(artifact!.Bytes);
        await Assert.That(output.RootElement.GetString()).IsEqualTo("i é \U00010428");
    }

    [Test]
    public async Task EnclosingSecretGuardRefusesUndecidedDraftWithoutCompletions()
    {
        JsonObject source = Source();
        Meta(source, "target").Remove("suggestedFrom");
        Meta(source, "gate")["sensitivity"] = "secret";
        source["outputs"]!["card.json"]!["projection"] = JsonNode.Parse("""
            {"op":"object","when":{"op":"exists","reference":{"scope":"root","path":"/gate"}},
             "members":{"name":{"op":"derive","expression":{"op":"literal","value":"sample"}}}}
            """);
        var def = Compile(source);
        using var draft = DefinitionDraftArtifactComposer.Compose(def.Preparation, "card", new AnswerSnapshot(0, new Dictionary<string, JsonElement>()));
        await Assert.That(draft.Artifact is null && draft.Completions.Count == 0).IsTrue();
        await Assert.That(draft.Diagnostics.Single().Code).IsEqualTo("draft-dependency-unresolved");
    }

    [Test]
    [Arguments(4096, true)]
    [Arguments(4097, false)]
    public async Task CandidateByteLimitCountsUtf8NotCharacters(int length, bool fits)
    {
        JsonObject source = Source();
        source["outputs"]!["card.json"]!["projection"] = JsonNode.Parse("""
            {"op":"derive","expression":{"op":"ref","reference":{"scope":"root","path":"/label"}}}
            """);
        var def = Compile(source);
        var result = DefinitionArtifactComposer.Compose(def.Preparation, "card", new AnswerSnapshot(0,
            new Dictionary<string, JsonElement> { ["label"] = JsonSerializer.SerializeToElement(new string('é', length)) }));
        using var artifact = result.Artifact;
        await Assert.That(artifact is not null).IsEqualTo(fits);
        if (!fits) await Assert.That(result.Diagnostics.Single().Code).IsEqualTo("expression-limit");
    }

    [Test]
    public async Task RepeatedCardinalityCannotBecomeAnUnclassifiedExpressionDependency()
    {
        var source = Source();
        source["configuration"]!["properties"]!["rows"] = JsonNode.Parse("""
            {"type":"array","items":{"type":"string"},"x-configurator":{"sensitivity":"secret"}}
            """);
        var repeat = JsonNode.Parse("""
            {"op":"repeat","reference":{"scope":"root","path":"/rows"},"item":{"op":"literal","value":"row"}}
            """)!.AsObject();
        source["outputs"]!["card.json"]!["projection"] = repeat;
        await Assert.That(Compile(source).Preparation.Artifacts.Count).IsEqualTo(1);
        repeat["item"] = JsonNode.Parse("""{"op":"derive","expression":{"op":"literal","value":"row"}}""");
        string? refusal = null;
        try { _ = Compile(source); } catch (DefinitionException ex) { refusal = ex.Code; }
        await Assert.That(refusal).IsEqualTo("expression-reference");
    }

    [Test]
    public async Task MixedEnvironmentScopeEditsOnlyIndependentDirectCopy()
    {
        JsonObject source = Source();
        Meta(source, "gate")["sensitivity"] = "secret";
        Meta(source, "target").Remove("suggestedFrom");
        var outputs = source["outputs"]!.AsObject();
        outputs.Clear();
        outputs["settings.env"] = JsonNode.Parse("""
            {"id":"card","format":"dotenv","environmentDialect":"docker-run","projection":{"op":"object","members":{
              "PLAIN":{"op":"copy","reference":{"scope":"root","path":"/label"}},
              "CALCULATED":{"op":"derive","expression":{"op":"literal","value":"sample"},
                "when":{"op":"exists","reference":{"scope":"root","path":"/gate"}}}}}}
            """);
        var def = Compile(source);
        foreach (bool supplied in new[] { false, true })
        {
            var values = new Dictionary<string, JsonElement>();
            if (supplied) values.Add("gate", JsonSerializer.SerializeToElement("sample"));
            var scope = DefinitionImport.CaptureEditableScope(def.Preparation, "card", new AnswerSnapshot(0, values));
            await Assert.That(scope.Mappings.Single().Key).IsEqualTo("PLAIN");
            await Assert.That(scope.TryConvertValue(key: "PLAIN", text: "edit", out _)).IsTrue();
            await Assert.That(scope.TryConvertValue(key: "CALCULATED", text: "edit", out _)).IsFalse();
            await Assert.That(scope.Coverage.Single(x => x.Key == "CALCULATED").Kind).IsEqualTo(DefinitionEditableCoverageKind.ReadOnly);
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TagDependenciesIncludeGuardsButOnlyOperandsFeedOutput(bool guarded)
    {
        JsonObject source = Source();
        var fields = source["configuration"]!["properties"]!.AsObject();
        fields["other"] = fields["label"]!.DeepClone();
        fields["unused"] = fields["label"]!.DeepClone();
        Meta(source, "target")["tags"] = new JsonArray("review");
        JsonObject link = Meta(source, "target")["suggestedFrom"]!.AsObject();
        link.Remove("pointer");
        link["expression"] = JsonNode.Parse("""
            {"op":"concat","operands":[{"op":"ref","reference":{"scope":"root","path":"/label"}},
              {"op":"lower","operands":[{"op":"ref","reference":{"scope":"root","path":"/other"}}]}]}
            """);
        var projection = new JsonObject
        {
            ["op"] = "object",
            ["members"] = new JsonObject
            {
                ["result"] = new JsonObject { ["op"] = "derive", ["expression"] = link["expression"]!.DeepClone() }
            }
        };
        if (guarded) projection["when"] = link["when"]!.DeepClone();
        source["outputs"]!["card.json"]!["projection"] = projection;
        Definition definition = Compile(source);
        var schema = JsonNode.Parse(DefinitionAnswerSchemaGenerator.Generate(definition, "review"))!;
        var keys = schema["properties"]!["values"]!["properties"]!.AsObject().Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        await Assert.That(keys.SetEquals(["target", "label", "other", "gate"])).IsTrue();
        foreach (string input in new[] { "/label", "/other" })
        {
            var binding = definition.Preparation.OutputReach.GetBindings(DefinitionPath.Parse(input));
            await Assert.That(binding.Reach).IsEqualTo(guarded ? DefinitionOutputReach.Conditional : DefinitionOutputReach.Always);
            await Assert.That(binding.ArtifactIds.Single()).IsEqualTo("card");
            await Assert.That(binding.BindingKeys.Single()).IsEqualTo("result");
        }
        var guard = definition.Preparation.OutputReach.GetBindings(DefinitionPath.Parse("/gate"));
        await Assert.That(guard.Reach == DefinitionOutputReach.Never && guard.ArtifactIds.Count == 0 && guard.BindingKeys.Count == 0).IsTrue();
    }
}
