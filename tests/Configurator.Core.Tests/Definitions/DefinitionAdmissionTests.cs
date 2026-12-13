using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Core.Tests.Definitions;

internal sealed class DefinitionAdmissionTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SourceSelectionRejectsAmbiguityAndRuntimeAdmissionRejectsAuthoring(bool yaml)
    {
        Func<ReadOnlyMemory<byte>, Definition> select = yaml ? DefinitionSourceCodec.ParseYaml : DefinitionSourceCodec.ParseJson;
        Func<ReadOnlyMemory<byte>, Definition> runtime = yaml ? DefinitionCodec.ParseYaml : DefinitionCodec.ParseJson;
        byte[] source = Encoding.UTF8.GetBytes(DefinitionFixture.Json);
        Definition admitted = select(source);
        await Assert.That(runtime(admitted.CanonicalBytes).Digest).IsEqualTo(admitted.Digest);
        await Assert.That(select(admitted.CanonicalBytes).Digest).IsEqualTo(admitted.Digest);
        await Assert.That(() => runtime(source)).Throws<DefinitionException>();

        JsonObject ambiguous = JsonNode.Parse(admitted.CanonicalBytes.Span)!.AsObject();
        ambiguous["$schema"] = "urn:islamu:configurator:authoring:v0.0.1";
        byte[] mixed = Encoding.UTF8.GetBytes(ambiguous.ToJsonString());
        DefinitionException? error = null;
        try { _ = select(mixed); }
        catch (DefinitionException exception) { error = exception; }
        await Assert.That(error?.Code).IsEqualTo("source-discriminator");
        await Assert.That(() => runtime(mixed)).Throws<DefinitionException>();
    }

    [Test]
    public async Task TagsAreOrdinalAndNormalizeCanonicalIdentityWithoutChangingAnswers()
    {
        Definition first = DefinitionCodec.ParseJson(RuntimeWithTags("""["z-last","a-first"]"""));
        Definition second = DefinitionCodec.ParseJson(RuntimeWithTags("""["a-first","z-last"]"""));
        await Assert.That(first.Digest).IsEqualTo(second.Digest);
        await Assert.That(string.Join(",", first.Preparation.Configuration.Properties["service.name"].PresentationMetadata.Tags))
            .IsEqualTo("a-first,z-last");
        await Assert.That(DefinitionValidator.Validate(first.Preparation, DefinitionFixture.Answers()).IsReady).IsTrue();
    }

    [Test]
    [Arguments("""["upper-Case"]""")]
    [Arguments("""["same","same"]""")]
    [Arguments("""["bad--slug"]""")]
    [Arguments("""["bad\n"]""")]
    [Arguments("""[null]""")]
    public async Task MalformedTagsAreRejectedAtTheDeclaration(string tags)
    {
        DefinitionException? error = null;
        try { _ = DefinitionCodec.ParseJson(RuntimeWithTags(tags)); }
        catch (DefinitionException exception) { error = exception; }
        await Assert.That(error?.Code).IsEqualTo("tags-invalid");
        await Assert.That(error?.SchemaPath).IsEqualTo("/configuration/properties/service.name/x-configurator/tags");
    }

    private static byte[] RuntimeWithTags(string tags)
    {
        Definition baseline = DefinitionFixture.Parse();
        JsonObject runtime = JsonNode.Parse(baseline.CanonicalBytes.Span)!.AsObject();
        runtime["configuration"]!["properties"]!["service.name"]!["x-configurator"]!["tags"] = JsonNode.Parse(tags);
        runtime["requiredCapabilities"] = new JsonArray(baseline.Preparation.RequiredCapabilities.Append("presentation.tags")
            .Order(StringComparer.Ordinal).Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
        return Encoding.UTF8.GetBytes(runtime.ToJsonString());
    }

    [Test]
    [Arguments("iso-date", "schema.isoDate", "2000-02-29", "1900-02-29")]
    [Arguments("iso-datetime", "schema.isoDateTime", "2000-02-29T23:59:59.123456789-03:30", "2000-02-29T23:59:59")]
    [Arguments("iana-timezone", "schema.ianaTimezone", "US/Eastern", "us/eastern")]
    public async Task AdmittedCalendarAndZoneFormatsRejectInvalidAnswers(string format, string capability, string valid, string invalid)
    {
        Definition baseline = DefinitionFixture.Parse();
        JsonObject runtime = JsonNode.Parse(baseline.CanonicalBytes.Span)!.AsObject();
        runtime["configuration"]!["properties"]!["service.name"]!["format"] = format;
        runtime["requiredCapabilities"] = new JsonArray(runtime["requiredCapabilities"]!.AsArray()
            .Select(item => item!.GetValue<string>()).Append(capability).Order(StringComparer.Ordinal)
            .Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
        Definition admitted = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(runtime.ToJsonString()));
        foreach (string culture in new[] { "en-US", "ar-SA" })
        {
            CultureInfo previous = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                await Assert.That(Validate(valid).IsReady).IsTrue();
                DefinitionValidationResult rejected = Validate(invalid);
                await Assert.That(rejected.Diagnostics.Select(item => item.Code)).Contains("format-invalid");
                await Assert.That(rejected.IsReady).IsFalse();
                await Assert.That(string.Join("|", rejected.Diagnostics)).DoesNotContain(invalid);
            }
            finally { CultureInfo.CurrentCulture = previous; }
        }
        DefinitionValidationResult Validate(string value) => DefinitionValidator.Validate(admitted.Preparation,
            DefinitionFixture.Answers(new JsonObject { ["service.name"] = value }.ToJsonString()));
    }

    [Test]
    [Arguments("""{"startsWith":"svc-","endsWith":"-01"}""", "", "schema.literalAffixes")]
    [Arguments("""{"urlOptions":{"allowedSchemes":["https"],"noTrailingSlash":true}}""", "https-url", "schema.urlOptions")]
    public async Task RuntimeAdmitsAndAssertsLexicalExtensions(string metadata, string format, string capability)
    {
        Definition baseline = DefinitionFixture.Parse();
        await Assert.That(DefinitionValidator.Validate(baseline.Preparation, DefinitionFixture.Answers()).IsReady).IsTrue();
        JsonObject runtime = JsonNode.Parse(baseline.CanonicalBytes.Span)!.AsObject();
        JsonNode field = runtime["configuration"]!["properties"]!["service.name"]!;
        foreach (var member in JsonNode.Parse(metadata)!.AsObject())
            field["x-configurator"]![member.Key] = member.Value?.DeepClone();
        if (format.Length > 0) field["format"] = format;
        runtime["requiredCapabilities"] = new JsonArray(runtime["requiredCapabilities"]!.AsArray()
            .Select(item => item!.GetValue<string>()).Append(capability).Order(StringComparer.Ordinal)
            .Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());

        Definition? admitted = null;
        string? failure = null;
        try { admitted = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(runtime.ToJsonString())); }
        catch (DefinitionException exception) { failure = exception.Code; }
        await Assert.That(failure ?? "admitted").IsEqualTo("admitted");
        string rejected = format.Length == 0 ? """{"service.name":"other-01"}""" : """{"service.name":"https://test.example/path/"}""";
        string accepted = format.Length == 0 ? """{"service.name":"svc-app-01"}""" : """{"service.name":"https://test.example/path"}""";
        await Assert.That(DefinitionValidator.Validate(admitted!.Preparation, DefinitionFixture.Answers(rejected)).IsReady).IsFalse();
        await Assert.That(DefinitionValidator.Validate(admitted!.Preparation, DefinitionFixture.Answers(accepted)).IsReady).IsTrue();
    }

    [Test]
    public async Task NeutralDefinitionCanonicalIdentitySeparatesFamilyRevisionAndContent()
    {
        Definition first = DefinitionFixture.Parse();
        Definition reordered = DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(
            DefinitionFixture.Json.Replace(oldValue: "\"revision\":1", newValue: "\"revision\":1.0", StringComparison.Ordinal)));
        Definition revised = DefinitionFixture.Parse(DefinitionFixture.Json.Replace(
            oldValue: "\"revision\":1", newValue: "\"revision\":2", StringComparison.Ordinal));
        await Assert.That(first.FamilyId).IsEqualTo(revised.FamilyId);
        await Assert.That(first.Digest).IsEqualTo(reordered.Digest);
        await Assert.That(first.Digest == revised.Digest).IsFalse();
        await Assert.That(first.CanonicalBytes.Span.SequenceEqual(reordered.CanonicalBytes.Span)).IsTrue();
        await Assert.That(DefinitionCodec.ParseYaml(first.CanonicalBytes).Digest).IsEqualTo(first.Digest);
    }

    [Test]
    public async Task AdmissionRejectsDuplicateMembersUnknownVocabularyAndHostAuthority()
    {
        foreach (string invalid in new[]
        {
            DefinitionFixture.Json.Replace(oldValue: "\"revision\":1", newValue: "\"revision\":1,\"revision\":2", StringComparison.Ordinal),
            DefinitionFixture.Json.Replace(oldValue: "\"revision\":1", newValue: "\"revision\":1,\"Revision\":2", StringComparison.Ordinal),
            DefinitionFixture.Json.Replace(oldValue: "authoring:v0.0.1", newValue: "authoring:unsupported", StringComparison.Ordinal),
            DefinitionFixture.Json.Replace(oldValue: "\"$schema\":", newValue: "\"exec\":\"shell\",\"$schema\":", StringComparison.Ordinal),
            DefinitionFixture.Json.Replace(oldValue: "\"op\":\"copy\"", newValue: "\"op\":\"fetch\"", StringComparison.Ordinal),
            DefinitionFixture.Json.Replace(oldValue: "\"service.json\":", newValue: "\"../service.json\":", StringComparison.Ordinal),
            DefinitionFixture.Json.Replace(oldValue: "\"type\":\"string\"", newValue: "\"type\":\"string\",\"validator\":\"custom-code\"", StringComparison.Ordinal),
            DefinitionFixture.Json.Replace(oldValue: "\"op\":\"copy\",\"reference\":{\"scope\":\"root\",\"path\":\"/service.name\"}", newValue: "\"op\":\"index\"", StringComparison.Ordinal),
            DefinitionFixture.Json.Replace(oldValue: "\"detail\":\"advanced\"", newValue: "\"detail\":\"advanced\",\"applicableWhen\":{\"op\":\"exists\",\"reference\":{\"scope\":\"root\",\"path\":\"/service.name\"}}", StringComparison.Ordinal)
        })
            await Assert.That(() => DefinitionFixture.Parse(invalid)).Throws<DefinitionException>();
    }

    [Test]
    public async Task RegistryPinsExactContentAndRejectsConflictingRevisions()
    {
        Definition first = DefinitionFixture.Parse();
        Definition second = DefinitionFixture.Parse(DefinitionFixture.Json.Replace(
            oldValue: "\"revision\":1", newValue: "\"revision\":2", StringComparison.Ordinal));
        var registry = new DefinitionRegistry([first, second]);
        await Assert.That(() => registry.Resolve(first.FamilyId)).Throws<DefinitionException>();
        await Assert.That(registry.Resolve(first.FamilyId, "1.0").Digest).IsEqualTo(second.Digest);
        await Assert.That(registry.Resolve(first.FamilyId, "1.0", first.Digest).Digest).IsEqualTo(first.Digest);
        await Assert.That(() => registry.Resolve(first.FamilyId, "9.0")).Throws<DefinitionException>();
        Definition conflict = DefinitionFixture.Parse(DefinitionFixture.Json.Replace(
            oldValue: "\"publisher\":\"example\"", newValue: "\"publisher\":\"other\"", StringComparison.Ordinal));
        await Assert.That(() => new DefinitionRegistry([first, conflict])).Throws<DefinitionException>();
    }

    [Test]
    public async Task RegistryBoundsApplyBeforeDeduplicationAndSelection()
    {
        Definition first = DefinitionFixture.Parse();
        var registry = new DefinitionRegistry(Enumerable.Repeat(first, 4096));
        await Assert.That(registry.Definitions).HasSingleItem();
        await Assert.That(() => new DefinitionRegistry(Enumerable.Repeat(first, 4097))).Throws<DefinitionException>();
        await Assert.That(() => new DefinitionRegistry([first, null!])).Throws<DefinitionException>();

        Definition other = DefinitionFixture.Parse(DefinitionFixture.Json.Replace(
            oldValue: "\"revision\":1", newValue: "\"revision\":2", StringComparison.Ordinal));
        await Assert.That(() => registry.Resolve(first.FamilyId, digest: other.Digest)).Throws<DefinitionException>();
        await Assert.That(() => registry.Resolve(Guid.Empty)).Throws<DefinitionException>();
    }

    [Test]
    public async Task DefinitionsRejectSensitiveDefaultsAndClosedYamlViolations()
    {
        string secretDefault = DefinitionFixture.Json.Replace(oldValue: "\"minLength\":1", newValue: "\"default\":\"marker\",\"minLength\":1", StringComparison.Ordinal)
            .Replace(oldValue: "\"sensitivity\":\"public\"", newValue: "\"sensitivity\":\"secret\"", StringComparison.Ordinal);
        await Assert.That(() => DefinitionFixture.Parse(secretDefault)).Throws<DefinitionException>();
        foreach (string yaml in new[] { "a: &anchor value\nb: *anchor", "---\na: 1\n---\nb: 2", "a: !custom value" })
            await Assert.That(() => DefinitionCodec.ParseYaml(Encoding.UTF8.GetBytes(yaml)))
                .Throws<DefinitionException>();
        await Assert.That(() => DefinitionCodec.ParseJson(new byte[4_194_305]))
            .Throws<DefinitionException>();
    }
}

internal static class DefinitionFixture
{
    internal const string Json = """
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"69cdb122-41d2-4fab-9b82-7929a889c726","revision":1},
         "project":{"id":"example.service","name":"Example service","publisher":"example"},
         "applicationVersions":["1.0"],"entryPoints":["setup"],
         "configuration":{"type":"object","additionalProperties":false,"required":["service.name"],
          "x-configurator":{"sensitivity":"public"},
          "properties":{"service.name":{"type":"string","title":"Service name","minLength":1,"maxLength":80,
            "x-configurator":{"sensitivity":"public","detail":"advanced"}}}},
         "outputs":{"service.json":{"id":"config","format":"json","targetUpdateMode":"create",
          "restartRequirement":"process","projection":{"op":"object","members":{
            "name":{"op":"copy","reference":{"scope":"root","path":"/service.name"}}}}}}}
        """;

    internal static Definition Parse(string? json = null) =>
        DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(json ?? Json));

    internal static AnswerSnapshot Answers(string json = """{"service.name":"sample"}""", long revision = 7)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return new AnswerSnapshot(revision, document.RootElement.EnumerateObject()
            .ToDictionary(property => property.Name, property => property.Value.Clone(), StringComparer.Ordinal));
    }
}
