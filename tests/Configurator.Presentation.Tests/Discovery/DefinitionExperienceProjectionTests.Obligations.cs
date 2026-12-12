namespace Configurator.Presentation.Tests;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

internal sealed partial class DefinitionExperienceProjectionTests
{
    [Test]
    public async Task ControllerDiscoverySeparatesExactNamesFromGeneratedIdentifiers()
    {
        string alias = DefinitionProfile.FieldId("other flag").ToString();
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        source["configuration"] = JsonNode.Parse($$$$$$"""
        {"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
          "other flag":{"type":"boolean","x-configurator":{"sensitivity":"public","initialValue":true}},
          "{{{{{{alias}}}}}}":{"type":"boolean","x-configurator":{"sensitivity":"public","initialValue":false}},
          "port":{"type":"integer","x-configurator":{"sensitivity":"public",
            "applicableWhen":{"op":"equals","reference":{"scope":"root","path":"/{{{{{{alias}}}}}}"},"value":true}}}}}
        """);
        source["artifacts"]![0]!["projection"] = JsonNode.Parse("""{"op":"literal","value":{}}""");
        source["requiredCapabilities"] = JsonNode.Parse("""
        ["predicate.root","projection.literal","schema.boolean","schema.integer","schema.object","values.initial"]
        """);
        using var form = new DefinitionFormModel(DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        var port = form.Projection.Entries.Single(entry => entry.FieldId == "port");
        await Assert.That(port.IsActive).IsFalse();
        string controller = port.ActiveControllerFields.Single();
        await Assert.That(form.GetFieldEditor(controller).Input.Definition.Name).IsEqualTo(alias);
        await Assert.That(form.Projection.IsFieldVisible("f-malformed")).IsFalse();
        await Assert.That(form.GetRootFieldPath("f-malformed").Single()).IsEqualTo("f-malformed");
    }

    [Test]
    public async Task InvalidSecretDraftIsNotCountedAsDeferredWork()
    {
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        source["configuration"] = JsonNode.Parse("""
        {"type":"object","additionalProperties":false,"required":["private_number"],
         "x-configurator":{"sensitivity":"public"},"properties":{
          "private_number":{"type":"integer","title":"Private number","x-configurator":{"sensitivity":"secret","detail":"standard"}}}}
        """);
        source["artifacts"]![0]!["projection"] = JsonNode.Parse("""{"op":"literal","value":{}}""");
        source["requiredCapabilities"] = JsonNode.Parse("""["projection.literal","schema.integer","schema.object"]""");
        using var form = new DefinitionFormModel(
            DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation,
            DefinitionSessionPrivacy.BrowserSecretsEnabled);
        form.EditValue(["private_number"], "synthetic-malformed-number");

        await Assert.That(form.Projection.Progress.Invalid).IsEqualTo(1);
        await Assert.That(form.Projection.Progress.Missing).IsEqualTo(0);
        await Assert.That(form.Projection.Progress.Deferred).IsEqualTo(0);
        await Assert.That(form.Projection.Progress.Ready).IsEqualTo(0);
    }

    [Test]
    public async Task MissingRequiredSecretContainerIsNotADeferredLeaf()
    {
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        source["configuration"] = JsonNode.Parse("""
        {"type":"object","additionalProperties":false,"required":["keys"],
         "x-configurator":{"sensitivity":"public"},"properties":{
          "keys":{"type":"array","items":{"type":"string","x-configurator":{"sensitivity":"secret"}},"minItems":1,
            "title":"Keys","x-configurator":{"sensitivity":"secret","detail":"standard"}}}}
        """);
        source["artifacts"]![0]!["projection"] = JsonNode.Parse("""{"op":"literal","value":{}}""");
        source["requiredCapabilities"] = JsonNode.Parse("""
        ["projection.literal","schema.array","schema.bounds","schema.object","schema.string"]
        """);
        using var form = new DefinitionFormModel(
            DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation,
            DefinitionSessionPrivacy.BrowserNoSecrets);

        await Assert.That(form.Projection.Progress.Required).IsEqualTo(1);
        await Assert.That(form.Projection.Progress.Missing).IsEqualTo(1);
        await Assert.That(form.Projection.Progress.Deferred).IsEqualTo(0);
    }

    [Test]
    public async Task ListCardinalityAndActualRequiredRowsRecomputeIndependentObligations()
    {
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        source["configuration"] = JsonNode.Parse("""
        {"type":"object","additionalProperties":false,"required":["rows"],
         "x-configurator":{"sensitivity":"public"},"properties":{
          "rows":{"type":"array","minItems":1,"title":"Rows","x-configurator":{"sensitivity":"public","detail":"advanced"},
            "items":{"type":"object","additionalProperties":false,"required":["enabled"],
              "x-configurator":{"sensitivity":"public"},"properties":{
                "enabled":{"type":"boolean","title":"Enabled","x-configurator":{"sensitivity":"public","detail":"standard"}}}}}}}
        """);
        source["artifacts"]![0]!["projection"] = JsonNode.Parse("""{"op":"literal","value":{}}""");
        source["requiredCapabilities"] = JsonNode.Parse("""
        ["projection.literal","schema.array","schema.boolean","schema.bounds","schema.object"]
        """);
        using var form = new DefinitionFormModel(
            DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        await Assert.That(form.Projection.Progress.Required).IsEqualTo(1);
        await Assert.That(form.Projection.Progress.Ready).IsEqualTo(0);
        form.AddListItem(["rows"]);
        await Assert.That(form.Projection.Progress.Required).IsEqualTo(2);
        await Assert.That(form.Projection.Progress.Ready).IsEqualTo(1);
        form.EditValue(["rows", "0", "enabled"], "false");
        await Assert.That(form.Projection.Progress.Ready).IsEqualTo(2);
        form.RemoveListItem(["rows"], 0);
        await Assert.That(form.Projection.Progress.Required).IsEqualTo(1);
        await Assert.That(form.Projection.Progress.Ready).IsEqualTo(0);
    }

    [Test]
    public async Task InactiveInvalidDraftDoesNotBlockActiveConfiguration()
    {
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        source["configuration"]!["properties"]!["token"]!["type"] = "integer";
        source["configuration"]!["properties"]!["token"]!["x-configurator"]!["sensitivity"] = "public";
        source["configuration"]!["properties"]!["token"]!["x-configurator"]!["applicableWhen"] =
            JsonNode.Parse("""{"op":"equals","reference":{"scope":"root","path":"/enabled"},"value":true}""");
        source["requiredCapabilities"] = JsonNode.Parse("""
        ["predicate.root","projection.copy","projection.object","schema.boolean","schema.integer","schema.object"]
        """);
        using var form = new DefinitionFormModel(
            DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        form.EditValue(["enabled"], "true");
        form.EditValue(["token"], "invalid-number");
        await Assert.That(form.HasInputErrors).IsTrue();

        form.EditValue(["enabled"], "false");

        await Assert.That(form.HasInputErrors).IsFalse();
        await Assert.That(form.Validate().IsReady).IsTrue();
    }

    [Test]
    public async Task ProgressCountsRequiredAnswersAndAcceptsExplicitFalse()
    {
        using var form = new DefinitionFormModel(Definition().Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        await Assert.That(form.Projection.Progress.Required).IsEqualTo(1);
        await Assert.That(form.Projection.Progress.Ready).IsEqualTo(0);
        await Assert.That(form.Projection.Progress.Missing).IsEqualTo(1);

        form.EditValue(["enabled"], "false");

        await Assert.That(form.Projection.Progress.Required).IsEqualTo(1);
        await Assert.That(form.Projection.Progress.Ready).IsEqualTo(1);
        await Assert.That(form.Projection.Progress.Percent).IsEqualTo(100);
    }

    [Test]
    public async Task RequiredObjectDoesNotCountItsRequiredChildrenTwice()
    {
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        source["configuration"] = JsonNode.Parse("""
        {"type":"object","additionalProperties":false,"required":["settings"],
         "x-configurator":{"sensitivity":"public"},"properties":{
          "settings":{"type":"object","title":"Settings","additionalProperties":false,"required":["name","port"],
            "x-configurator":{"sensitivity":"public","detail":"basic"},"properties":{
              "name":{"type":"string","title":"Name","x-configurator":{"sensitivity":"public","detail":"standard"}},
              "port":{"type":"integer","title":"Port","x-configurator":{"sensitivity":"public","detail":"standard"}}}}}}
        """);
        source["artifacts"]![0]!["projection"] = JsonNode.Parse("""{"op":"literal","value":{}}""");
        source["requiredCapabilities"] = JsonNode.Parse("""["projection.literal","schema.integer","schema.object","schema.string"]""");
        using var form = new DefinitionFormModel(
            DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        form.SetValue(["settings"], JsonSerializer.SerializeToElement(new { name = "configured" }));

        await Assert.That(form.Projection.Progress.Required).IsEqualTo(2);
        await Assert.That(form.Projection.Progress.Ready).IsEqualTo(1);
        await Assert.That(form.Projection.Progress.Missing).IsEqualTo(1);
    }

    [Test]
    public async Task NoRequiredAnswersHaveNoPercentageButInvalidOptionalDraftStillBlocks()
    {
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        source["configuration"]!.AsObject().Remove("required");
        source["configuration"]!["properties"]!["enabled"]!["type"] = "integer";
        source["requiredCapabilities"] = JsonNode.Parse("""
        ["projection.copy","projection.object","schema.integer","schema.object","schema.string"]
        """);
        using var form = new DefinitionFormModel(
            DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
        form.EditValue(["enabled"], "invalid-number");

        await Assert.That(form.Projection.Progress.Required).IsEqualTo(0);
        await Assert.That(form.Projection.Progress.Percent).IsNull();
        await Assert.That(form.Projection.Progress.Invalid).IsEqualTo(1);
        await Assert.That(form.HasInputErrors).IsTrue();
    }
}
