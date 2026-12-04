using System.Text.Json.Nodes;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;

namespace Configurator.Core.Tests.Definitions;

public sealed class DefinitionConditionalBindingImportTests
{
    [Test]
    public async Task StrictImportRefusesToGuessGuardContext()
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"]!["properties"]!["left"] = JsonNode.Parse(
            """{"type":"integer","x-configurator":{"sensitivity":"public"}}""");
        source["configuration"]!["properties"]!["right"] = JsonNode.Parse(
            """{"type":"integer","x-configurator":{"sensitivity":"public"}}""");
        source["outputs"] = JsonNode.Parse("""
            {"service.json":{"id":"config","format":"json","bindings":{
              "/name":{"from":"/service.name","when":{"op":"ltRef",
                "reference":{"scope":"root","path":"/left"},
                "otherReference":{"scope":"root","path":"/right"}}}}}}
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        byte[] input = """{"name":"sample"}"""u8.ToArray();

        using DefinitionImportAssessment<DefinitionImportReport> incomplete = DefinitionImport.Inspect(definition, "config", input,
            context: DefinitionFixture.Answers("""{"left":2}"""));
        DefinitionImportResult resolved = DefinitionImport.Assess(definition.Preparation, "config", input,
            DefinitionFixture.Answers("""{"left":2,"right":3}"""));

        await Assert.That(incomplete.Report.Code).IsEqualTo("inverse-unsupported");
        await Assert.That(resolved.Succeeded).IsTrue();
        await Assert.That(resolved.Answers!.Values["service.name"].GetString()).IsEqualTo("sample");
    }

    [Test]
    public async Task DraftWithholdsBindingWhenItsSecretControllerIsDeferred()
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"]!["required"] = new JsonArray("service.name", "controller");
        source["configuration"]!["properties"]!["controller"] =
            JsonNode.Parse("""{"type":"boolean","x-configurator":{"sensitivity":"secret"}}""");
        source["outputs"] = JsonNode.Parse("""
            {"service.json":{"id":"config","format":"json","bindings":{
              "/name":{"from":"/service.name","when":{"op":"exists",
                "reference":{"scope":"root","path":"/controller"}}}}}}
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());

        using DefinitionDraftBundleResult result =
            DefinitionDraftArtifactComposer.ComposeBundle(definition.Preparation, ["config"], DefinitionFixture.Answers());

        await Assert.That(result.Artifacts.Count).IsEqualTo(0);
        await Assert.That(result.Diagnostics.Single().Code).IsEqualTo("draft-dependency-unresolved");
    }
}
