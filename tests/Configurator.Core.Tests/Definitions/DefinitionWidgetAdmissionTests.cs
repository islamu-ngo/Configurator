using System.Text;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Core.Tests.Definitions;

internal sealed class DefinitionWidgetAdmissionTests
{
    [Test]
    [Arguments("""{"type":"string","enum":["standard","premium"]}""")]
    [Arguments("""{"type":"integer","enum":[1,2,3]}""")]
    public async Task ChoiceCardsIsAdmittedOnScalarEnumerations(string node)
    {
        Definition definition = Admit(name: "plan", node: node, widget: "choice-cards");
        await Assert.That(definition.Preparation.Fields.Single(field => field.Id.ToString() == "plan").PresentationMetadata.Widget.ToString())
            .IsEqualTo("ChoiceCards");
        await AssertCanonicalRoundTrip(definition, name: "plan", widget: "choice-cards").ConfigureAwait(continueOnCapturedContext: false);
    }

    [Test]
    [Arguments("""{"type":"string","enum":["email","sms","push"]}""")]
    [Arguments("""{"type":"integer","enum":[10,20]}""")]
    public async Task CheckboxGroupIsAdmittedOnUniqueScalarEnumerationArrays(string items)
    {
        string node = """{"type":"array","uniqueItems":true,"items":""" + items + "}";
        Definition definition = Admit(name: "channels", node: node, widget: "checkbox-group");
        await Assert.That(definition.Preparation.Fields.Single(field => field.Id.ToString() == "channels").PresentationMetadata.Widget.ToString())
            .IsEqualTo("CheckboxGroup");
        await AssertCanonicalRoundTrip(definition, name: "channels", widget: "checkbox-group").ConfigureAwait(continueOnCapturedContext: false);
    }

    [Test]
    [Arguments("""{"type":"string"}""")]
    [Arguments("""{"type":"integer","minimum":1,"maximum":3}""")]
    [Arguments("""{"type":"boolean"}""")]
    [Arguments("""{"type":"array","uniqueItems":true,"items":{"type":"string","enum":["a","b"]}}""")]
    [Arguments("""{"type":"object","additionalProperties":false,"properties":{"tier":{"type":"string","enum":["a","b"]}}}""")]
    public async Task ChoiceCardsRejectsNodesWithoutAScalarEnumeration(string node) =>
        await AssertWidgetRejected(name: "plan", node: node, widget: "choice-cards").ConfigureAwait(continueOnCapturedContext: false);

    [Test]
    [Arguments("""{"type":"array","items":{"type":"string","enum":["a","b"]}}""")]
    [Arguments("""{"type":"array","uniqueItems":false,"items":{"type":"string","enum":["a","b"]}}""")]
    [Arguments("""{"type":"array","uniqueItems":true,"items":{"type":"string"}}""")]
    [Arguments("""{"type":"array","uniqueItems":true,"items":{"type":"array","items":{"type":"string","enum":["a"]}}}""")]
    [Arguments("""{"type":"string","enum":["a","b"]}""")]
    [Arguments("""{"type":"boolean"}""")]
    public async Task CheckboxGroupRejectsNodesOtherThanUniqueScalarEnumerationArrays(string node) =>
        await AssertWidgetRejected(name: "channels", node: node, widget: "checkbox-group").ConfigureAwait(continueOnCapturedContext: false);

    [Test]
    public async Task UnknownWidgetTokensRemainRejected()
    {
        foreach (string token in new[] { "Choice-Cards", "choice_cards", "checkboxgroup", "cards" })
        {
            string? code = null;
            try { _ = Admit(name: "plan", node: """{"type":"string","enum":["a","b"]}""", widget: token); }
            catch (DefinitionException exception) { code = exception.Code; }
            await Assert.That(code is { Length: > 0 and <= 64 }).IsTrue();
        }
    }

    [Test]
    public async Task WidgetHintDoesNotRelaxUniqueItemsValidation()
    {
        Definition definition = Admit(name: "channels",
            node: """{"type":"array","uniqueItems":true,"items":{"type":"string","enum":["email","sms"]}}""", widget: "checkbox-group");
        DefinitionValidationResult duplicate = DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"service.name":"sample","channels":["email","email"]}"""));
        DefinitionValidationResult unique = DefinitionValidator.Validate(definition.Preparation,
            DefinitionFixture.Answers("""{"service.name":"sample","channels":["email","sms"]}"""));
        await Assert.That(duplicate.IsReady).IsFalse();
        await Assert.That(unique.IsReady).IsTrue();
    }

    [Test]
    public async Task GeneratedSchemasPublishTheNewWidgetTokens()
    {
        foreach (string schema in new[] { DefinitionSchema.Generate(), DefinitionAuthoringSchema.Generate() })
        {
            JsonArray widgets = FindWidgetEnumeration(JsonNode.Parse(schema)!)
                ?? throw new InvalidOperationException("Generated schema omits the widget vocabulary.");
            string[] tokens = widgets.Select(token => token!.GetValue<string>()).ToArray();
            await Assert.That(tokens.Contains("choice-cards")).IsTrue();
            await Assert.That(tokens.Contains("checkbox-group")).IsTrue();
            await Assert.That(tokens.Contains("radio")).IsTrue();
        }
    }

    private static Definition Admit(string name, string node, string widget) =>
        DefinitionFixture.Parse(Source(name: name, node: node, widget: widget));

    private static string Source(string name, string node, string widget)
    {
        JsonObject source = JsonNode.Parse(DefinitionFixture.Json)!.AsObject();
        JsonObject field = JsonNode.Parse(node)!.AsObject();
        field["x-configurator"] = new JsonObject { ["sensitivity"] = "public", ["widget"] = widget };
        source["configuration"]!["properties"]![name] = field;
        return source.ToJsonString();
    }

    private static async Task AssertCanonicalRoundTrip(Definition definition, string name, string widget)
    {
        JsonNode runtime = JsonNode.Parse(definition.CanonicalBytes.Span)!;
        await Assert.That(runtime["configuration"]!["properties"]![name]!["x-configurator"]!["widget"]!.GetValue<string>())
            .IsEqualTo(widget);
        Definition reparsed = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(runtime.ToJsonString()));
        await Assert.That(reparsed.Digest).IsEqualTo(definition.Digest);
    }

    private static async Task AssertWidgetRejected(string name, string node, string widget)
    {
        string? code = null;
        try { _ = Admit(name: name, node: node, widget: widget); }
        catch (DefinitionException exception) { code = exception.Code; }
        await Assert.That(widget + ":" + code).IsEqualTo(widget + ":widget-invalid");
    }

    private static JsonArray? FindWidgetEnumeration(JsonNode node)
    {
        switch (node)
        {
            case JsonObject value:
                if (value["enum"] is JsonArray candidate
                    && candidate.Any(entry => entry is JsonValue literal && literal.TryGetValue(out string? word) && word == "radio"))
                    return candidate;
                foreach (KeyValuePair<string, JsonNode?> member in value)
                    if (member.Value is not null && FindWidgetEnumeration(member.Value) is { } nested) return nested;
                return null;
            case JsonArray items:
                foreach (JsonNode? item in items)
                    if (item is not null && FindWidgetEnumeration(item) is { } nested) return nested;
                return null;
            default:
                return null;
        }
    }
}
