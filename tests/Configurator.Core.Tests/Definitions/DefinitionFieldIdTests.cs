namespace Configurator.Core.Tests.Definitions;

using System.Text.Json;
using Configurator.Core.Definitions;

internal sealed class DefinitionFieldIdTests
{
    [Test]
    public async Task DiagnosticLookupUsesCanonicalIdentityAndStaysWithItsValidationSnapshot()
    {
        var source = DefinitionPresentationAdmissionTests.OutputSelectorSource("a~/b");
        var definition = DefinitionAuthoringTests.Compile(source.ToJsonString()).Preparation;
        const string id = "f-d4f546b199897b7ad61bfe305857ca98b2c75d4c2d1cd132de2ed67a6287f9df";
        var invalid = DefinitionValidator.Validate(definition, DefinitionFixture.Answers("""{"a~/b":"other"}"""));
        var corrected = DefinitionValidator.Validate(definition, DefinitionFixture.Answers("""{"a~/b":"identity"}"""));

        await Assert.That(invalid.DiagnosticsForField(id).Single().Code).IsEqualTo("value-invalid");
        await Assert.That(invalid.DiagnosticsForField("a~/b")).IsEmpty();
        await Assert.That(invalid.DiagnosticsForField("/a~0~1b")).IsEmpty();
        await Assert.That(corrected.DiagnosticsForField(id)).IsEmpty();
        await Assert.That(invalid.DiagnosticsForField(id).Single().FieldId).IsEqualTo(id);
    }

    [Test]
    public async Task ImportConflictOnlyResolvesExactSchemaKeys()
    {
        var source = DefinitionPresentationAdmissionTests.OutputSelectorSource("a~/b");
        var definition = DefinitionAuthoringTests.Compile(source.ToJsonString()).Preparation;
        const string generated = "f-d4f546b199897b7ad61bfe305857ca98b2c75d4c2d1cd132de2ed67a6287f9df";

        var unknown = DefinitionImport.Conflict(definition, DefinitionPath.FromSegments([generated]));
        await Assert.That(unknown.Schema).IsNull();
        await Assert.That(unknown.Diagnostic).IsNull();
        var declared = DefinitionImport.Conflict(definition, DefinitionPath.FromSegments(["a~/b"]));
        await Assert.That(declared.Schema!.FieldId.ToString()).IsEqualTo(generated);
        await Assert.That(declared.Diagnostic!.FieldId).IsEqualTo(generated);
        await Assert.That(JsonSerializer.SerializeToElement(declared.Schema).GetProperty("FieldId").GetString())
            .IsEqualTo(generated);
    }

    [Test]
    public async Task EscapedRootKeepsOneIdentityAcrossAdmissionSectionsAndValidation()
    {
        var source = DefinitionPresentationAdmissionTests.OutputSelectorSource("a~/b");
        var definition = DefinitionAuthoringTests.Compile(source.ToJsonString()).Preparation;
        var validation = DefinitionValidator.Validate(definition, DefinitionFixture.Answers("{}"));
        var expected = DefinitionFieldId.Parse("f-d4f546b199897b7ad61bfe305857ca98b2c75d4c2d1cd132de2ed67a6287f9df");

        await Assert.That(definition.Fields.Single().Name).IsEqualTo("a~/b");
        await Assert.That(definition.Fields.Single().Id).IsEqualTo(expected);
        await Assert.That(definition.Presentation!.Sections.Single().Fields.Single()).IsEqualTo(expected);
        await Assert.That(validation.Fields.Single().Id).IsEqualTo(expected);
        await Assert.That(validation.FindField(expected)).IsSameReferenceAs(validation.Fields.Single());
    }

    [Test]
    public async Task DerivedIdsRetainTheirCanonicalSpellingAndRoundTrip()
    {
        foreach ((string name, string expected) in new (string, string)[]
        {
            ("service.port", "service.port"),
            ("F-reserved", "F-reserved"),
            (new string('A', 128), new string('A', 128)),
            ("/service/port", "f-c2f6c6f38546e78bf4ab07ff8d8ab7e5fc72c0fe1d2f3af3fdf5e75fb6685038"),
            ("a~/b", "f-d4f546b199897b7ad61bfe305857ca98b2c75d4c2d1cd132de2ed67a6287f9df"),
            ("f-reserved", "f-f462fd30c5037c3c9c03d85c25834a53d31e016c7cfb368a6a3ea49190d26eaa"),
            ("", "f-ba7c116a719fbc1950c5fc9755d3e9043d573f437756b13d5376fb65cc9dd0b5")
        })
        {
            DefinitionFieldId id = DefinitionProfile.FieldId(name);
            await Assert.That(id.ToString()).IsEqualTo(expected);
            await Assert.That(DefinitionFieldId.Parse(expected)).IsEqualTo(id);
            await Assert.That(DefinitionFieldId.TryParse(expected, out DefinitionFieldId? parsed)).IsTrue();
            await Assert.That(parsed == id).IsTrue();
            await Assert.That(JsonSerializer.Deserialize<DefinitionFieldId>(JsonSerializer.Serialize(id))).IsEqualTo(id);
        }
    }

    [Test]
    public async Task IdLookupIsOrdinalAndKeepsCaseDistinct()
    {
        var ids = new HashSet<DefinitionFieldId>
        {
            DefinitionProfile.FieldId("Port"),
            DefinitionProfile.FieldId("port")
        };

        await Assert.That(ids.Count).IsEqualTo(2);
        await Assert.That(ids.Contains(DefinitionFieldId.Parse("Port"))).IsTrue();
        await Assert.That(ids.Contains(DefinitionFieldId.Parse("port"))).IsTrue();
    }

    [Test]
    public async Task ParsingRejectsInvalidOrNoncanonicalIdentifiers()
    {
        foreach (string? invalid in new[]
        {
            null, "", " service.port", "service.port ", "9port", "café", "/service/port",
            new string('A', 129), "f-reserved", "f-" + new string('a', 63), "f-" + new string('a', 65),
            "f-" + new string('A', 64), "f-" + new string('g', 64)
        })
        {
            await Assert.That(DefinitionFieldId.TryParse(invalid, out DefinitionFieldId? parsed)).IsFalse();
            await Assert.That(parsed).IsNull();
            await Assert.That(() => DefinitionFieldId.Parse(invalid)).Throws<FormatException>();
            if (invalid is not null)
                await Assert.That(() => JsonSerializer.Deserialize<DefinitionFieldId>(JsonSerializer.Serialize(invalid)))
                    .Throws<JsonException>();
        }
        await Assert.That(() => JsonSerializer.Deserialize<DefinitionFieldId>("{}")).Throws<JsonException>();
    }
}
