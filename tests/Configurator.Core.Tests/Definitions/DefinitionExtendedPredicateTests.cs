using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

namespace Configurator.Core.Tests.Definitions;

internal sealed class DefinitionExtendedPredicateTests
{
    [Test]
    [Arguments("\"remote\"", true, false)]
    [Arguments("\"local\"", false, false)]
    [Arguments("42", false, true)]
    public async Task RootApplicabilityStaysUndecidedWhenItsControllerIsInvalid(
        string controller, bool active, bool undecided)
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"]!["properties"]!["mode"] =
            JsonNode.Parse("""{"type":"string","enum":["local","remote"]}""");
        source["configuration"]!["properties"]!["endpoint"] = JsonNode.Parse("""
            {"type":"string","x-configurator":{"applicableWhen":{"op":"equals",
               "reference":{"scope":"root","path":"/mode"},"value":"remote"}}}
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());

        DefinitionValidationResult result = DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers($$"""{"service.name":"example","mode":{{controller}}}"""));

        await Assert.That(result.Fields.Single(field => field.Id.ToString() == "endpoint").IsActive).IsEqualTo(active);
        await Assert.That(result.HasUndecidedDependencies).IsEqualTo(undecided);
    }

    [Test]
    [Arguments("""{"op":"lt","reference":{"scope":"root","path":"/service.name"},"value":10}""",
        "condition-type")]
    [Arguments("""{"op":"equalsRef","reference":{"scope":"root","path":"/service.name"},"otherReference":{"scope":"root","path":"/detail"}}""",
        "activation-cycle")]
    public async Task PredicatesRejectIncompatibleTypesAndCyclesThroughTheSecondOperand(string condition, string expected)
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"]!["properties"]!["detail"] = new JsonObject
        {
            ["type"] = "string",
            ["x-configurator"] = new JsonObject { ["applicableWhen"] = JsonNode.Parse(condition) }
        };
        string? code = null;
        try { _ = DefinitionFixture.Parse(source.ToJsonString()); }
        catch (DefinitionException exception) { code = exception.Code; }

        await Assert.That(code).IsEqualTo(expected);
    }

    [Test]
    [Arguments("9007199254740992.01", true)]
    [Arguments("9007199254740992.02", false)]
    public async Task NumericPredicateComparesDecimalWithoutRounding(string value, bool ready)
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"]!["properties"]!["amount"] = JsonNode.Parse("""{"type":"number"}""");
        source["predicates"] = JsonNode.Parse("""
            {"largeAmount":{"op":"gte","reference":{"scope":"root","path":"/amount"},"value":9007199254740992.02}}
            """);
        source["configuration"]!["properties"]!["comment"] = JsonNode.Parse("""
            {"type":"string","x-configurator":{"requiredWhen":{"op":"predicate","name":"largeAmount"}}}
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        AnswerSnapshot answers = DefinitionFixture.Answers($$"""{"service.name":"sample","amount":{{value}}}""");

        DefinitionValidationResult result = DefinitionValidator.Validate(definition.Preparation, answers);

        await Assert.That(result.IsReady).IsEqualTo(ready);
        await Assert.That(result.Diagnostics.Any(item => item.Code == "value-required" && item.FieldId == "comment"))
            .IsEqualTo(!ready);
    }

    [Test]
    [Arguments("""["read","write"]""", false)]
    [Arguments("""["read"]""", true)]
    public async Task ContainsAllRequiresEveryRequestedChoice(string values, bool ready)
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"]!["properties"]!["permissions"] =
            JsonNode.Parse("""{"type":"array","items":{"type":"string"}}""");
        source["configuration"]!["properties"]!["contact"] = JsonNode.Parse("""
            {"type":"string","x-configurator":{"requiredWhen":{"op":"containsAll",
              "reference":{"scope":"root","path":"/permissions"},"values":["read","write"]}}}
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        AnswerSnapshot answers = DefinitionFixture.Answers($$"""{"service.name":"sample","permissions":{{values}}}""");

        DefinitionValidationResult result = DefinitionValidator.Validate(definition.Preparation, answers);

        await Assert.That(result.IsReady).IsEqualTo(ready);
        await Assert.That(result.Diagnostics.Any(item => item.Code == "value-required" && item.FieldId == "contact"))
            .IsEqualTo(!ready);
    }
}
