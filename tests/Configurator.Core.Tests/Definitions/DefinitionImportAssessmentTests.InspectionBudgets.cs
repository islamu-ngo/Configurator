namespace Configurator.Core.Tests.Definitions;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

internal sealed partial class DefinitionImportAssessmentTests
{
    [Test]
    public async Task ActualEventEnvironmentCompilationStaysWithinTheExistingInspectionBudget()
    {
        using Stream source = typeof(DefinitionImportAssessmentTests).Assembly.GetManifestResourceStream("EventDefinition")!;
        using var bytes = new MemoryStream();
        await source.CopyToAsync(bytes).ConfigureAwait(continueOnCapturedContext: false);
        Definition definition = DefinitionCodec.ParseJson(bytes.ToArray());
        AnswerSnapshot context = DefinitionFixture.Answers("""{"operation":"environment","deployment":{"recipe":"separate-images","scope":"blazor"},"authentication":{"credentialAuthority":"local","atproto":{"enabled":false}},"secrets":{"provider":"Environment"}}""");
        DefinitionImportCapability capability = DefinitionImport.GetCapability(definition.Preparation, "environment-blazor", context);
        Console.WriteLine($"COMPARISON_PROJECTION family={definition.FamilyId:D} digest={definition.Digest.Value} code={capability.Code}");
        await Assert.That(capability.StrictAutofillSupported).IsTrue().Because(capability.Code);
        using var assessment = DefinitionImport.Inspect(definition, "environment-blazor",
            "API_ENDPOINT=https://comparison.synthetic.example\nPUBLIC_BASE_URL=https://comparison.synthetic.example\n"u8.ToArray(), context);
        await Assert.That(assessment.Report.ExecutionCompleted).IsTrue();
        await Assert.That(assessment.Report.InverseNodes).IsLessThanOrEqualTo(65_536);
        await Assert.That(assessment.Report.WorkUnits).IsLessThanOrEqualTo(131_072);
    }

    [Test]
    public async Task CompleteThreeThousandFindingInventoryIsNotDisplayTruncation()
    {
        Definition definition = Definition(properties: """{"items":{"type":"array","items":{"type":"integer"}}}""",
            members: """{"items":{"op":"copy","reference":{"scope":"root","path":"/items"}}}""");
        string input = JsonSerializer.Serialize(new { items = Enumerable.Repeat("private-sentinel", 3000).ToArray() });
        using var assessment = Inspect(definition, input);
        await Assert.That(assessment.Report.InventoryComplete).IsTrue();
        await Assert.That(assessment.Report.Findings.Count(f => f.Kind == DefinitionImportFindingKind.InvalidSuppliedValue)).IsEqualTo(3000);
        await Assert.That(assessment.Report.TotalFindingCount).IsEqualTo(assessment.Report.RetainedFindingCount);
        await Assert.That(assessment.Report.Findings[^1].Schema!.RelativePath.Count).IsEqualTo(0);
        await Assert.That(assessment.Report.Findings[^1].Source!.Ordinals[^1]).IsEqualTo(2999);
        await Assert.That(JsonSerializer.Serialize(assessment.Report)).DoesNotContain("private-sentinel");
    }

    [Test]
    public async Task RetentionStopKeepsKnownBlockersAndReportsOnlyALowerBound()
    {
        Definition definition = Definition(properties: """
            {"a":{"type":"array","items":{"type":"integer"}},"b":{"type":"array","items":{"type":"integer"}}}
            """, members: """
            {"a":{"op":"copy","reference":{"scope":"root","path":"/a"}},"b":{"op":"copy","reference":{"scope":"root","path":"/b"}}}
            """);
        using var assessment = Inspect(definition, JsonSerializer.Serialize(new
        {
            a = Enumerable.Repeat("invalid", 2500).ToArray(),
            b = Enumerable.Repeat("invalid", 2500).ToArray()
        }));
        await Assert.That(assessment.Report.Compatibility).IsEqualTo(DefinitionImportCompatibility.ChangesRequired);
        await Assert.That(assessment.Report.InventoryComplete).IsFalse();
        await Assert.That(assessment.Report.CoverageComplete).IsFalse();
        await Assert.That(assessment.Report.TotalFindingCount).IsNull();
        await Assert.That(assessment.Report.RetainedFindingCount).IsEqualTo(4096);
        await Assert.That(assessment.Report.AutofillEligible).IsFalse();
        await Assert.That(assessment.AssessAutofill(Empty()).Answers).IsNull();
    }

    [Test]
    public async Task CombinedTraversalStopDoesNotEraseAnAlreadyObservedInvalidValue()
    {
        var properties = new JsonObject();
        for (int index = 0; index < 8; index++) properties["p" + index] = JsonNode.Parse("""{"type":"integer"}""");
        var source = Source(properties: """{"rows":{"type":"array","items":{"type":"object","additionalProperties":false,"properties":{}}}}""",
            members: """{"rows":{"op":"copy","reference":{"scope":"root","path":"/rows"}}}""");
        source["configuration"]!["properties"]!["rows"]!["items"]!["properties"] = properties;
        var rows = new JsonArray();
        for (int index = 0; index < 4096; index++)
        {
            var row = new JsonObject();
            for (int property = 0; property < 8; property++) row["p" + property] = 1;
            if (index == 0) row["p0"] = "private-invalid";
            rows.Add(row);
        }
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        byte[] input = System.Text.Encoding.UTF8.GetBytes(new JsonObject { ["rows"] = rows }.ToJsonString());
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        using var assessment = DefinitionImport.Inspect(definition, "config", input);
        double milliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Console.WriteLine(FormattableString.Invariant(
            $"COMPARISON_METRIC cohort=maximum-repeated inputBytes={input.Length} allocatedBytes={allocated} elapsedMs={milliseconds:F3} work={assessment.Report.WorkUnits} inverse={assessment.Report.InverseNodes} validation={assessment.Report.ValidationNodes}"));
        await Assert.That(assessment.Report.Compatibility).IsEqualTo(DefinitionImportCompatibility.ChangesRequired);
        await Assert.That(assessment.Report.InventoryComplete).IsFalse();
        await Assert.That(assessment.Report.WorkUnits).IsLessThanOrEqualTo(131_072);
        await Assert.That(assessment.Report.InverseNodes).IsLessThanOrEqualTo(65_536);
        await Assert.That(assessment.Report.ValidationNodes).IsLessThanOrEqualTo(65_536);
    }

    [Test]
    public async Task ProvedMissingRequiredSurvivesALaterEnumBudgetStop()
    {
        JsonNode source = Source(properties: """
            {"absent":{"type":"integer"},"items":{"type":"array","items":{"type":"string"}}}
            """, members: """
            {"absent":{"op":"copy","reference":{"scope":"root","path":"/absent"}},
             "items":{"op":"copy","reference":{"scope":"root","path":"/items"}}}
            """);
        source["configuration"]!["required"] = new JsonArray("absent");
        var choices = new JsonArray();
        for (int index = 0; index < 64; index++) choices.Add("choice-" + index);
        source["configuration"]!["properties"]!["items"]!["items"]!["enum"] = choices;
        using var assessment = Inspect(DefinitionFixture.Parse(source.ToJsonString()),
            JsonSerializer.Serialize(new { items = Enumerable.Repeat("choice-63", 4096).ToArray() }));

        await Assert.That(assessment.Report.InventoryComplete).IsFalse();
        await Assert.That(assessment.Report.Compatibility).IsEqualTo(DefinitionImportCompatibility.ChangesRequired);
        await Assert.That(assessment.Report.Findings.Any(finding =>
            finding.Kind == DefinitionImportFindingKind.MissingRequired && finding.Schema?.FieldId.ToString() == "absent")).IsTrue();
        await Assert.That(assessment.AssessAutofill(Empty()).Succeeded).IsFalse();
    }

    [Test]
    public async Task RepeatedEnumComparisonsConsumeTheCombinedTraversalBudget()
    {
        JsonNode source = Source(properties: """{"items":{"type":"array","items":{"type":"string"}}}""",
            members: """{"items":{"op":"copy","reference":{"scope":"root","path":"/items"}}}""");
        var choices = new JsonArray();
        for (int index = 0; index < 64; index++) choices.Add("choice-" + index);
        source["configuration"]!["properties"]!["items"]!["items"]!["enum"] = choices;
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        using var assessment = Inspect(definition,
            JsonSerializer.Serialize(new { items = Enumerable.Repeat("choice-63", 4096).ToArray() }));

        await Assert.That(assessment.Report.InventoryComplete).IsFalse();
        await Assert.That(assessment.Report.Compatibility).IsEqualTo(DefinitionImportCompatibility.Incomplete);
        await Assert.That(assessment.Report.AutofillEligible).IsFalse();
        await Assert.That(assessment.Report.WorkUnits).IsLessThanOrEqualTo(131_072);
    }
}
