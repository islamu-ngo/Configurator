using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Core.Tests.Definitions;

internal sealed partial class DefinitionProfileConformanceTests
{
    [Test]
    public async Task ItemApplicabilityUsesOnlyItsRowAndInvalidControllersRemainUnknown()
    {
        Definition definition = WithValueSchema("""
            {"type":"array","items":{"type":"object","additionalProperties":false,
             "properties":{
              "kind":{"type":["string","null"],"enum":["local","remote",null]},
              "endpoint":{"type":"string","x-configurator":{"applicableWhen":{
                "op":"equals","reference":{"scope":"item","path":"/kind"},"value":"remote"}}}},
             "required":["endpoint"]}}
            """);
        DefinitionValidationResult valid = DefinitionValidator.Validate(definition.Preparation, DefinitionFixture.Answers("""
            {"value":[{"kind":"local","endpoint":12},{"kind":"remote","endpoint":"offline"}]}
            """));
        await Assert.That(valid.IsReady).IsTrue();
        await Assert.That(valid.TryGetEffectiveValue(DefinitionPath.Parse("/value/0/endpoint"), out _)).IsFalse();
        DefinitionValidationResult missing = DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"value":[{"kind":"local"},{"kind":"remote"}]}"""));
        await Assert.That(missing.Diagnostics.Any(diagnostic => diagnostic.Code == "value-required" &&
            diagnostic.RelativePath.SequenceEqual(["1", "endpoint"]))).IsTrue();
        DefinitionValidationResult invalid = DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"value":[{"kind":42}]}"""));
        await Assert.That(invalid.IsReady).IsFalse();
        await Assert.That(invalid.Diagnostics.Any(diagnostic => diagnostic.RelativePath.Contains("endpoint"))).IsFalse();
    }

    [Test]
    public async Task RowRelationshipsAllowMutualRequirementsAndConditionalElse()
    {
        Definition definition = WithValueSchema("""
            {"type":"array","items":{"type":"object","additionalProperties":false,
             "properties":{"kind":{"type":"string"},"username":{"type":"string"},"password":{"type":"string"}},
             "dependentRequired":{"username":["password"],"password":["username"]},
             "if":{"properties":{"kind":{"const":"remote"}},"required":["kind"]},
             "then":{"required":["username"]},"else":{"required":["kind"]}}}
            """);
        foreach (string rows in new[] { """[{"kind":"local"}]""",
            """[{"kind":"remote","username":"synthetic-user","password":"synthetic-secret"}]""" })
            await Assert.That(DefinitionValidator.Validate(definition.Preparation,
                DefinitionFixture.Answers("{\"value\":" + rows + "}")).IsReady).IsTrue();
        DefinitionValidationResult result = DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"value":[{"kind":"local","username":"synthetic-user"}]}"""));
        await Assert.That(result.IsReady).IsFalse();
        await Assert.That(result.Diagnostics.Any(diagnostic => diagnostic.Code == "value-required" &&
            diagnostic.RelativePath.SequenceEqual(["0", "password"]))).IsTrue();
    }

    [Test]
    public async Task RowApplicabilityCyclesRejectWithoutEchoingNames()
    {
        await Assert.That(() => WithValueSchema("""
            {"type":"array","items":{"type":"object","additionalProperties":false,"properties":{
             "first":{"type":"string","x-configurator":{"applicableWhen":{
              "op":"exists","reference":{"scope":"item","path":"/second"}}}},
             "second":{"type":"string","x-configurator":{"applicableWhen":{
              "op":"exists","reference":{"scope":"item","path":"/first"}}}}}}}
            """)).Throws<DefinitionException>();
    }

    [Test]
    public async Task CorrectionsDistinguishPrivateMapEntriesRowsAndNumericDeclaredNames()
    {
        Definition definition = WithValueSchema("""
            {"type":"object","additionalProperties":{"type":"array","items":{
             "type":"object","additionalProperties":false,"properties":{"0":{"type":"integer"}}}}}
            """);
        AnswerSnapshot answers = DefinitionFixture.Answers("""
            {"value":{"synthetic-private-key":[{"0":"synthetic-private-answer"}]}}
            """);
        DefinitionDiagnostic diagnostic = DefinitionValidator.Validate(definition.Preparation, answers).Diagnostics.Single();
        await Assert.That(diagnostic.Location is not null).IsTrue();
        await Assert.That(diagnostic.Location!.InputRevision).IsEqualTo(answers.InputRevision);
        await Assert.That(diagnostic.Location.Segments.Select(segment => segment.Kind).SequenceEqual([
            DefinitionLocationSegmentKind.MapEntry, DefinitionLocationSegmentKind.ArrayRow,
            DefinitionLocationSegmentKind.Property])).IsTrue();
        await Assert.That(diagnostic.Location.Segments[2].PropertyName).IsEqualTo("0");
        await Assert.That(JsonSerializer.Serialize(diagnostic)).DoesNotContain("synthetic-private");
    }

    [Test]
    public async Task MissingAndNullItemControllersHaveDifferentPresenceAndDeferredControllersAreUnknown()
    {
        Definition definition = WithValueSchema("""
            {"type":"array","items":{"type":"object","additionalProperties":false,"properties":{
             "controller":{"type":["string","null"],"x-configurator":{"sensitivity":"secret"}},
             "dependent":{"type":"string","x-configurator":{"applicableWhen":{
              "op":"exists","reference":{"scope":"item","path":"/controller"}}}}},"required":["dependent"]}}
            """);
        await Assert.That(DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"value":[{}]}""")).IsReady).IsTrue();
        DefinitionValidationResult explicitNull = DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"value":[{"controller":null}]}"""));
        await Assert.That(explicitNull.Diagnostics.Any(diagnostic => diagnostic.RelativePath.SequenceEqual(["0", "dependent"])))
            .IsTrue();
        DefinitionValidationResult draft = DefinitionValidator.ValidateDraft(definition.Preparation,
            DefinitionFixture.Answers("""{"value":[{}]}"""));
        await Assert.That(draft.Diagnostics.Count).IsEqualTo(0);
        await Assert.That(draft.Nodes.Any(node => node.RelativePath.SequenceEqual(["0", "dependent"]) && node.IsActive)).IsFalse();
    }

    [Test]
    public async Task DefiniteMissingWorkInOneRowSurvivesInvalidControlInAnother()
    {
        Definition definition = WithValueSchema("""
            {"type":"array","items":{"type":"object","additionalProperties":false,"required":["dependent"],
             "properties":{"controller":{"type":"boolean"},"dependent":{"type":"string",
             "x-configurator":{"applicableWhen":{"op":"equals",
             "reference":{"scope":"item","path":"/controller"},"value":true}}}}}}
            """);
        DefinitionValidationResult result = DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"value":[{"controller":true},{"controller":"synthetic-invalid"}]}"""));
        await Assert.That(result.Diagnostics.Any(diagnostic => diagnostic.Code == "value-required" &&
            diagnostic.RelativePath.SequenceEqual(["0", "dependent"]))).IsTrue();
        await Assert.That(result.Diagnostics.Any(diagnostic => diagnostic.RelativePath.SequenceEqual(["1", "dependent"]))).IsFalse();
    }

    [Test]
    public async Task NestedRootControllersAreResolvedBeforeRowApplicability()
    {
        JsonNode source = JsonNode.Parse(Source)!;
        source["configuration"]!["properties"] = JsonNode.Parse("""
            {"value":{"type":"array","items":{"type":"object","additionalProperties":false,
             "required":["endpoint"],"properties":{"endpoint":{"type":"string",
             "x-configurator":{"applicableWhen":{"op":"equals",
             "reference":{"scope":"root","path":"/zcontroller"},"value":true}}}}}},
             "zcontroller":{"type":"boolean"}}
            """);
        Definition definition = DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        DefinitionValidationResult result = DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"value":[{}],"zcontroller":true}"""));
        await Assert.That(result.Diagnostics.Any(diagnostic => diagnostic.Code == "value-required" &&
            diagnostic.RelativePath.SequenceEqual(["0", "endpoint"]))).IsTrue();
        await Assert.That(DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"value":[{}],"zcontroller":false}""")).IsReady).IsTrue();
    }

    [Test]
    public async Task TypedMapsValidateRecursiveItemsWithoutPublishingPrivateEntryNames()
    {
        Definition definition = WithValueSchema("""
            {"type":"object","additionalProperties":{"type":"array","items":{
              "type":"string","enum":["one","two"],"x-configurator":{"sensitivity":"public"}},
              "x-configurator":{"sensitivity":"public"}},"x-configurator":{"sensitivity":"public"}}
            """);
        using DefinitionArtifact? artifact = DefinitionArtifactComposer.Compose(definition.Preparation, definition.Preparation.Artifacts[0].Id,
            DefinitionFixture.Answers("""{"value":{"A":["one"],"a":["two"]}}""")).Artifact;
        await Assert.That(artifact is not null).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(artifact!.Bytes.Span))
            .IsEqualTo("""{"value":{"A":["one"],"a":["two"]}}""");
        DefinitionValidationResult invalid = DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"value":{"synthetic-private-entry":["synthetic-private-answer"]}}"""));
        await Assert.That(invalid.IsReady).IsFalse();
        string diagnostic = JsonSerializer.Serialize(invalid.Diagnostics);
        await Assert.That(diagnostic).DoesNotContain("synthetic-private-entry");
        await Assert.That(diagnostic).DoesNotContain("synthetic-private-answer");
    }

    [Test]
    public async Task NullableConstrainedItemsPreserveNullAndEnforceExactAssertions()
    {
        Definition definition = WithValueSchema("""
            {"type":"array","uniqueItems":true,"items":{"type":["number","null"],
              "exclusiveMinimum":0,"exclusiveMaximum":3,"multipleOf":0.5,
              "x-configurator":{"sensitivity":"public"}},"x-configurator":{"sensitivity":"public"}}
            """);
        await Assert.That(DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"value":[null,0.5,2]}""")).IsReady).IsTrue();
        foreach (string values in new[] { "[0]", "[3]", "[0.1]", "[1,1]", "[null,null]" })
            await Assert.That(DefinitionValidator.Validate(definition.Preparation,
                DefinitionFixture.Answers("{\"value\":" + values + "}")).IsReady).IsFalse();
    }

    [Test]
    public async Task DiscriminatedProvidersSelectOneClosedBranchAndRetainNullablePresence()
    {
        Definition definition = WithValueSchema("""
            {"type":["object","null"],"x-configurator":{"sensitivity":"public"},"oneOf":[
              {"type":"object","additionalProperties":false,"required":["kind","endpoint"],
               "x-configurator":{"sensitivity":"public"},"properties":{
                 "kind":{"type":"string","const":"remote","x-configurator":{"sensitivity":"public"}},
                 "endpoint":{"type":"string","minLength":1,"x-configurator":{"sensitivity":"public"}}}},
              {"type":"object","additionalProperties":false,"required":["kind","path"],
               "x-configurator":{"sensitivity":"public"},"properties":{
                 "kind":{"type":"string","const":"local","x-configurator":{"sensitivity":"public"}},
                 "path":{"type":"string","minLength":1,"x-configurator":{"sensitivity":"public"}}}}]}
            """);
        foreach (string value in new[] { "null", """{"kind":"remote","endpoint":"offline"}""", """{"kind":"local","path":"data"}""" })
        {
            string answers = "{\"value\":" + value + "}";
            using DefinitionArtifact? artifact = DefinitionArtifactComposer.Compose(definition.Preparation, definition.Preparation.Artifacts[0].Id,
                DefinitionFixture.Answers(answers)).Artifact;
            await Assert.That(artifact is not null).IsTrue();
            using JsonDocument actual = JsonDocument.Parse(artifact!.Bytes);
            using JsonDocument expected = JsonDocument.Parse(answers);
            await Assert.That(JsonElement.DeepEquals(element1: actual.RootElement, element2: expected.RootElement)).IsTrue();
        }
        foreach (string value in new[] { """{"kind":"missing"}""", """{"kind":"remote"}""",
            """{"kind":"local","path":"data","endpoint":"extra"}""" })
            await Assert.That(DefinitionValidator.Validate(definition.Preparation,
                DefinitionFixture.Answers("{\"value\":" + value + "}")).IsReady).IsFalse();
    }

    [Test]
    public async Task LocalReferencesExpandUnderOneConfigurationRootAndCyclesReject()
    {
        JsonNode source = JsonNode.Parse(Source)!;
        source["configuration"] = JsonNode.Parse("""
            {"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
             "$defs":{"text":{"type":"string","minLength":2,"x-configurator":{"sensitivity":"public"}}},
             "properties":{"value":{"type":"array","items":{"$ref":"#/$defs/text"},
               "x-configurator":{"sensitivity":"public"}}}}
            """);
        Definition definition = DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        await Assert.That(DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"value":["ok"]}""")).IsReady).IsTrue();
        await Assert.That(DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"value":["x"]}""")).IsReady).IsFalse();
        source["configuration"]!["$defs"]!["text"] = JsonNode.Parse("""{"$ref":"#/$defs/text"}""");
        await Assert.That(() => DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())))
            .Throws<DefinitionException>();
    }

    [Test]
    public async Task KnownFormatsAreAssertedByDefaultAndRetiredOptInRejects()
    {
        foreach ((string format, string valid, string invalid) in new[]
        {
            ("hostname", "service.example", "-service.example"),
            ("email-address", "operator@example.invalid", "a..b@example.invalid"),
            ("uri", "urn:example:offline", "not a URI"),
            ("http-url", "https://example.invalid/docs#section", "https://user:password@example.invalid/")
        })
        {
            Definition asserted = WithValueSchema("{\"type\":\"string\",\"format\":\"" + format +
                "\",\"x-configurator\":{\"sensitivity\":\"public\"}}");
            await Assert.That(DefinitionValidator.Validate(asserted.Preparation,
                DefinitionFixture.Answers("{\"value\":" + JsonSerializer.Serialize(valid) + "}")).IsReady).IsTrue();
            await Assert.That(DefinitionValidator.Validate(asserted.Preparation,
                DefinitionFixture.Answers("{\"value\":" + JsonSerializer.Serialize(invalid) + "}")).IsReady).IsFalse();
        }
        await Assert.That(() => WithValueSchema("""
            {"type":"string","format":"hostname","x-configurator":{"sensitivity":"public","assertFormat":true}}
            """)).Throws<DefinitionException>();
    }

    private static Definition WithValueSchema(string schema)
    {
        JsonNode source = JsonNode.Parse(Source)!;
        source["configuration"]!["properties"] = new JsonObject { ["value"] = JsonNode.Parse(schema) };
        return DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
    }

    [Test]
    public async Task ConfigurationRootMapsAndBoundsUseTheSameRecursiveOwner()
    {
        JsonNode source = JsonNode.Parse(Source)!;
        source["configuration"] = JsonNode.Parse("""
            {"type":"object","minProperties":1,"maxProperties":2,"x-configurator":{"sensitivity":"public"},
             "additionalProperties":{"type":"integer","minimum":0,"x-configurator":{"sensitivity":"public"}}}
            """);
        Definition definition = DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        using DefinitionArtifact? artifact = DefinitionArtifactComposer.Compose(definition.Preparation, definition.Preparation.Artifacts[0].Id,
            DefinitionFixture.Answers("""{"A":1,"a":2}""")).Artifact;
        await Assert.That(artifact is not null).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(artifact!.Bytes.Span)).IsEqualTo("""{"A":1,"a":2}""");
        foreach (string answers in new[] { "{}", """{"A":1,"a":2,"b":3}""", """{"synthetic-private-entry":-1}""" })
        {
            DefinitionValidationResult result = DefinitionValidator.Validate(definition.Preparation, DefinitionFixture.Answers(answers));
            await Assert.That(result.IsReady).IsFalse();
            await Assert.That(JsonSerializer.Serialize(result.Diagnostics)).DoesNotContain("synthetic-private-entry");
        }
    }

    [Test]
    public async Task ConfigurationRootProvidersValidateAndComposeTheirSelectedProperties()
    {
        JsonNode source = JsonNode.Parse(Source)!;
        source["configuration"] = JsonNode.Parse("""
            {"type":"object","x-configurator":{"sensitivity":"public"},"oneOf":[
              {"type":"object","additionalProperties":false,"required":["kind","amount"],
               "x-configurator":{"sensitivity":"public"},"properties":{
                "kind":{"type":"string","const":"count","x-configurator":{"sensitivity":"public"}},
                "amount":{"type":"integer","minimum":1,"x-configurator":{"sensitivity":"public"}}}},
              {"type":"object","additionalProperties":false,"required":["kind","name"],
               "x-configurator":{"sensitivity":"public"},"properties":{
                "kind":{"type":"string","const":"name","x-configurator":{"sensitivity":"public"}},
                "name":{"type":"string","minLength":1,"x-configurator":{"sensitivity":"public"}}}}]}
            """);
        Definition definition = DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        foreach (string answers in new[] { """{"amount":2,"kind":"count"}""", """{"kind":"name","name":"sample"}""" })
        {
            using DefinitionArtifact? artifact = DefinitionArtifactComposer.Compose(definition.Preparation, definition.Preparation.Artifacts[0].Id,
                DefinitionFixture.Answers(answers)).Artifact;
            await Assert.That(artifact is not null).IsTrue();
            await Assert.That(Encoding.UTF8.GetString(artifact!.Bytes.Span)).IsEqualTo(answers);
        }
        await Assert.That(DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"kind":"count","amount":0}""")).IsReady).IsFalse();
        await Assert.That(DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"kind":"unknown"}""")).IsReady).IsFalse();
    }

    [Test]
    public async Task RecursivePrivacyAndReferenceExpansionCannotLaunderPublicValues()
    {
        await Assert.That(() => WithValueSchema("""
            {"type":"object","additionalProperties":{"type":"string","x-configurator":{
             "sensitivity":"secret","initialValue":"synthetic-private-initial"}},
             "x-configurator":{"sensitivity":"public"}}
            """)).Throws<DefinitionException>();
        JsonNode source = JsonNode.Parse(Source)!;
        source["configuration"]!["$defs"] = JsonNode.Parse("""
            {"secret":{"type":"string","writeOnly":true,"x-configurator":{"sensitivity":"secret"}}}
            """);
        source["configuration"]!["properties"] = JsonNode.Parse("""
            {"value":{"$ref":"#/$defs/secret","writeOnly":false,"x-configurator":{
             "sensitivity":"public","suggestedValue":"synthetic-private-suggestion"}}}
            """);
        await Assert.That(() => DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())))
            .Throws<DefinitionException>();
        source["configuration"]!["$defs"] = JsonNode.Parse(
            """{"unused":{"type":"string","executable":"synthetic-executable"}}""");
        source["configuration"]!["properties"] = new JsonObject();
        await Assert.That(() => DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())))
            .Throws<DefinitionException>();
    }

    [Test]
    public async Task ReferenceAmplificationIsBoundedBeforeAnExpandedSchemaEscapesAdmission()
    {
        JsonNode source = JsonNode.Parse(Source)!;
        source["configuration"]!["$defs"] = new JsonObject
        {
            ["text"] = new JsonObject
            {
                ["type"] = "string",
                ["description"] = new string('x', 4096),
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" }
            }
        };
        var properties = new JsonObject();
        for (int index = 0; index < 300; index++)
            properties["field" + index.ToString(System.Globalization.CultureInfo.InvariantCulture)] =
                new JsonObject { ["$ref"] = "#/$defs/text" };
        source["configuration"]!["properties"] = properties;
        await Assert.That(() => DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())))
            .Throws<DefinitionException>();
    }

    [Test]
    public async Task DeferredMapSecretsNeverExposePrivateKeysThroughCompletionMetadata()
    {
        Definition definition = WithValueSchema("""
            {"type":"object","x-configurator":{"sensitivity":"public"},"additionalProperties":{
              "type":"object","additionalProperties":false,"required":["label","credential"],
              "x-configurator":{"sensitivity":"public"},"properties":{
                "label":{"type":"string","x-configurator":{"sensitivity":"public"}},
                "credential":{"type":"string","x-configurator":{"sensitivity":"secret"}}}}}
            """);
        using DefinitionDraftArtifactResult result = DefinitionDraftArtifactComposer.Compose(definition.Preparation, definition.Preparation.Artifacts[0].Id,
            DefinitionFixture.Answers("""{"value":{"synthetic-private-key":{"label":"public"}}}"""));
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(result.Completions.Count).IsEqualTo(1);
        await Assert.That(result.Completions[0].FieldPath).IsEqualTo("/value/@entry/0/credential");
        await Assert.That(JsonSerializer.Serialize(result.Completions)).DoesNotContain("synthetic-private-key");
        await Assert.That(JsonSerializer.Serialize(result.Diagnostics)).DoesNotContain("synthetic-private-key");
        await Assert.That(result.IsDraft).IsTrue();
    }

    [Test]
    public async Task DynamicEntryPointerOverflowRejectsWithBoundedValueFreeDiagnostics()
    {
        Definition definition = WithValueSchema("""
            {"type":"object","additionalProperties":{"type":"string","x-configurator":{"sensitivity":"public"}},
             "x-configurator":{"sensitivity":"public"}}
            """);
        string key = "synthetic-private-key" + new string('~', 32_768);
        using JsonDocument answers = JsonDocument.Parse(JsonSerializer.Serialize(
            new Dictionary<string, Dictionary<string, string>> { ["value"] = new() { [key] = "synthetic-private-value" } }));
        var snapshot = new AnswerSnapshot(1, answers.RootElement.EnumerateObject()
            .ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal));
        DefinitionArtifactResult result = DefinitionArtifactComposer.Compose(definition.Preparation, definition.Preparation.Artifacts[0].Id, snapshot);
        await Assert.That(result.Artifact).IsNull();
        await Assert.That(result.Diagnostics.Single().Code).IsEqualTo("validation-limit");
        await Assert.That(JsonSerializer.Serialize(result.Diagnostics)).DoesNotContain("synthetic-private");
    }
}
