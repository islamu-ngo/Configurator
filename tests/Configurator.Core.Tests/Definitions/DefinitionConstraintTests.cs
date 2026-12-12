using System.Text.Json.Nodes;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;

namespace Configurator.Core.Tests.Definitions;

internal sealed class DefinitionConstraintTests
{
    private static readonly string[] OidcCorrectionTargets = ["clientId", "audience"];

    [Test]
    public async Task RuntimeAdmissionRefusesOmittedRelationshipCapability()
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"]!["x-configurator"]!["constraints"] = JsonNode.Parse("""
            [{"id":"name-present","assert":{"op":"exists","reference":{"scope":"root","path":"/service.name"}}}]
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        JsonNode runtime = JsonNode.Parse(definition.CanonicalBytes.Span)!;
        JsonArray capabilities = runtime["requiredCapabilities"]!.AsArray();
        int capabilityIndex = capabilities.IndexOf(capabilities.Single(item =>
            item!.GetValue<string>() == "relationship.constraints"));
        capabilities.RemoveAt(capabilityIndex);

        string? code = null;
        try { _ = DefinitionCodec.ParseJson(System.Text.Encoding.UTF8.GetBytes(runtime.ToJsonString())); }
        catch (DefinitionException exception) { code = exception.Code; }

        await Assert.That(code).IsEqualTo("capabilities-invalid");
    }

    [Test]
    [Arguments("""{"authority":"none","federation":false}""", false)]
    [Arguments("""{"authority":"local","federation":false}""", true)]
    [Arguments("""{"authority":"none","federation":true}""", true)]
    public async Task AtLeastOneSignInMethodIsRequired(string supplied, bool ready)
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"]!["properties"]!["authority"] = JsonNode.Parse("""{"type":"string"}""");
        source["configuration"]!["properties"]!["federation"] = JsonNode.Parse("""{"type":"boolean"}""");
        source["configuration"]!["x-configurator"]!["constraints"] = JsonNode.Parse("""
            [{"id":"sign-in-required","assert":{"op":"any","operands":[
              {"op":"notEquals","reference":{"scope":"root","path":"/authority"},"value":"none"},
              {"op":"equals","reference":{"scope":"root","path":"/federation"},"value":true}
            ]}}]
            """);
        JsonObject answers = JsonNode.Parse(supplied)!.AsObject();
        answers["service.name"] = "sample";

        DefinitionValidationResult result = DefinitionValidator.Validate(
            DefinitionFixture.Parse(source.ToJsonString()).Preparation, DefinitionFixture.Answers(answers.ToJsonString()));

        await Assert.That(result.IsReady).IsEqualTo(ready);
        await Assert.That(result.Diagnostics.Count(item => item.Code == "constraint-failed")).IsEqualTo(ready ? 0 : 1);
    }

    [Test]
    public async Task WarningRemainsVisibleWithoutBlockingPreparationOrImport()
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"]!["x-configurator"]!["constraints"] = JsonNode.Parse("""
            [{"id":"prefer-qualified-name","severity":"warning","assert":{"op":"notEquals",
              "reference":{"scope":"root","path":"/service.name"},"value":"sample"}}]
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        AnswerSnapshot answers = DefinitionFixture.Answers();

        DefinitionValidationResult validation = DefinitionValidator.Validate(definition.Preparation, answers);
        DefinitionArtifactResult preparation = DefinitionArtifactComposer.Compose(definition.Preparation, "config", answers);
        DefinitionImportResult import = DefinitionImport.Assess(definition.Preparation, "config",
            """{"name":"sample"}"""u8.ToArray(), DefinitionFixture.Answers("{}"));

        await Assert.That(validation.IsReady).IsTrue();
        await Assert.That(validation.Diagnostics.Single().Severity).IsEqualTo(DefinitionDiagnosticSeverity.Warning);
        await Assert.That(preparation.Succeeded).IsTrue();
        await Assert.That(preparation.Diagnostics.Single().ConstraintId).IsEqualTo("prefer-qualified-name");
        await Assert.That(import.Succeeded).IsTrue();
        await Assert.That(import.Warnings.Single().ConstraintId).IsEqualTo("prefer-qualified-name");
        preparation.Artifact?.Dispose();
    }

    [Test]
    public async Task DeferredSecretLeavesRelationshipUndecided()
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"]!["required"] = new JsonArray("service.name", "credential");
        source["configuration"]!["properties"]!["credential"] =
            JsonNode.Parse("""{"type":"string","x-configurator":{"sensitivity":"secret"}}""");
        source["configuration"]!["x-configurator"]!["constraints"] = JsonNode.Parse("""
            [{"id":"credential-present","assert":{"op":"exists",
              "reference":{"scope":"root","path":"/credential"}}}]
            """);

        DefinitionValidationResult result = DefinitionValidator.ValidateDraft(
            DefinitionFixture.Parse(source.ToJsonString()).Preparation, DefinitionFixture.Answers());

        await Assert.That(result.HasUndecidedDependencies).IsTrue();
        await Assert.That(result.Diagnostics.Any(item => item.Code == "constraint-failed")).IsFalse();
    }

    [Test]
    public async Task ReferenceSiteCannotReplaceTemplateRelationships()
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"]!["$defs"] = JsonNode.Parse("""
            {"tls":{"type":"object","additionalProperties":false,"properties":{"enabled":{"type":"boolean"}},
              "x-configurator":{"constraints":[{"id":"require-tls","assert":{"op":"equals",
                "reference":{"scope":"root","path":"/tls/enabled"},"value":true}}]}}}
            """);
        source["configuration"]!["properties"]!["tls"] = JsonNode.Parse("""
            {"$ref":"#/$defs/tls","x-configurator":{"constraints":[{"id":"require-explicit-name",
              "assert":{"op":"notEquals","reference":{"scope":"root","path":"/service.name"},"value":"sample"}}]}}
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());

        DefinitionValidationResult result = DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"service.name":"sample","tls":{"enabled":false}}"""));

        await Assert.That(result.Diagnostics.Count(item => item.Code == "constraint-failed")).IsEqualTo(2);
    }

    [Test]
    public async Task DefinitionCannotAdmitMoreThanThirtyTwoRelationshipsOnOneObject()
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        var constraints = new JsonArray();
        for (int i = 0; i < 33; i++)
            constraints.Add(JsonNode.Parse($$$$"""
                {"id":"rule-{{{{i}}}}","assert":{"op":"exists","reference":{"scope":"root","path":"/service.name"}}}
                """));
        source["configuration"]!["x-configurator"]!["constraints"] = constraints;
        string? code = null;
        try { _ = DefinitionFixture.Parse(source.ToJsonString()); }
        catch (DefinitionException exception) { code = exception.Code; }

        await Assert.That(code).IsEqualTo("constraint-limit");
    }

    [Test]
    [Arguments(9, 32, 1, "constraint-limit")]
    [Arguments(256, 1, 260, "document-limit")]
    public async Task ExpandedRelationshipsStayWithinDefinitionAndWorkLimits(
        int copies, int rules, int leavesPerRule, string expected)
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        var constraints = new JsonArray();
        for (int rule = 0; rule < rules; rule++)
        {
            var leaves = new JsonArray();
            for (int leaf = 0; leaf < leavesPerRule; leaf++)
                leaves.Add(JsonNode.Parse("""{"op":"exists","reference":{"scope":"root","path":"/service.name"}}"""));
            constraints.Add(new JsonObject
            {
                ["id"] = $"rule-{rule}",
                ["assert"] = new JsonObject { ["op"] = "all", ["operands"] = leaves }
            });
        }
        source["configuration"]!["$defs"] = new JsonObject
        {
            ["shared"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["x-configurator"] = new JsonObject { ["constraints"] = constraints }
            }
        };
        for (int copy = 0; copy < copies; copy++)
            source["configuration"]!["properties"]![$"copy-{copy}"] =
                new JsonObject { ["$ref"] = "#/$defs/shared" };

        string? code = null;
        try { _ = DefinitionFixture.Parse(source.ToJsonString()); }
        catch (DefinitionException exception) { code = exception.Code; }

        await Assert.That(code).IsEqualTo(expected);
    }

    [Test]
    public async Task TypedMapRelationshipDiagnosticsUseOnlyRevisionBoundOrdinals()
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"]!["properties"]!["routes"] = JsonNode.Parse("""
            {"type":"object","additionalProperties":{"type":"object","additionalProperties":false,
             "properties":{"available":{"type":"boolean"}},"x-configurator":{"constraints":[
               {"id":"route-availability","assert":{"op":"equals",
                "reference":{"scope":"item","path":"/available"},"value":true}}
             ]}}}
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());

        DefinitionValidationResult result = DefinitionValidator.Validate(definition.Preparation, DefinitionFixture.Answers(
            """{"service.name":"sample","routes":{"synthetic/map/key":{"available":false}}}"""));

        DefinitionDiagnostic diagnostic = result.Diagnostics.Single();
        await Assert.That(diagnostic.FieldId).IsEqualTo("routes");
        await Assert.That(diagnostic.RelativePath.SequenceEqual(["@entry", "0"])).IsTrue();
        await Assert.That(diagnostic.Location!.InputRevision).IsEqualTo(7);
        await Assert.That(result.IsReady).IsFalse();
    }

    [Test]
    [Arguments("""{"service.name":"sample","mode":"local","oidc":{"clientId":"same","audience":"same"}}""", true)]
    [Arguments("""{"service.name":"sample","mode":"oidc","oidc":{"clientId":"same"}}""", true)]
    [Arguments("""{"service.name":"sample","mode":"oidc","oidc":{"clientId":"same","audience":"same"}}""", false)]
    public async Task CollisionOnlyAppliesToActiveProviderWithBothValues(string supplied, bool ready)
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"]!["properties"]!["mode"] = JsonNode.Parse("""{"type":"string","enum":["local","oidc"]}""");
        source["configuration"]!["properties"]!["oidc"] = JsonNode.Parse("""
            {"type":"object","additionalProperties":false,"properties":{"clientId":{"type":"string"},
             "audience":{"type":"string"}},"x-configurator":{
              "applicableWhen":{"op":"equals","reference":{"scope":"root","path":"/mode"},"value":"oidc"},
              "constraints":[{"id":"separate-identifiers","message":"Choose two identifiers.",
               "targets":["/oidc/clientId","/oidc/audience"],"when":{"op":"all","operands":[
                {"op":"exists","reference":{"scope":"root","path":"/oidc/clientId"}},
                {"op":"exists","reference":{"scope":"root","path":"/oidc/audience"}}]},
               "assert":{"op":"notEqualsRef","reference":{"scope":"root","path":"/oidc/clientId"},
                "otherReference":{"scope":"root","path":"/oidc/audience"}}}]}}
            """);
        source["localization"] = JsonNode.Parse("""
            {"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{
              "/configuration/properties/oidc/x-configurator/constraints/0/message":"اختر معرّفين مختلفين."
            }}}}
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());

        DefinitionValidationResult result = DefinitionValidator.Validate(definition.Preparation, DefinitionFixture.Answers(supplied));

        await Assert.That(result.IsReady).IsEqualTo(ready);
        if (!ready)
        {
            DefinitionDiagnostic diagnostic = result.Diagnostics.Single();
            await Assert.That(diagnostic.ConstraintId).IsEqualTo("separate-identifiers");
            await Assert.That(diagnostic.Targets.Select(target => target.Segments[^1].PropertyName!).ToArray())
                .IsEquivalentTo(OidcCorrectionTargets);
        }
    }
}
