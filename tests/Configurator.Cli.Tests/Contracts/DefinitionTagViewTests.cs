using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Configurator.Cli.Tests;

internal sealed class DefinitionTagViewTests
{
    private const string Tag = "network";
    private const string InitialMarker = "synthetic-initial-tag-view";
    private const string ExampleMarker = "synthetic-example-tag-view";
    private const string AnswerMarker = "synthetic-private-tag-view";
    private const string SchemaPath = "answers.schema.json";
    private static readonly string[] TaggedFields = ["endpoint", "token"];
    private static readonly string[] RequiredFields = ["account"];
    private static readonly string[] SchemaFields = ["account", "endpoint", "token"];
    private const string Source = """
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"93a041a2-39f0-47f3-9877-714a14b1a713","revision":1},
         "project":{"id":"tag.view","name":"Tag View"},"applicationVersions":["1.0"],
         "configuration":{"type":"object","additionalProperties":false,"required":["account"],
           "x-configurator":{"sensitivity":"public"},
           "$defs":{"endpoint":{"type":"string","minLength":6,"x-configurator":{"sensitivity":"public"}}},
           "properties":{
             "endpoint":{"$ref":"#/$defs/endpoint","examples":["synthetic-example-tag-view"],
               "x-configurator":{"initialValue":"synthetic-initial-tag-view"}},
             "token":{"type":"string","minLength":16,"x-configurator":{"sensitivity":"secret"}},
             "account":{"type":"string","x-configurator":{"sensitivity":"public"}},
             "unrelated":{"type":"boolean","x-configurator":{"sensitivity":"public"}}
           }},
         "outputs":{"settings.json":{"id":"config","format":"json"}}}
        """;

    [Test]
    [Arguments("describe")]
    [Arguments("answer-schema")]
    public async Task ValidDefinitionWithoutTagsReturnsALabeledEmptyView(string operation)
    {
        using var files = new DefinitionTestDirectory();
        string sourcePath = files.Path("configurator.json");
        await File.WriteAllTextAsync(path: sourcePath, contents: Source).ConfigureAwait(continueOnCapturedContext: true);
        var io = Fixture(Source);
        string[] invocation = operation == "describe"
            ? ["definition", "describe", "--source", sourcePath, "--machine"]
            : ["definition", "answer-schema", "--definition", "definition.json", "--output", SchemaPath, "--machine"];

        await Assert.That(await io.RunAsync(invocation).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        JsonNode full = View(io, operation);
        if (operation == "describe")
            await Assert.That(full["fields"]!.AsArray().Count).IsEqualTo(4);
        else
            await Assert.That(full["properties"]!["values"]!["properties"]!["endpoint"]!["default"]!.GetValue<string>())
                .IsEqualTo(InitialMarker);
        io.Files.Remove(SchemaPath);

        CliExitCode filtered = await io.RunAsync([.. invocation, "--tag", Tag]).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(filtered).IsEqualTo(CliExitCode.Success).Because(DiagnosticCodes(io));
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        JsonNode view = View(io, operation);
        if (operation == "describe")
        {
            await Assert.That(view["tag"]!.GetValue<string>()).IsEqualTo(Tag);
            await Assert.That(view["fields"]!.AsArray()).IsEmpty();
            await Assert.That(view["total"]!.GetValue<int>()).IsEqualTo(0);
        }
        else
        {
            await Assert.That(view["x-configurator"]!["tag"]!.GetValue<string>()).IsEqualTo(Tag);
            JsonNode values = view["properties"]!["values"]!;
            var required = values["required"]?.AsArray() ?? [];
            await Assert.That(required.All(item => values["properties"]!.AsObject().ContainsKey(item!.GetValue<string>())))
                .IsTrue();
            await Assert.That(values["properties"]!.AsObject().ContainsKey("endpoint")).IsFalse();
            await Assert.That(values["properties"]!.AsObject().ContainsKey("unrelated")).IsFalse();
        }
    }

    [Test]
    public async Task DescribeSelectsTaggedFieldsWithoutShowingValues()
    {
        string source = TaggedSource();
        using var files = new DefinitionTestDirectory();
        string sourcePath = files.Path("configurator.json");
        await File.WriteAllTextAsync(path: sourcePath, contents: source).ConfigureAwait(continueOnCapturedContext: true);
        var io = Fixture(source);

        CliExitCode result = await io.RunAsync("definition", "describe", "--source", sourcePath, "--tag", Tag, "--machine").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result).IsEqualTo(CliExitCode.Success).Because(DiagnosticCodes(io));
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        JsonNode view = View(io, "describe");
        await Assert.That(view["tag"]!.GetValue<string>()).IsEqualTo(Tag);
        await Assert.That(view["fields"]!.AsArray().Select(field => field!["id"]!.GetValue<string>()).ToArray())
            .IsEquivalentTo(TaggedFields);
        await Assert.That(view["total"]!.GetValue<int>()).IsEqualTo(2);
        await AssertValueFree(Encoding.UTF8.GetString(io.StandardOutput)).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task AnswerSchemaKeepsRequiredAndReferenceConstraintsButNotValueExemplars()
    {
        var io = Fixture(TaggedSource());

        CliExitCode result = await io.RunAsync("definition", "answer-schema", "--definition", "definition.json",
            "--tag", Tag, "--output", SchemaPath, "--machine").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result).IsEqualTo(CliExitCode.Success).Because(DiagnosticCodes(io));
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        JsonNode schema = View(io, "answer-schema");
        await Assert.That(schema["x-configurator"]!["tag"]!.GetValue<string>()).IsEqualTo(Tag);
        JsonNode values = schema["properties"]!["values"]!;
        await Assert.That(values["required"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray())
            .IsEquivalentTo(RequiredFields);
        JsonObject properties = values["properties"]!.AsObject();
        await Assert.That(properties.Select(property => property.Key).ToArray())
            .IsEquivalentTo(SchemaFields);
        JsonNode endpoint = properties["endpoint"]!;
        if (endpoint["$ref"] is JsonValue reference)
        {
            // Both the existing inline representation and a closed local reference are coherent.
            string pointer = reference.GetValue<string>();
            await Assert.That(pointer).StartsWith("#/$defs/");
            endpoint = schema["$defs"]![pointer["#/$defs/".Length..]]!;
        }
        await Assert.That(endpoint["type"]!.GetValue<string>()).IsEqualTo("string");
        await Assert.That(endpoint["minLength"]!.GetValue<int>()).IsEqualTo(6);
        await Assert.That(properties["token"]!["writeOnly"]!.GetValue<bool>()).IsTrue();
        await AssertValueFree(Encoding.UTF8.GetString(io.Files[SchemaPath])).ConfigureAwait(continueOnCapturedContext: true);
        await AssertValueFree(Encoding.UTF8.GetString(io.StandardOutput)).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task FullValidationStillRequiresAnUntaggedField(bool tagged)
    {
        var io = Fixture(tagged ? TaggedSource() : Source);

        CliExitCode result = await io.ArtifactAsync("validate").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result).IsEqualTo(CliExitCode.Incomplete).Because(DiagnosticCodes(io));
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        JsonNode output = JsonNode.Parse(io.StandardOutput)!;
        await Assert.That(output["diagnostics"]!.AsArray().Any(item =>
            item!["code"]!.GetValue<string>() == "value-required"
            && item["correction"]?["fieldId"]?.GetValue<string>() == "account")).IsTrue();
        await AssertValueFree(Encoding.UTF8.GetString(io.StandardOutput)).ConfigureAwait(continueOnCapturedContext: true);
    }

    private static CliFixture Fixture(string source)
    {
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        io.Files["definition.json"] = Encoding.UTF8.GetBytes(source);
        io.Files["answers.json"] = Encoding.UTF8.GetBytes(
            $$"""{"answerContractVersion":"0.0.1","values":{"endpoint":"node-local","token":"{{AnswerMarker}}"},"omitted":[]}""");
        return io;
    }

    [Test]
    [Arguments("en", "Tag view")]
    [Arguments("ar", "عرض حسب الوسم")]
    public async Task HumanDescribeLabelsTheTagViewInTheInvocationLanguage(string locale, string label)
    {
        using var files = new DefinitionTestDirectory();
        string sourcePath = files.Path("configurator.json");
        await File.WriteAllTextAsync(path: sourcePath, contents: Source).ConfigureAwait(continueOnCapturedContext: true);
        var io = Fixture(Source);
        var invocation = new CliInvocation(["definition", "describe", "--source", sourcePath, "--tag", Tag], CliMode.Text,
            new(io, output: io, error: io, io.AuthoringFiles, maximumOutputBytes: 65_536, maximumBytes: 4 * 1024 * 1024), CultureInfo.GetCultureInfo(locale));

        await Assert.That(await new CliApplication().RunAsync(invocation).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string rendered = Encoding.UTF8.GetString(io.StandardOutput);
        await Assert.That(rendered).Contains(label);
        await Assert.That(rendered).Contains(Tag);
    }

    [Test]
    public async Task AnswerSchemaRetainsPredicateAndSuggestionInputsWithoutPublishingTheirLiterals()
    {
        JsonNode source = JsonNode.Parse(TaggedSource())!;
        JsonNode properties = source["configuration"]!["properties"]!;
        const string guardMarker = "synthetic-guard-value";
        properties["mode"] = JsonNode.Parse("""{"type":"string","x-configurator":{"sensitivity":"public"}}""");
        properties["candidate"] = JsonNode.Parse("""{"type":"string","minLength":6,"x-configurator":{"sensitivity":"public"}}""");
        JsonNode metadata = properties["endpoint"]!["x-configurator"]!;
        metadata["applicableWhen"] = JsonNode.Parse($$"""
            {"op":"equals","reference":{"scope":"root","path":"/mode"},"value":"{{guardMarker}}"}
            """);
        metadata["suggestedFrom"] = JsonNode.Parse("""{"pointer":"/candidate"}""");
        var io = Fixture(source.ToJsonString());

        CliExitCode result = await io.RunAsync("definition", "answer-schema", "--definition", "definition.json",
            "--tag", Tag, "--output", SchemaPath, "--machine").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result).IsEqualTo(CliExitCode.Success).Because(DiagnosticCodes(io));
        JsonObject fields = View(io, "answer-schema")["properties"]!["values"]!["properties"]!.AsObject();
        await Assert.That(fields.ContainsKey("candidate")).IsTrue();
        await Assert.That(fields.ContainsKey("mode")).IsTrue();
        await Assert.That(fields.ContainsKey("unrelated")).IsFalse();
        await Assert.That(Encoding.UTF8.GetString(io.Files[SchemaPath])).DoesNotContain(guardMarker);
    }

    [Test]
    public async Task DescribeRejectsAPaginationDigestFromAnotherTag()
    {
        JsonNode source = JsonNode.Parse(TaggedSource())!;
        source["configuration"]!["properties"]!["unrelated"]!["x-configurator"]!["tags"] = new JsonArray("other");
        using var files = new DefinitionTestDirectory();
        string sourcePath = files.Path("configurator.json");
        await File.WriteAllTextAsync(path: sourcePath, contents: source.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
        var io = Fixture(source.ToJsonString());

        await Assert.That(await io.RunAsync("definition", "describe", "--source", sourcePath,
            "--tag", Tag, "--limit", "1", "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string digest = View(io, "describe")["digest"]!.GetValue<string>();

        CliExitCode result = await io.RunAsync("definition", "describe", "--source", sourcePath,
            "--tag", "other", "--offset", "1", "--expected-detail-digest", digest, "--machine").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result).IsEqualTo(CliExitCode.Data);
        await Assert.That(DiagnosticCodes(io)).Contains("describe-digest-mismatch");
    }

    [Test]
    public async Task InvalidTagSlugDoesNotPublishASchema()
    {
        var io = Fixture(Source);

        CliExitCode result = await io.RunAsync("definition", "answer-schema", "--definition", "definition.json",
            "--tag", "Network", "--output", SchemaPath, "--machine").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result).IsEqualTo(CliExitCode.Usage);
        await Assert.That(DiagnosticCodes(io)).Contains("tag-invalid");
        await Assert.That(io.Files.ContainsKey(SchemaPath)).IsFalse();
    }

    private static string TaggedSource()
    {
        JsonNode source = JsonNode.Parse(Source)!;
        JsonNode properties = source["configuration"]!["properties"]!;
        properties["endpoint"]!["x-configurator"]!["tags"] = new JsonArray(Tag);
        properties["token"]!["x-configurator"]!["tags"] = new JsonArray(Tag);
        return source.ToJsonString();
    }

    private static JsonNode View(CliFixture io, string operation) => operation == "describe"
        ? JsonNode.Parse(io.StandardOutput)!["definitionDescription"]!
        : JsonNode.Parse(io.Files[SchemaPath])!;

    private static string DiagnosticCodes(CliFixture io) => "CLI diagnostic codes: "
        + string.Join(", ", JsonNode.Parse(io.StandardOutput)!["diagnostics"]!.AsArray()
            .Select(item => item!["code"]!.GetValue<string>()));

    private static async Task AssertValueFree(string output)
    {
        await Assert.That(output).DoesNotContain(InitialMarker);
        await Assert.That(output).DoesNotContain(ExampleMarker);
        await Assert.That(output).DoesNotContain(AnswerMarker);
    }
}
