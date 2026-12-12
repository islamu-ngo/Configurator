using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Core.Tests.Definitions;

internal sealed class DefinitionAuthoringTests
{
    private static readonly string[] ExpectedFieldIds = ["SERVICE_PORT", "SERVICE_TOKEN"];
    internal const string Source = """
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"69cdb122-41d2-4fab-9b82-7929a889c726","revision":1},
         "project":{"id":"example.service","name":"Example Service"},"applicationVersions":["1.0"],
         "configuration":{"type":"object","additionalProperties":false,"required":["SERVICE_TOKEN"],
           "x-configurator":{"sensitivity":"public"},"properties":{
             "SERVICE_PORT":{"type":"integer","x-configurator":{"sensitivity":"public","initialValue":8080}},
             "SERVICE_TOKEN":{"type":"string","x-configurator":{"sensitivity":"secret","notBlank":true}}}},
         "outputs":{".env":{"format":"dotenv","bindings":{
           "SERVICE_PORT":{"scope":"root","path":"/SERVICE_PORT"},
           "SERVICE_TOKEN":{"scope":"root","path":"/SERVICE_TOKEN"}}}}}
        """;

    internal static Definition Compile(string source = Source) =>
        DefinitionAuthoringCompiler.Compile(DefinitionAuthoringCodec.ParseJson(Encoding.UTF8.GetBytes(source)));

    [Test]
    public async Task CompactSourceGeneratesAdmittedMetadataAndLiteralOutputKeys()
    {
        Definition definition = Compile();
        await Assert.That(definition.ApplicationId).IsEqualTo("example.service");
        await Assert.That(definition.Preparation.Fields.Select(field => field.Id.ToString()).ToArray()).IsEquivalentTo(ExpectedFieldIds);
        await Assert.That(definition.Preparation.Artifacts.Single().FileName).IsEqualTo(".env");
        await Assert.That(definition.Preparation.Artifacts.Single().Restart).IsEqualTo(DefinitionRestartRequirement.Unspecified);
        await Assert.That(definition.Preparation.Artifacts.Single().ApplySemantics).IsEqualTo(DefinitionTargetUpdateMode.Unspecified);
    }

    [Test]
    public async Task DeploymentMetadataAndLocalizedDestinationRoundTripThroughRuntimeAdmission()
    {
        JsonObject source = JsonNode.Parse(Source)!.AsObject();
        source["configuration"]!["properties"]!["recipe"] = JsonNode.Parse("""
            {"type":"string","enum":["local"],"x-configurator":{"sensitivity":"public","initialValue":"local"}}
            """);
        source["configuration"]!["properties"]!["scope"] = JsonNode.Parse("""
            {"type":"string","enum":["worker"],"x-configurator":{"sensitivity":"public","initialValue":"worker"}}
            """);
        source["deployment"] = JsonNode.Parse("""
            {"recipePointer":"/recipe","scopePointer":"/scope",
             "components":[{"id":"worker","title":"Worker"}],
             "recipes":[{"id":"local","title":"Local process","scopes":[
               {"id":"worker","title":"Worker only","componentIds":["worker"],
                "artifactIds":["worker-env"],"primaryArtifactId":"worker-env","prerequisitePointers":[]}]}]}
            """);
        JsonNode output = source["outputs"]![".env"]!;
        output["id"] = "worker-env";
        output["title"] = "Worker environment";
        output["description"] = "Inputs for the worker process.";
        output["consumerIds"] = new JsonArray("worker");
        output["surface"] = "process-environment";
        output["environmentDialect"] = "docker-run";
        source["localization"] = JsonNode.Parse("""
            {"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{
             "/deployment/components/0/title":"عامل",
             "/artifacts/0/title":"بيئة العامل"}}}}
            """);

        Definition compiled = Compile(source.ToJsonString());
        Definition runtime = DefinitionCodec.ParseJson(compiled.CanonicalBytes);
        using JsonDocument document = JsonDocument.Parse(runtime.CanonicalBytes);
        await Assert.That(document.RootElement.GetProperty("deployment").GetProperty("recipePointer").GetString())
            .IsEqualTo("/recipe");
        await Assert.That(document.RootElement.GetProperty("artifacts")[0].GetProperty("consumerIds")[0].GetString())
            .IsEqualTo("worker");
        await Assert.That(runtime.Preparation.RequiredCapabilities.Contains("deployment.scope", StringComparer.Ordinal)).IsTrue();
        await Assert.That(runtime.Preparation.RequiredCapabilities.Contains("environment.docker-run", StringComparer.Ordinal)).IsTrue();
        await Assert.That(runtime.Preparation.RequiredCapabilities.Contains("environment.compose", StringComparer.Ordinal)).IsFalse();
        await Assert.That(runtime.Digest).IsEqualTo(compiled.Digest);
    }

    [Test]
    public async Task PrivateDefaultsAndUnknownContractsFailWithoutEchoingValues()
    {
        foreach (string source in new[]
        {
            Source.Replace(oldValue: "\"sensitivity\":\"public\"", newValue: "\"sensitivity\":\"sensitive\"", StringComparison.Ordinal),
            Source.Replace(oldValue: "\"sensitivity\":\"public\",", newValue: "", StringComparison.Ordinal)
                .Replace(oldValue: "\"sensitivity\":\"public\"", newValue: "\"sensitivity\":\"sensitive\"", StringComparison.Ordinal),
            Source.Replace(oldValue: "\"type\":\"integer\"", newValue: "\"type\":\"integer\",\"exec\":\"synthetic-private-marker\"", StringComparison.Ordinal),
            Source.Replace(oldValue: "\"path\":\"/SERVICE_PORT\"", newValue: "\"path\":\"/missing\"", StringComparison.Ordinal),
            Source.Replace(oldValue: "\"format\":\"dotenv\"", newValue: "\"format\":\"dotenv\",\"projection\":{\"op\":\"literal\",\"value\":1}", StringComparison.Ordinal)
        })
            await Assert.That(() => Compile(source)).Throws<DefinitionException>();
    }

    [Test]
    public async Task NestedPrivateDefaultsAndActivationCyclesReject()
    {
        string nested = Source.Replace(oldValue: "\"type\":\"integer\",\"x-configurator\":{\"sensitivity\":\"public\",\"initialValue\":8080}",
            newValue: "\"type\":\"object\",\"additionalProperties\":false,\"x-configurator\":{\"sensitivity\":\"public\"},\"default\":{\"token\":\"synthetic-private-marker\"},\"properties\":{\"token\":{\"type\":\"string\",\"x-configurator\":{\"sensitivity\":\"secret\"}}}", StringComparison.Ordinal);
        JsonObject nestedSource = JsonNode.Parse(nested)!.AsObject();
        nestedSource["outputs"] = JsonNode.Parse("""{"service.json":{"format":"json"}}""");
        await Assert.That(() => Compile(nestedSource.ToJsonString())).Throws<DefinitionException>();
        string protectedParent = Source.Replace(oldValue: "\"type\":\"integer\",\"x-configurator\":{\"sensitivity\":\"public\",\"initialValue\":8080}",
            newValue: "\"type\":\"object\",\"additionalProperties\":false,\"x-configurator\":{\"sensitivity\":\"secret\"},\"properties\":{\"token\":{\"type\":\"string\",\"default\":\"synthetic-private-marker\",\"x-configurator\":{\"sensitivity\":\"public\"}}}", StringComparison.Ordinal)
            .Replace(oldValue: "\"format\":\"dotenv\"", newValue: "\"format\":\"json\"", StringComparison.Ordinal);
        JsonObject protectedSource = JsonNode.Parse(protectedParent)!.AsObject();
        protectedSource["outputs"] = JsonNode.Parse("""{"service.json":{"format":"json"}}""");
        await Assert.That(() => Compile(protectedSource.ToJsonString())).Throws<DefinitionException>();
        string cycle = Source.Replace(oldValue: "\"initialValue\":8080", newValue: "\"initialValue\":8080,\"applicableWhen\":{\"op\":\"exists\",\"reference\":{\"scope\":\"root\",\"path\":\"/SERVICE_PORT\"}}", StringComparison.Ordinal);
        await Assert.That(() => Compile(cycle)).Throws<DefinitionException>();
    }

    [Test]
    public async Task SourceCardinalityRejectsBeforeOutputExpansion()
    {
        JsonObject source = JsonNode.Parse(Source)!.AsObject();
        var fields = new JsonObject();
        for (int index = 0; index < 1025; index++)
            fields["FIELD_" + index] = new JsonObject { ["type"] = "boolean" };
        source["configuration"]!["properties"] = fields;
        source["configuration"]!["required"] = new JsonArray();
        try
        {
            _ = Compile(source.ToJsonString());
            throw new InvalidOperationException("Expected bounded source rejection.");
        }
        catch (DefinitionException exception)
        {
            await Assert.That(exception.Code).IsEqualTo("document-limit");
        }
    }
}
