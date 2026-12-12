namespace Configurator.Core.Tests.Definitions;

using System.Text;
using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

internal sealed class DefinitionDiagnosticPathTests
{
    [Test]
    public async Task AuthoringCompilePreservesOriginalJsonSchemaSpansWithoutChangingDigest()
    {
        Definition definition = DefinitionFixture.Parse(SourceMapSource);
        await Assert.That(definition.Preparation.SourceMap.TryGetSpan("/configuration/type", out DefinitionSourceSpan span)).IsTrue();
        await Assert.That(span).IsEqualTo(new DefinitionSourceSpan(documentIndex: 0, startLine: 7, startColumn: 13, endLine: 7, endColumn: 21));
        using JsonDocument parsed = JsonDocument.Parse(SourceMapSource);
        Definition compact = DefinitionFixture.Parse(JsonSerializer.Serialize(parsed.RootElement));
        await Assert.That(compact.Digest).IsEqualTo(definition.Digest);
        await Assert.That(compact.CanonicalBytes.ToArray().SequenceEqual(definition.CanonicalBytes.ToArray())).IsTrue();
        await Assert.That(compact.Preparation.SourceMap.TryGetSpan("/configuration/type", out DefinitionSourceSpan compactSpan)).IsTrue();
        await Assert.That(compactSpan.StartLine).IsEqualTo(1);
    }

    [Test]
    public async Task AuthoringCompilePreservesYamlSchemaSpansFromOriginalEvents()
    {
        Definition definition = DefinitionAuthoringCompiler.Compile(DefinitionAuthoringCodec.ParseYaml(
            Encoding.UTF8.GetBytes("""
            $schema: urn:islamu:configurator:authoring:v0.0.1
            identity: {familyId: 0d9f1857-93ad-4b7d-8be1-bd9e7223c587, revision: 1}
            project: {id: example, name: Locations}
            applicationVersions: ["1"]
            configuration:
              type: object
              additionalProperties: false
              properties:
                "0": {type: integer}
            outputs:
              service.json: {format: json}
            """)));
        await Assert.That(definition.Preparation.SourceMap.TryGetSpan("/configuration/type", out DefinitionSourceSpan span)).IsTrue();
        await Assert.That(span).IsEqualTo(new DefinitionSourceSpan(documentIndex: 0, startLine: 6, startColumn: 9, endLine: 6, endColumn: 15));
        await Assert.That(definition.Preparation.SourceMap.TryGetSpan("/configuration/properties/0/type", out _)).IsTrue();
    }

    [Test]
    public async Task UnsupportedSourceMemberReportsEnclosingSchemaWithoutUnknownCanaries()
    {
        string source = SourceMapSource.Replace(oldValue: "\"type\": \"integer\"",
            newValue: "\"type\": \"integer\", \"synthetic-private-key\": \"synthetic-private-value\"", StringComparison.Ordinal);
        DefinitionException? failure = null;
        try { _ = DefinitionFixture.Parse(source); }
        catch (DefinitionException exception) { failure = exception; }
        await Assert.That(failure).IsNotNull();
        await Assert.That(failure!.SchemaPath).IsEqualTo("/configuration/properties/0");
        await Assert.That(failure.SourceSpan.HasValue).IsTrue();
        await Assert.That(failure.ToString()).DoesNotContain("synthetic-private");
        await Assert.That(JsonSerializer.Serialize(new { failure.Code, failure.SchemaPath, failure.SourceSpan }))
            .DoesNotContain("synthetic-private");
    }

    [Test]
    public async Task BadReferenceReportsKnownSchemaPositionWithoutReferenceValue()
    {
        string source = SourceMapSource.Replace(oldValue: "\"type\": \"integer\"",
            newValue: "\"$ref\": \"#/synthetic-private-reference\"", StringComparison.Ordinal);
        DefinitionException? failure = null;
        try { _ = DefinitionFixture.Parse(source); }
        catch (DefinitionException exception) { failure = exception; }
        await Assert.That(failure).IsNotNull();
        await Assert.That(failure!.SchemaPath).IsEqualTo("/configuration/properties/0");
        await Assert.That(failure.SourceSpan.HasValue).IsTrue();
        await Assert.That(failure.ToString()).DoesNotContain("synthetic-private-reference");
    }

    [Test]
    public async Task SourceMapDoesNotIndexLiteralValuesOrTheirPrivateKeys()
    {
        string source = SourceMapSource.Replace(oldValue: "\"type\": \"object\"",
            newValue: "\"type\": \"object\", \"x-configurator\":{\"sensitivity\":\"public\"}", StringComparison.Ordinal)
            .Replace(oldValue: "\"type\": \"integer\"",
            newValue: "\"type\": \"object\", \"additionalProperties\":{\"type\":\"string\",\"x-configurator\":{\"sensitivity\":\"public\"}}, \"x-configurator\":{\"sensitivity\":\"public\"}, \"default\": {\"synthetic-private-key\":\"synthetic-private-value\"}",
            StringComparison.Ordinal);
        DefinitionAuthoringDocument document = DefinitionAuthoringCodec.ParseJson(Encoding.UTF8.GetBytes(source));
        DefinitionException? failure = null;
        try { _ = DefinitionAuthoringCompiler.Compile(document); }
        catch (DefinitionException exception) { failure = exception; }
        // The descriptive default is public and schema-valid; its value tree is not source-map structure.
        await Assert.That(failure).IsNull();
        Definition definition = DefinitionAuthoringCompiler.Compile(document);
        await Assert.That(definition.Preparation.SourceMap.TryGetSpan("/configuration/properties/0/default", out _)).IsTrue();
        await Assert.That(JsonSerializer.Serialize(definition.Preparation.SourceMap)).DoesNotContain("synthetic-private");
    }

    [Test]
    public async Task UnmappedOversizedDeclarationFallsBackWithoutLeakingItsName()
    {
        string privateName = "synthetic-private-key" + new string('x', 65_515);
        string source = SourceMapSource.Replace(oldValue: "\"0\"", newValue: JsonSerializer.Serialize(privateName), StringComparison.Ordinal)
            .Replace(oldValue: "\"integer\"", newValue: "\"unsupported\"", StringComparison.Ordinal);
        DefinitionException? failure = null;
        try { _ = DefinitionFixture.Parse(source); }
        catch (DefinitionException exception) { failure = exception; }

        await Assert.That(failure).IsNotNull();
        await Assert.That(failure!.SchemaPath).IsEqualTo("/configuration/properties");
        await Assert.That(failure.SourceSpan.HasValue).IsTrue();
        await Assert.That(JsonSerializer.Serialize(new { failure.Code, failure.SchemaPath, failure.SourceSpan }))
            .DoesNotContain("synthetic-private");
    }

    [Test]
    public async Task PublicSchemaPointersEscapeDeclaredNamesWithoutFollowingLiteralTrees()
    {
        string source = SourceMapSource.Replace(oldValue: "\"0\"", newValue: "\"a/~.0\"", StringComparison.Ordinal);
        DefinitionAuthoringDocument document = DefinitionAuthoringCodec.ParseJson(Encoding.UTF8.GetBytes(source));
        await Assert.That(document.SourceMap.TryGetSpan("/configuration/properties/a~1~0.0/type", out DefinitionSourceSpan span)).IsTrue();
        await Assert.That(span).IsEqualTo(new DefinitionSourceSpan(documentIndex: 0, startLine: 10, startColumn: 26, endLine: 10, endColumn: 35));
        await Assert.That(document.SourceMap.TryGetSpan("/configuration/properties/a/~.0/type", out _)).IsFalse();
    }

    [Test]
    public async Task TypedCorrectionCoordinatesSeparateNumericPropertiesRowsAndMapEntries()
    {
        DefinitionLocationSegment[] segments =
        [
            DefinitionLocationSegment.Property("0"),
            DefinitionLocationSegment.ArrayRow(0),
            DefinitionLocationSegment.MapEntry(1)
        ];
        var location = new DefinitionCorrectionLocation(7, segments);
        var diagnostic = new DefinitionDiagnostic(code: "value-invalid", fieldId: "options", location);
        segments[0] = DefinitionLocationSegment.Property("changed");
        await Assert.That(diagnostic.Location!.Segments[0].Kind).IsEqualTo(DefinitionLocationSegmentKind.Property);
        await Assert.That(diagnostic.Location.Segments[0].PropertyName).IsEqualTo("0");
        await Assert.That(diagnostic.Location.Segments[1].Kind).IsEqualTo(DefinitionLocationSegmentKind.ArrayRow);
        await Assert.That(diagnostic.Location.Segments[2].Kind).IsEqualTo(DefinitionLocationSegmentKind.MapEntry);
        await Assert.That(diagnostic.Location.InputRevision).IsEqualTo(7);
        await Assert.That(diagnostic).IsNotEqualTo(new DefinitionDiagnostic(code: "value-invalid", fieldId: "options",
            new DefinitionCorrectionLocation(8, location.Segments)));
        await Assert.That(diagnostic.RelativePath.SequenceEqual(["0", "0", "@entry", "1"])).IsTrue();
    }

    [Test]
    public async Task ContainerNodeCannotDemoteNestedSecretSensitivity()
    {
        System.Text.Json.Nodes.JsonObject source = System.Text.Json.Nodes.JsonNode.Parse(Source)!.AsObject();
        source["configuration"]!["properties"]!["options"]!["properties"]!["dotted.name"]!["x-configurator"]!["sensitivity"] = "secret";
        DefinitionValidationResult result = DefinitionValidator.Validate(DefinitionFixture.Parse(source.ToJsonString()).Preparation,
            DefinitionFixture.Answers("""{"rows":[],"options":{"dotted.name":1}}"""));

        await Assert.That(result.Nodes.Single(node => node.FieldId == "options" && node.RelativePath.Count == 0).Sensitivity)
            .IsEqualTo(FieldSensitivity.Secret);
    }

    [Test]
    public async Task DiagnosticEqualityUsesLiteralSegmentValues()
    {
        var first = new DefinitionDiagnostic(code: "value-invalid", fieldId: "rows", ["1", "name"]);
        var equal = new DefinitionDiagnostic(code: "value-invalid", fieldId: "rows", ["1", "name"]);
        var distinct = new DefinitionDiagnostic(code: "value-invalid", fieldId: "rows", ["1.name"]);
        await Assert.That(first).IsEqualTo(equal);
        await Assert.That(first.GetHashCode()).IsEqualTo(equal.GetHashCode());
        await Assert.That(first).IsNotEqualTo(distinct);
    }

    [Test]
    public async Task DuplicateRowKeepsRootIdentityAndIdentifiesItsDeclaredKey()
    {
        DefinitionValidationResult result = DefinitionValidator.Validate(Definition().Preparation,
            DefinitionFixture.Answers("""
            {"rows":[{"name":"synthetic-private-row"},{"name":"synthetic-private-row"}],"options":{"dotted.name":1}}
            """));

        DefinitionDiagnostic diagnostic = result.Diagnostics.Single();
        await Assert.That(diagnostic.Code).IsEqualTo("value-duplicate");
        await Assert.That(diagnostic.FieldId).IsEqualTo("rows");
        await Assert.That(diagnostic.RelativePath.SequenceEqual(["1", "name"])).IsTrue();
        await Assert.That(diagnostic.ToString()).DoesNotContain("synthetic-private-row");
    }

    [Test]
    public async Task LiteralDottedPropertyIsOneCorrectionSegment()
    {
        DefinitionValidationResult result = DefinitionValidator.Validate(Definition().Preparation,
            DefinitionFixture.Answers("""
            {"rows":[],"options":{"dotted.name":"synthetic-private-value"}}
            """));

        DefinitionDiagnostic diagnostic = result.Diagnostics.Single();
        await Assert.That(diagnostic.FieldId).IsEqualTo("options");
        await Assert.That(diagnostic.RelativePath.SequenceEqual(["dotted.name"])).IsTrue();
        await Assert.That(diagnostic.ToString()).DoesNotContain("synthetic-private-value");
    }

    [Test]
    public async Task UnknownAnswerPropertiesNeverBecomeDiagnosticPathSegments()
    {
        DefinitionValidationResult result = DefinitionValidator.Validate(Definition().Preparation,
            DefinitionFixture.Answers("""
            {"rows":[],"options":{"dotted.name":1,"synthetic-private-key":"synthetic-private-value"}}
            """));

        DefinitionDiagnostic diagnostic = result.Diagnostics.Single();
        await Assert.That(diagnostic.FieldId).IsEqualTo("options");
        await Assert.That(diagnostic.RelativePath.Count).IsEqualTo(0);
        await Assert.That(diagnostic.ToString()).DoesNotContain("synthetic-private");
    }

    [Test]
    public async Task RequiredNestedEmptyStringCannotClaimReadiness()
    {
        DefinitionValidationResult result = DefinitionValidator.Validate(Definition().Preparation,
            DefinitionFixture.Answers("""
            {"rows":[{"name":""}],"options":{"dotted.name":1}}
            """));

        await Assert.That(result.IsReady).IsFalse();
        DefinitionDiagnostic diagnostic = result.Diagnostics.Single();
        await Assert.That(diagnostic.FieldId).IsEqualTo("rows");
        await Assert.That(diagnostic.RelativePath.SequenceEqual(["0", "name"])).IsTrue();
        await Assert.That(diagnostic.Code).IsEqualTo("value-invalid");
    }

    [Test]
    public async Task DiagnosticSnapshotsCallerOwnedPathSegments()
    {
        string[] source = ["1", "name"];
        var diagnostic = new DefinitionDiagnostic(code: "value-invalid", fieldId: "rows", source);
        source[0] = "changed";

        await Assert.That(diagnostic.RelativePath.SequenceEqual(["1", "name"])).IsTrue();
    }

    private static Definition Definition() => DefinitionFixture.Parse(Source);

    private const string SourceMapSource = """
    {
      "$schema": "urn:islamu:configurator:authoring:v0.0.1",
      "identity": {"familyId":"0d9f1857-93ad-4b7d-8be1-bd9e7223c587","revision":1},
      "project": {"id":"example","name":"Locations"},
      "applicationVersions": ["1"],
      "configuration": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "0": { "type": "integer" }
        }
      },
      "outputs": {"service.json":{"format":"json"}}
    }
    """;

    private const string Source = """
    {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
     "identity":{"familyId":"0d9f1857-93ad-4b7d-8be1-bd9e7223c587","revision":1},
     "project":{"id":"example","name":"Paths","publisher":"example"},
     "applicationVersions":["1"],"entryPoints":["setup"],
     "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
      "properties":{
       "rows":{"type":"array","maxItems":3,"title":"Rows","x-configurator":{"sensitivity":"public","detail":"advanced","uniqueBy":"/name"},
         "items":{"type":"object","additionalProperties":false,"required":["name"],"x-configurator":{"sensitivity":"public"},
          "properties":{"name":{"type":"string","title":"Name","x-configurator":{"sensitivity":"public","notBlank":true}}}}},
       "options":{"type":"object","title":"Options","additionalProperties":false,"required":["dotted.name"],
         "x-configurator":{"sensitivity":"public"},"properties":{
          "dotted.name":{"type":"integer","title":"Number","x-configurator":{"sensitivity":"public"}}}}}},
     "outputs":{"service.json":{"id":"config","format":"json",
       "targetUpdateMode":"create","restartRequirement":"process","projection":{"op":"literal","value":{}}}}}
    """;
}
