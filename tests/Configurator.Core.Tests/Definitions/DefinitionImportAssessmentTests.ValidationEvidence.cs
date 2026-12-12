namespace Configurator.Core.Tests.Definitions;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

internal sealed partial class DefinitionImportAssessmentTests
{
    [Test]
    public async Task MissingRepresentedRequiredValueDoesNotUseInitialization()
    {
        Definition definition = Definition(properties: """
            {"name":{"type":"string","x-configurator":{"sensitivity":"public","initialValue":"new"}}}
            """, members: """{"name":{"op":"copy","reference":{"scope":"root","path":"/name"}}}""", @required: """["name"]""");
        using var assessment = Inspect(definition, "{}");
        await Assert.That(assessment.Report.Compatibility).IsEqualTo(DefinitionImportCompatibility.ChangesRequired);
        await Assert.That(assessment.Report.Findings.Any(f => f.Kind == DefinitionImportFindingKind.MissingRequired &&
            f.Schema?.FieldId.ToString() == "name")).IsTrue();
        await Assert.That(assessment.Report.AutofillEligible).IsTrue();
    }

    [Test]
    [Arguments(false, "{}", DefinitionImportCompatibility.Incomplete)]
    [Arguments(true, "{}", DefinitionImportCompatibility.Compatible)]
    [Arguments(true, """{"tls":false}""", DefinitionImportCompatibility.Compatible)]
    [Arguments(true, """{"tls":"private-invalid-controller"}""", DefinitionImportCompatibility.ChangesRequired)]
    [Arguments(true, """{"tls":true}""", DefinitionImportCompatibility.ChangesRequired)]
    public async Task TlsControllerEvidenceCannotInventAbsence(bool mapped, string input, DefinitionImportCompatibility expected)
    {
        string members = mapped
            ? """{"tls":{"op":"copy","reference":{"scope":"root","path":"/tls"}},"cert":{"op":"copy","reference":{"scope":"root","path":"/cert"}}}"""
            : """{"cert":{"op":"copy","reference":{"scope":"root","path":"/cert"}}}""";
        Definition definition = Definition(properties: """
            {"tls":{"type":"boolean"},"cert":{"type":"string","x-configurator":{"sensitivity":"secret",
              "applicableWhen":{"op":"equals","reference":{"scope":"root","path":"/tls"},"value":true}}}}
            """, members: members, @required: """["cert"]""");
        using var assessment = Inspect(definition, input);
        await Assert.That(assessment.Report.Compatibility).IsEqualTo(expected);
        if (!mapped)
        {
            await Assert.That(assessment.Report.CoverageComplete).IsFalse();
            await Assert.That(assessment.Report.Findings.Any(f => f.Kind == DefinitionImportFindingKind.Unassessed)).IsTrue();
        }
        await Assert.That(JsonSerializer.Serialize(assessment)).DoesNotContain("private-invalid-controller");
    }

    [Test]
    [Arguments(true, """{"control":"private-invalid-controller"}""", false, true)]
    [Arguments(true, "{}", false, false)]
    [Arguments(false, "{}", false, true)]
    [Arguments(true, """{"control":false}""", true, false)]
    [Arguments(true, """{"control":true}""", true, false)]
    public async Task RootDependencyRequiresObservedValidController(
        bool mapped, string input, bool missing, bool unassessed)
    {
        JsonNode source = Source(properties: """{"control":{"type":"boolean"},"dependent":{"type":"integer"}}""",
            members: """{"dependent":{"op":"copy","reference":{"scope":"root","path":"/dependent"}}}""");
        source["configuration"]!["dependentRequired"] =
            JsonNode.Parse("""{"control":["dependent"]}""");
        if (mapped)
            source["outputs"]!["config.json"]!["projection"] =
                JsonNode.Parse("""{"op":"copy","reference":{"scope":"root","path":""}}""");
        using var assessment = Inspect(DefinitionFixture.Parse(source.ToJsonString()), input);
        await Assert.That(assessment.Report.Findings.Any(f =>
            f.Schema?.FieldId.ToString() == "dependent" && f.Kind == DefinitionImportFindingKind.MissingRequired))
            .IsEqualTo(missing);
        await Assert.That(assessment.Report.Findings.Any(f =>
            f.Schema?.FieldId.ToString() == "dependent" && f.Kind == DefinitionImportFindingKind.Unassessed))
            .IsEqualTo(unassessed);
        if (input.Contains("private-invalid-controller", StringComparison.Ordinal))
            await Assert.That(assessment.Report.Findings.Any(f =>
                f.Schema?.FieldId.ToString() == "control" && f.Kind == DefinitionImportFindingKind.InvalidSuppliedValue))
                .IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task PropertyGuardDistinguishesKnownAbsenceFromNonObservation(bool mapped)
    {
        var source = Source(properties: """{"mode":{"type":"string"},"cert":{"type":"string"}}""",
            members: mapped ? """{"mode":{"op":"copy","reference":{"scope":"root","path":"/mode"}},"cert":{"op":"copy","reference":{"scope":"root","path":"/cert"}}}"""
                : """{"cert":{"op":"copy","reference":{"scope":"root","path":"/cert"}}}""");
        source["configuration"]!["if"] = JsonNode.Parse("""{"properties":{"mode":{"const":"secure"}}}""");
        source["configuration"]!["then"] = JsonNode.Parse("""{"required":["cert"]}""");
        using var assessment = Inspect(DefinitionFixture.Parse(source.ToJsonString()), "{}");
        await Assert.That(assessment.Report.Compatibility).IsEqualTo(mapped
            ? DefinitionImportCompatibility.ChangesRequired : DefinitionImportCompatibility.Incomplete);
        await Assert.That(assessment.Report.Findings.Any(f => f.Kind == DefinitionImportFindingKind.MissingRequired))
            .IsEqualTo(mapped);
    }

    [Test]
    public async Task PartialChildrenDoNotProveCardinalityOrUnrepresentedRequiredAbsence()
    {
        Definition definition = Definition(properties: """
            {"options":{"type":"object","additionalProperties":false,"minProperties":2,"required":["hidden"],
              "properties":{"visible":{"type":"integer"},"hidden":{"type":"string"}}}}
            """, members: """{"x":{"op":"copy","reference":{"scope":"root","path":"/options/visible"}}}""");
        using var assessment = Inspect(definition, """{"x":7}""");
        await Assert.That(assessment.Report.Compatibility).IsEqualTo(DefinitionImportCompatibility.Incomplete);
        await Assert.That(assessment.Report.Findings.Any(f => f.Kind == DefinitionImportFindingKind.MissingRequired ||
            f.Kind == DefinitionImportFindingKind.InvalidSuppliedValue)).IsFalse();
        await Assert.That(assessment.Report.AutofillEligible).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task PartialRootCountsCannotClaimCompatibleOrHideAProvedMaximumViolation(bool exceeds)
    {
        JsonNode source = Source(properties: """{"a":{"type":"integer"},"b":{"type":"integer"},"c":{"type":"integer"}}""",
            members: """{"a":{"op":"copy","reference":{"scope":"root","path":"/a"}},"b":{"op":"copy","reference":{"scope":"root","path":"/b"}}}""");
        source["configuration"]!["maxProperties"] = 1;
        using var assessment = Inspect(DefinitionFixture.Parse(source.ToJsonString()),
            exceeds ? """{"a":1,"b":2}""" : """{"a":1}""");

        await Assert.That(assessment.Report.CoverageComplete).IsFalse();
        await Assert.That(assessment.Report.Compatibility).IsEqualTo(exceeds
            ? DefinitionImportCompatibility.ChangesRequired : DefinitionImportCompatibility.Incomplete);
        await Assert.That(assessment.Report.Findings.Any(finding =>
            finding.Kind == DefinitionImportFindingKind.InvalidSuppliedValue)).IsEqualTo(exceeds);
    }

    [Test]
    public async Task InvalidVariantCannotActivateARequiredDependentByExistence()
    {
        JsonNode source = Source(properties: """
            {"control":{"type":"object","x-configurator":{"sensitivity":"public"},"oneOf":[
              {"type":"object","additionalProperties":false,"required":["kind"],"x-configurator":{"sensitivity":"public"},"properties":{
                "kind":{"type":"string","const":"first","x-configurator":{"sensitivity":"public"}}}},
              {"type":"object","additionalProperties":false,"required":["kind"],"x-configurator":{"sensitivity":"public"},"properties":{
                "kind":{"type":"string","const":"second","x-configurator":{"sensitivity":"public"}}}}
            ]},
            "dependent":{"type":"integer","x-configurator":{"applicableWhen":{
              "op":"exists","reference":{"scope":"root","path":"/control"}}}}}
            """, members: """
            {"control":{"op":"copy","reference":{"scope":"root","path":"/control"}},
             "dependent":{"op":"copy","reference":{"scope":"root","path":"/dependent"}}}
            """);
        source["configuration"]!["required"] = new JsonArray("dependent");
        using var assessment = Inspect(DefinitionFixture.Parse(source.ToJsonString()),
            """{"control":{"kind":"private-invalid-variant"}}""");

        await Assert.That(assessment.Report.Findings.Any(finding =>
            finding.Kind == DefinitionImportFindingKind.InvalidSuppliedValue)).IsTrue();
        await Assert.That(assessment.Report.Findings.Any(finding =>
            finding.Kind == DefinitionImportFindingKind.MissingRequired)).IsFalse();
        await Assert.That(assessment.Report.Findings.Any(finding =>
            finding.Kind == DefinitionImportFindingKind.Unassessed)).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task InvalidMixedMapEntriesKeepDistinctSafeSourceOrdinals(bool root)
    {
        JsonNode source = Source(properties: """
            {"map":{"type":"object","properties":{"declared":{"type":"string"}},
              "additionalProperties":{"type":"integer"}}}
            """, members: """{"map":{"op":"copy","reference":{"scope":"root","path":"/map"}}}""");
        if (root)
        {
            source["configuration"] = source["configuration"]!["properties"]!["map"]!.DeepClone();
            source["outputs"]!["config.json"]!["projection"] = JsonNode.Parse("""
                {"op":"copy","reference":{"scope":"root","path":""}}
                """);
        }
        using var assessment = Inspect(DefinitionFixture.Parse(source.ToJsonString()), root
            ? """{"declared":"public-metadata","private-z":"invalid","private-a":"invalid"}"""
            : """{"map":{"declared":"public-metadata","private-z":"invalid","private-a":"invalid"}}""");
        DefinitionImportFinding[] findings = assessment.Report.Findings.Where(finding =>
            finding.Kind == DefinitionImportFindingKind.InvalidSuppliedValue).ToArray();

        await Assert.That(findings.Length).IsEqualTo(2);
        await Assert.That(findings[0].Source!.Ordinals.SequenceEqual(root ? [1] : [0, 1])).IsTrue();
        await Assert.That(findings[1].Source!.Ordinals.SequenceEqual(root ? [2] : [0, 2])).IsTrue();
        await Assert.That(findings.All(finding => root
            ? finding.Schema is null : finding.Schema?.FieldId.ToString() == "map" && finding.Schema.RelativePath.Count == 0)).IsTrue();
        await Assert.That(JsonSerializer.Serialize(assessment.Report)).DoesNotContain("private-");
    }

    [Test]
    public async Task MissingOptionalContainerIsNotCreatedByProjectedInitializedDescendants()
    {
        Definition definition = Definition(properties: """
            {"options":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
              "name":{"type":"string","x-configurator":{"sensitivity":"public","initialValue":"new"}}}}}
            """, members: """{"name":{"op":"copy","reference":{"scope":"root","path":"/options/name"}}}""");
        using var assessment = Inspect(definition, "{}");
        await Assert.That(assessment.Report.Findings.Any(f => f.Kind == DefinitionImportFindingKind.MissingRequired)).IsFalse();
        await Assert.That(assessment.AssessAutofill(Empty()).Answers!.Values.ContainsKey("options")).IsFalse();
    }

    [Test]
    public async Task NestedObservationDoesNotMakeAnUnrepresentedSiblingControllerFalse()
    {
        Definition definition = Definition(properties: """
            {"options":{"type":"object","additionalProperties":false,"properties":{"tls":{"type":"boolean"},"name":{"type":"string"}}},
             "cert":{"type":"string","x-configurator":{"applicableWhen":{
               "op":"not","operands":[{"op":"equals","reference":{"scope":"root","path":"/options/tls"},"value":false}]}}}}
            """, members: """
            {"name":{"op":"copy","reference":{"scope":"root","path":"/options/name"}},
             "cert":{"op":"copy","reference":{"scope":"root","path":"/cert"}}}
            """, @required: """["cert"]""");
        using var assessment = Inspect(definition, """{"name":"example"}""");
        await Assert.That(assessment.Report.Compatibility).IsEqualTo(DefinitionImportCompatibility.Incomplete);
        await Assert.That(assessment.Report.Findings.Any(f => f.Schema?.FieldId.ToString() == "cert" &&
            f.Kind == DefinitionImportFindingKind.Unassessed)).IsTrue();
        await Assert.That(assessment.Report.Findings.Any(f => f.Kind == DefinitionImportFindingKind.MissingRequired)).IsFalse();
    }
}
