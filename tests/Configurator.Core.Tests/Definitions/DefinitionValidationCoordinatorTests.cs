namespace Configurator.Core.Tests.Definitions;

using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

public sealed class DefinitionValidationCoordinatorTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task MissingVariantCredentialDoesNotHideOrderedMapEntryWarnings(bool draft)
    {
        JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
        source["configuration"]!["properties"]!["routes"] = JsonNode.Parse("""
            {"type":"object","x-configurator":{"sensitivity":"public"},"additionalProperties":{
             "type":"object","x-configurator":{"sensitivity":"public"},"oneOf":[
              {"type":"object","additionalProperties":false,"required":["kind","credential"],
               "x-configurator":{"sensitivity":"public","constraints":[
                {"id":"remote-availability","severity":"warning","assert":{"op":"equals",
                 "reference":{"scope":"item","path":"/available"},"value":true}}]},
               "properties":{"kind":{"type":"string","const":"remote","x-configurator":{"sensitivity":"public"}},
                "credential":{"type":"string","x-configurator":{"sensitivity":"secret"}},
                "available":{"type":"boolean","x-configurator":{"sensitivity":"public"}}}},
              {"type":"object","additionalProperties":false,"required":["kind"],
               "x-configurator":{"sensitivity":"public","constraints":[
                {"id":"local-availability","severity":"warning","assert":{"op":"equals",
                 "reference":{"scope":"item","path":"/available"},"value":true}}]},
               "properties":{"kind":{"type":"string","const":"local","x-configurator":{"sensitivity":"public"}},
                "available":{"type":"boolean","x-configurator":{"sensitivity":"public"}}}}]}}
            """);
        PreparationDefinition definition = DefinitionFixture.Parse(source.ToJsonString()).Preparation;
        AnswerSnapshot answers = DefinitionFixture.Answers("""
            {"service.name":"sample","routes":{
             "z/remote":{"kind":"remote","available":false},
             "a~local":{"kind":"local","available":false}}}
            """, revision: 42);

        DefinitionValidationResult result = draft ? DefinitionValidator.ValidateDraft(definition, answers)
            : DefinitionValidator.Validate(definition, answers);

        // Relationships settle in canonical map order before the missing-required witness is emitted.
        (string, string, string, string, DefinitionDiagnosticSeverity, DefinitionCorrectionLocation?)[] warnings =
        [
            ("constraint-failed", "routes", "@entry/0", "local-availability", DefinitionDiagnosticSeverity.Warning,
                new(42, [DefinitionLocationSegment.MapEntry(0)])),
            ("constraint-failed", "routes", "@entry/1", "remote-availability", DefinitionDiagnosticSeverity.Warning,
                new(42, [DefinitionLocationSegment.MapEntry(1)]))
        ];
        (string, string, string, string, DefinitionDiagnosticSeverity, DefinitionCorrectionLocation?)[] expected = draft
            ? warnings
            : [.. warnings, ("value-required", "routes", "@entry/1/credential", "", DefinitionDiagnosticSeverity.Error,
                new(42, [DefinitionLocationSegment.MapEntry(1), DefinitionLocationSegment.Property("credential")]))];
        var actual = result.Diagnostics.Select(diagnostic => (diagnostic.Code, diagnostic.FieldId,
            string.Join('/', diagnostic.RelativePath), diagnostic.ConstraintId ?? "", diagnostic.Severity, diagnostic.Location)).ToArray();

        await Assert.That(actual.SequenceEqual(expected)).IsTrue().Because(string.Join(", ", actual.AsEnumerable()));
        await Assert.That(result.IsReady).IsEqualTo(draft);
        if (draft)
            await Assert.That(result.IsPathUndecided(DefinitionPath.Parse("/routes/z~1remote/credential"))).IsTrue();
        await Assert.That(result.IsPathUndecided(DefinitionPath.Parse("/routes/z~1remote/available"))).IsFalse();
        await Assert.That(result.IsPathUndecided(DefinitionPath.Parse("/routes/a~0local"))).IsFalse();
    }
}
