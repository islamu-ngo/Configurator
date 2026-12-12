namespace Configurator.Presentation.Tests;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

internal sealed class DerivedSuggestionPrivacyTests
{
    internal static JsonObject Source() => JsonNode.Parse("""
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
    internal static Definition Compile(JsonObject source) => DefinitionAuthoringCompiler.Compile(
        DefinitionAuthoringCodec.ParseJson(JsonSerializer.SerializeToUtf8Bytes(source)));

    [Test]
    public async Task ExplicitConsentIsLocalAndRetirementInvalidatesReview()
    {
        JsonObject source = Source();
        foreach (string key in new[] { "label", "gate", "target" }) Meta(source, key)["sensitivity"] = "secret";
        Definition definition = Compile(source);
        using var form = new DefinitionFormModel(definition.Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        var target = DefinitionPath.Parse("/target");
        await Assert.That(form.ReviewSuggestion(target).Candidates.Count).IsEqualTo(0);
        form.SetSecretEntryEnabled(enabled: true);
        form.EditValue(["label"], "sample");
        form.EditValue(["gate"], "yes");
        var review = form.ReviewSuggestion(target);
        var candidate = review.Candidates.Single();
        await Assert.That(form.ReadTransferPreview(review, candidate.Id)).IsNull();
        await Assert.That(form.Snapshot().Values.ContainsKey("target")).IsFalse();
        using var replacement = new DefinitionFormModel(DefinitionCodec.ParseJson(definition.CanonicalBytes).Preparation,
            DefinitionSessionPrivacy.BrowserNoSecrets);
        await Assert.That(replacement.ApplyTransfer(review, [candidate.Id]).Succeeded).IsFalse();
        await Assert.That(form.ApplyTransfer(review, [candidate.Id]).Succeeded).IsTrue();
        form.SetSecretEntryEnabled(enabled: false);
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
        await Assert.That(replacement.Snapshot().Values.Count).IsEqualTo(0);
        await Assert.That(form.ApplyTransfer(review, [candidate.Id]).Succeeded).IsFalse();
    }

    [Test]
    public async Task DerivedSuggestionNeedsExplicitAdoptionAndIsScrubbedOnRevoke()
    {
        JsonObject source = Source();
        Meta(source, "target").Remove("sensitivity");
        Meta(source, "gate")["sensitivity"] = "secret";
        var link = Meta(source, "target")["suggestedFrom"]!.AsObject();
        link.Remove("pointer");
        link["expression"] = JsonNode.Parse("""
            {"op":"slug","operands":[{"op":"ref","reference":{"scope":"root","path":"/label"}}]}
            """);
        var def = Compile(source);
        using var form = new DefinitionFormModel(def.Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        form.EditValue(["gate"], "yes");
        form.EditValue(["label"], "North / BLUE");
        var review = form.ReviewSuggestion(DefinitionPath.Parse("/target"));
        var candidate = review.Candidates.Single();
        await Assert.That(candidate.RequiresMasking).IsTrue();
        await Assert.That(form.ReadTransferPreview(review, candidate.Id)).IsNull();
        await Assert.That(form.Snapshot().Values.ContainsKey("target")).IsFalse();
        await Assert.That(form.ApplyTransfer(review, [candidate.Id]).Succeeded).IsTrue();
        await Assert.That(form.Snapshot().Values["target"].ValueEquals("north-blue")).IsTrue();
        form.SetSecretEntryEnabled(enabled: false);
        await Assert.That(form.Snapshot().Values.ContainsKey("target")).IsFalse();
        await Assert.That(form.Snapshot().Values["label"].ValueEquals("North / BLUE")).IsTrue();
    }

}
