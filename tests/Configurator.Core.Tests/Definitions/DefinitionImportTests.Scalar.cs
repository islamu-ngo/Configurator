using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

namespace Configurator.Core.Tests.Definitions;

internal sealed partial class DefinitionImportTests
{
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
        await Assert.That(result.ProvidedFields).Contains(DefinitionFieldId.Parse("enabled"));
        await Assert.That(result.ProvidedFields).Contains(DefinitionFieldId.Parse("service.name"));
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
}
