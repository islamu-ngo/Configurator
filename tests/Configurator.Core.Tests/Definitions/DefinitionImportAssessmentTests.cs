namespace Configurator.Core.Tests.Definitions;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

internal sealed partial class DefinitionImportAssessmentTests
{
    [Test]
    public async Task AssessRejectsNullCurrentSnapshotForMergeableInput()
    {
        Definition definition = Definition(properties: """{"x":{"type":"integer"}}""",
            members: """{"x":{"op":"copy","reference":{"scope":"root","path":"/x"}}}""");
        byte[] input = """{"x":1}"""u8.ToArray();

        await Assert.That(DefinitionImport.Assess(definition.Preparation, "config", input, Empty()).Succeeded).IsTrue();
        await Assert.That(() => DefinitionImport.Assess(definition.Preparation, "config", input, current: null!))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task UnknownStructureAndLiteralMismatchAccumulateWithoutLeakingOrAdopting()
    {
        var source = Source(properties: """{"name":{"type":"integer"}}""", members: """
            {"api":{"op":"literal","value":2},"name":{"op":"copy","reference":{"scope":"root","path":"/name"}}}
            """);
        using var assessment = Inspect(DefinitionFixture.Parse(source.ToJsonString()),
            """{"api":1,"name":"private-value-sentinel","private-key-sentinel":{"nested":"private-subtree-sentinel"}}""");
        await Assert.That(assessment.Report.Findings.Select(f => f.Kind)).Contains(DefinitionImportFindingKind.UnrecognizedInput);
        await Assert.That(assessment.Report.Findings.Select(f => f.Kind)).Contains(DefinitionImportFindingKind.StructuralOutputChange);
        await Assert.That(assessment.Report.Findings.Select(f => f.Kind)).Contains(DefinitionImportFindingKind.InvalidSuppliedValue);
        await Assert.That(assessment.AssessAutofill(Empty()).Answers).IsNull();
        string safe = JsonSerializer.Serialize(assessment) + assessment + assessment.Report +
            string.Join(';', assessment.Report.Findings);
        await Assert.That(safe).DoesNotContain("sentinel");
        await Assert.That(assessment.Report.Findings.First(f => f.Kind == DefinitionImportFindingKind.UnrecognizedInput).Schema).IsNull();
    }

    [Test]
    [Arguments("""{"private-malformed-sentinel":""")]
    [Arguments("""{"x":1,"x":2}""")]
    [Arguments("""{"x":1e1000}""")]
    public async Task MalformedInputHasNoUsableCandidateOrDiagnosticContent(string input)
    {
        using var assessment = Inspect(Definition(properties: """{"x":{"type":"integer"}}""",
            members: """{"x":{"op":"copy","reference":{"scope":"root","path":"/x"}}}"""), input);
        await Assert.That(assessment.Report.Compatibility).IsEqualTo(DefinitionImportCompatibility.InvalidInput);
        await Assert.That(assessment.Report.ExecutionCompleted).IsFalse();
        await Assert.That(assessment.AssessAutofill(Empty()).Answers).IsNull();
        await Assert.That(JsonSerializer.Serialize(assessment) + assessment).DoesNotContain("sentinel");
    }

    [Test]
    public async Task StructuredRepeatIndexAndFixedListRecoverIndependentLiteralAnswers()
    {
        var source = Source(properties: """
            {"rows":{"type":"array","items":{"type":"object","additionalProperties":false,"required":["name","count"],
              "properties":{"name":{"type":"string"},"count":{"type":"integer"}}}}}
            """, members: """
            {"rows":{"op":"repeat","reference":{"scope":"root","path":"/rows"},"item":{"op":"object","members":{
              "ordinal":{"op":"index"},"data":{"op":"list","items":[
                {"op":"copy","reference":{"scope":"item","path":"/name"}},
                {"op":"copy","reference":{"scope":"item","path":"/count"}}]}}}}}
            """);
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        using var assessment = Inspect(definition, """{"rows":[{"ordinal":0,"data":["a",0]},{"ordinal":1,"data":["",2]}]}""");
        DefinitionImportResult result = assessment.AssessAutofill(Empty());
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(result.Answers!.Values["rows"].GetRawText()).IsEqualTo("""[{"count":0,"name":"a"},{"count":2,"name":""}]""");
        using var wrong = Inspect(definition, """{"rows":[{"ordinal":1,"data":["a",0]}]}""");
        await Assert.That(wrong.Report.Compatibility).IsEqualTo(DefinitionImportCompatibility.ChangesRequired);
        await Assert.That(wrong.Report.AutofillEligible).IsFalse();
    }

    [Test]
    public async Task ExactWholeCopyPreservesNullFalseZeroEmptyAndDistinctNames()
    {
        var source = Source(properties: """
            {"x":{"type":["string","null"]},"b":{"type":"boolean"},"n":{"type":"integer"},
            "s":{"type":"string"},"a":{"type":"array","items":{"type":"string"}},
            "map":{"type":"object","additionalProperties":{"type":"string"}}}
            """, members: "{}");
        source["outputs"]!["config.json"]!["projection"] = JsonNode.Parse("""{"op":"copy","reference":{"scope":"root","path":""}}""");
        using var assessment = Inspect(DefinitionFixture.Parse(source.ToJsonString()),
            """{"x":null,"b":false,"n":0,"s":"","a":[],"map":{"A":"","a":"","é":"","e\u0301":""}}""");
        await Assert.That(assessment.Report.Compatibility).IsEqualTo(DefinitionImportCompatibility.Compatible);
        var answers = assessment.AssessAutofill(Empty()).Answers!;
        await Assert.That(answers.Values["x"].ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(answers.Values["map"].EnumerateObject().Count()).IsEqualTo(4);
    }

    [Test]
    public async Task ActualCheckedInEventManifestProvesPublicContextAndAtomicRecovery()
    {
        using Stream definitionSource = typeof(DefinitionImportAssessmentTests).Assembly.GetManifestResourceStream("EventDefinition")!;
        using var definitionBytes = new MemoryStream();
        await definitionSource.CopyToAsync(definitionBytes).ConfigureAwait(continueOnCapturedContext: false);
        Definition definition = DefinitionCodec.ParseJson(definitionBytes.ToArray());
        using Stream expectedSource = typeof(DefinitionImportAssessmentTests).Assembly
            .GetManifestResourceStream("EventExpected.configuration-manifest-1-tenants.json")!;
        using var expectedBytes = new MemoryStream();
        await expectedSource.CopyToAsync(expectedBytes).ConfigureAwait(continueOnCapturedContext: false);
        byte[] input = expectedBytes.ToArray();
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        using var assessment = DefinitionImport.Inspect(definition, "configuration-manifest", input);
        double milliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Console.WriteLine(FormattableString.Invariant(
            $"COMPARISON_METRIC cohort=event inputBytes={input.Length} allocatedBytes={allocated} elapsedMs={milliseconds:F3} work={assessment.Report.WorkUnits} inverse={assessment.Report.InverseNodes} validation={assessment.Report.ValidationNodes}"));
        await Assert.That(assessment.Report.ExecutionCompleted).IsTrue();
        await Assert.That(assessment.Report.Findings.Any(f => f.Kind == DefinitionImportFindingKind.ContextDerivedValue &&
            f.Schema?.FieldId.ToString() == "operation" && f.Source is null)).IsTrue();
        DefinitionImportResult result = assessment.AssessAutofill(Empty());
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(result.Answers!.Values["operation"].GetString()).IsEqualTo("configuration-manifest");
        await Assert.That(result.Answers.Values["configurationManifest"].GetProperty("tenants")[0]
            .GetProperty("metadata").GetProperty("name").GetString()).IsEqualTo("community");
        await Assert.That(assessment.Report.WorkUnits).IsLessThanOrEqualTo(131_072);
    }

    [Test]
    public async Task DisposalRevokesPrivateAccessButRetainsDetachedSafeFacts()
    {
        var assessment = Inspect(Definition(properties: """{"x":{"type":"string"}}""",
            members: """{"x":{"op":"copy","reference":{"scope":"root","path":"/x"}}}"""), """{"x":"private-sentinel"}""");
        DefinitionImportReport report = assessment.Report;
        assessment.Dispose();
        await Assert.That(() => assessment.AssessAutofill(Empty())).Throws<ObjectDisposedException>();
        await Assert.That(JsonSerializer.Serialize(report)).DoesNotContain("private-sentinel");
    }

    [Test]
    public async Task RefusedAutofillNeverReturnsFutureWorkspaceCorrectionAuthority()
    {
        using var assessment = Inspect(Definition(properties: """
            {"rows":{"type":"array","items":{"type":"object","additionalProperties":false,
              "properties":{"count":{"type":"integer"}}}}}
            """, members: """{"rows":{"op":"copy","reference":{"scope":"root","path":"/rows"}}}"""),
            """{"rows":[{"count":"private-invalid-value"}]}""");
        DefinitionImportResult result = assessment.AssessAutofill(Empty());

        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Answers).IsNull();
        await Assert.That(result.Diagnostic).IsNotNull();
        await Assert.That(result.Diagnostic!.FieldId).IsEqualTo("rows");
        await Assert.That(result.Diagnostic.Location).IsNull();
        await Assert.That(result.Schema!.FieldId.ToString()).IsEqualTo("rows");
        await Assert.That(result.Schema.RelativePath.Count).IsEqualTo(0);
        await Assert.That(JsonSerializer.Serialize(result)).DoesNotContain("private-invalid-value");
    }

    [Test]
    public async Task DotenvTypedStructuralLiteralsAcceptTheirIndependentExportRepresentation()
    {
        JsonNode source = Source(properties: """{"value":{"type":"string"}}""", members: """
            {"VERSION":{"op":"literal","value":2},"ENABLED":{"op":"literal","value":true},
             "VALUE":{"op":"copy","reference":{"scope":"root","path":"/value"}}}
            """);
        source["outputs"]!["config.json"]!["format"] = "dotenv";
        Definition definition = DefinitionFixture.Parse(source.ToJsonString());
        using var assessment = DefinitionImport.Inspect(definition, "config",
            "VERSION=2\nENABLED=true\nVALUE=sample\n"u8.ToArray());

        await Assert.That(DefinitionImport.GetCapability(definition.Preparation, "config").InspectionSupported).IsTrue();
        await Assert.That(assessment.Report.Compatibility).IsEqualTo(DefinitionImportCompatibility.Compatible);
        DefinitionImportResult result = assessment.AssessAutofill(Empty());
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(result.Answers!.Values["value"].GetString()).IsEqualTo("sample");
        using var changed = DefinitionImport.Inspect(definition, "config",
            "VERSION=3\nENABLED=true\nVALUE=sample\n"u8.ToArray());
        await Assert.That(changed.Report.Compatibility).IsEqualTo(DefinitionImportCompatibility.ChangesRequired);
        await Assert.That(changed.AssessAutofill(Empty()).Succeeded).IsFalse();
    }

    [Test]
    public async Task AmbiguousFixedListFilteredRepeatAndSecretSelectorRefuse()
    {
        var source = Source(properties: """
            {"mode":{"type":"string","enum":["go"],"x-configurator":{"sensitivity":"secret"}},"x":{"type":"string"},
             "rows":{"type":"array","items":{"type":"object","additionalProperties":false,
               "properties":{"state":{"type":"string"}}}}}
            """, members: "{}");
        foreach (string projection in new[]
        {
            """{"op":"object","members":{"v":{"op":"list","items":[{"op":"copy","reference":{"scope":"root","path":"/x"}},{"op":"literal","value":1}]}}}""",
            """{"op":"object","members":{"v":{"op":"repeat","reference":{"scope":"root","path":"/rows"},"item":{"op":"copy","reference":{"scope":"item","path":""},"when":{"op":"equals","reference":{"scope":"item","path":"/state"},"value":"keep"}}}}}""",
            """{"op":"object","members":{"v":{"op":"copy","reference":{"scope":"root","path":"/x"}}},"when":{"op":"equals","reference":{"scope":"root","path":"/mode"},"value":"go"}}"""
        })
        {
            source["outputs"]!["config.json"]!["projection"] = JsonNode.Parse(projection);
            Definition definition = DefinitionFixture.Parse(source.ToJsonString());
            await Assert.That(DefinitionImport.GetCapability(definition.Preparation, "config").InspectionSupported).IsFalse();
            using var assessment = Inspect(definition, "{}");
            await Assert.That(assessment.Report.Compatibility).IsEqualTo(DefinitionImportCompatibility.Unsupported);
        }
    }

    private static DefinitionImportAssessment<DefinitionImportReport> Inspect(Definition definition, string input) =>
        DefinitionImport.Inspect(definition, "config", Encoding.UTF8.GetBytes(input));

    private static AnswerSnapshot Empty() => new(0, new Dictionary<string, JsonElement>());

    private static Definition Definition(string properties, string members, string required = "[]")
    {
        JsonNode source = Source(properties: properties, members: members);
        source["configuration"]!["required"] = JsonNode.Parse(required);
        return DefinitionFixture.Parse(source.ToJsonString());
    }

    private static JsonNode Source(string properties, string members)
    {
        JsonNode source = JsonNode.Parse("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"2b51dfa0-024c-4d9b-a5ae-e38da01ec862","revision":1},
             "project":{"id":"example","name":"Example","publisher":"example"},
             "applicationVersions":["1"],"entryPoints":["setup"],
             "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{}},
             "outputs":{"config.json":{"id":"config","format":"json","projection":{"op":"object","members":{}}}}}
            """)!;
        source["configuration"]!["properties"] = JsonNode.Parse(properties);
        source["outputs"]!["config.json"]!["projection"]!["members"] = JsonNode.Parse(members);
        return source;
    }
}
