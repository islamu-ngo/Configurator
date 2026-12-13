using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TUnit.Assertions.Enums;

namespace Configurator.Cli.Tests;

/// <summary>
/// Specifies the definition-bound IDE answer schema, schema-import label hygiene and authoring quality lint.
/// The answer schema is derived from public definition metadata only and must never carry secret exemplars.
/// </summary>
internal sealed class DefinitionAnswerSchemaAndLintTests
{
    private static readonly string[] AuthoredServerOrder = ["port", "host"];

    private const string Source = """
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"3c9f0e8a-5d1b-4b6e-9a77-2f4c8d1e0b53","revision":7},
         "project":{"id":"answer.sample","name":"Answer Sample"},"applicationVersions":["1.0"],
         "configuration":{"type":"object","additionalProperties":false,"required":["storage","API_TOKEN"],
           "x-configurator":{"sensitivity":"public"},"properties":{
             "storage":{"type":"string","enum":["LOCAL","S3_COMPATIBLE","CUSTOM"],
               "description":"Where uploads are kept.",
               "x-configurator":{"sensitivity":"public","initialValue":"LOCAL","choices":[
                 {"value":"CUSTOM","label":"Custom endpoint","deprecated":true,"deprecationMessage":"Use S3 Compatible."}]}},
             "timeout":{"type":"integer","minimum":1,"maximum":600,
               "x-configurator":{"sensitivity":"public","units":"seconds","defaultText":"Target waits 30 seconds when omitted."}},
             "legacy_mode":{"type":"boolean","deprecated":true,
               "x-configurator":{"sensitivity":"public","deprecationMessage":"Removed in the next target release."}},
             "server":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
               "properties":{"port":{"type":"integer","x-configurator":{"sensitivity":"public"}},
                 "host":{"type":"string","format":"hostname","x-configurator":{"sensitivity":"public"}}}},
             "API_TOKEN":{"type":"string","minLength":32,"description":"Bearer token for the API.",
               "x-configurator":{"sensitivity":"secret"}}}},
         "outputs":{"settings.json":{"format":"json"}}}
        """;

    [Test]
    public async Task MachineDescribeDistinguishesEmissionAcrossOutputsWithoutReadingAnswers()
    {
        using var files = new DefinitionTestDirectory();
        string path = files.Path("configurator.json");
        await File.WriteAllBytesAsync(path, OutputReachSource()).ConfigureAwait(continueOnCapturedContext: true);
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };

        await Assert.That(await io.RunAsync("definition", "describe", "--source", path, "--machine").ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(CliExitCode.Success);
        using JsonDocument envelope = JsonDocument.Parse(io.StandardOutput);
        var fields = envelope.RootElement.GetProperty("definitionDescription").GetProperty("fields").EnumerateArray()
            .ToDictionary(field => field.GetProperty("id").GetString()!, StringComparer.Ordinal);
        string Reach(string id) => fields[id].TryGetProperty("outputReach", out JsonElement value)
            ? value.GetString()! : "missing-output-reach";

        await Assert.That(Reach("storage")).IsEqualTo("never");
        await Assert.That(Reach("timeout")).IsEqualTo("conditional");
        await Assert.That(Reach("server")).IsEqualTo("conditional");
        await Assert.That(Reach("API_TOKEN")).IsEqualTo("always");
        await Assert.That(Reach("legacy_mode")).IsEqualTo("never");
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).DoesNotContain("private-answer-marker");
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
    }

    [Test]
    [Arguments("en", "Setup only", "Written conditionally", "Written when supplied")]
    [Arguments("ar", "للإعداد فقط", "يُكتب بشروط", "يُكتب عند إدخاله")]
    public async Task TextDescribeExplainsOutputReachInTheInvocationLanguage(
        string locale, string never, string conditional, string always)
    {
        using var files = new DefinitionTestDirectory();
        string path = files.Path("configurator.json");
        await File.WriteAllBytesAsync(path, OutputReachSource()).ConfigureAwait(continueOnCapturedContext: true);
        var io = new CliFixture();
        var invocation = new CliInvocation(["definition", "describe", "--source", path], CliMode.Text,
            new(io, output: io, error: io, new PublicDefinitionFiles(), maximumOutputBytes: 65_536, maximumBytes: io.MaximumBytes),
            CultureInfo.GetCultureInfo(locale));

        await Assert.That(await new CliApplication().RunAsync(invocation).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        string text = Encoding.UTF8.GetString(io.StandardOutput);
        await Assert.That(text).Contains(never);
        await Assert.That(text).Contains(conditional);
        await Assert.That(text).Contains(always);
    }

    private static byte[] OutputReachSource()
    {
        JsonObject source = JsonNode.Parse(Source)!.AsObject();
        source["outputs"] = JsonNode.Parse("""
            {
              "conditional.json":{"format":"json","projection":{"op":"object",
                "when":{"op":"equals","reference":{"scope":"root","path":"/storage"},"value":"CUSTOM"},
                "members":{"timeout":{"op":"copy","reference":{"scope":"root","path":"/timeout"}},
                           "token":{"op":"copy","reference":{"scope":"root","path":"/API_TOKEN"}}}}},
              "primary.json":{"format":"json","projection":{"op":"object","members":{
                "token":{"op":"copy","reference":{"scope":"root","path":"/API_TOKEN"}},
                "server":{"op":"object",
                  "when":{"op":"equals","reference":{"scope":"root","path":"/storage"},"value":"LOCAL"},
                  "members":{"host":{"op":"copy","reference":{"scope":"root","path":"/server/host"}}}},
                "literal":{"op":"literal","value":true,
                  "when":{"op":"equals","reference":{"scope":"root","path":"/legacy_mode"},"value":true}},
                "omitted":{"op":"omit","when":{"op":"exists","reference":{"scope":"root","path":"/legacy_mode"}}}}}}
            }
            """);
        return Encoding.UTF8.GetBytes(source.ToJsonString());
    }

    [Test]
    public async Task AnswerSchemaPinsIdentityAndTypesEveryValue()
    {
        var io = new CliFixture();
        io.Files["source.json"] = Encoding.UTF8.GetBytes(Source);
        await Assert.That(await io.RunAsync("definition", "answer-schema", "--definition", "source.json",
            "--output", "answers.schema.json", "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        JsonObject schema = JsonNode.Parse(io.Files["answers.schema.json"])!.AsObject();

        await Assert.That(schema["$schema"]!.GetValue<string>()).IsEqualTo("https://json-schema.org/draft/2020-12/schema");
        await Assert.That(schema["x-configurator"]!["familyId"]!.GetValue<string>()).IsEqualTo("3c9f0e8a-5d1b-4b6e-9a77-2f4c8d1e0b53");
        await Assert.That(schema["x-configurator"]!["revision"]!.GetValue<long>()).IsEqualTo(7L);
        await Assert.That(schema["required"]!.AsArray().Select(item => item!.GetValue<string>()).Contains("omitted")).IsFalse();
        await Assert.That(schema["properties"]!["omitted"]!["default"]!.AsArray().Count).IsEqualTo(0);
        JsonObject values = schema["properties"]!["values"]!.AsObject();
        await Assert.That(values["additionalProperties"]!.GetValue<bool>()).IsFalse();
        JsonObject storage = values["properties"]!["storage"]!.AsObject();
        await Assert.That(storage["enum"]!.AsArray().Count).IsEqualTo(3);
        await Assert.That(storage["default"]!.GetValue<string>()).IsEqualTo("LOCAL");
        string markdown = storage["markdownDescription"]!.GetValue<string>();
        await Assert.That(markdown).Contains("| `CUSTOM` | Custom endpoint |");
        await Assert.That(markdown).Contains("| `S3_COMPATIBLE` | S3 Compatible |");
        await Assert.That(markdown).Contains("Use S3 Compatible.");
        string timeout = values["properties"]!["timeout"]!["markdownDescription"]!.GetValue<string>();
        await Assert.That(timeout).Contains("seconds");
        await Assert.That(timeout).Contains("Target waits 30 seconds when omitted.");
        await Assert.That(values["properties"]!["legacy_mode"]!["deprecated"]!.GetValue<bool>()).IsTrue();
        await Assert.That(values["properties"]!["legacy_mode"]!["title"]!.GetValue<string>()).IsEqualTo("Legacy Mode");
        await Assert.That(values["properties"]!["server"]!["properties"]!.AsObject().Select(item => item.Key).ToArray())
            .IsEquivalentTo(AuthoredServerOrder, CollectionOrdering.Matching);
    }

    [Test]
    public async Task SecretLeavesAreWriteOnlyAndCarryNoExemplars()
    {
        var io = new CliFixture();
        io.Files["source.json"] = Encoding.UTF8.GetBytes(Source);
        await Assert.That(await io.RunAsync("definition", "answer-schema", "--definition", "source.json",
            "--output", "-").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        JsonObject token = JsonNode.Parse(io.StandardOutput)!["properties"]!["values"]!["properties"]!["API_TOKEN"]!.AsObject();

        await Assert.That(token["writeOnly"]!.GetValue<bool>()).IsTrue();
        await Assert.That(token["minLength"]!.GetValue<int>()).IsEqualTo(32);
        foreach (string member in new[] { "default", "const", "enum", "examples" })
            await Assert.That(token.ContainsKey(member)).IsFalse();
    }

    [Test]
    [Arguments("--answers")]
    [Arguments("--input")]
    public async Task AnswerSchemaAcceptsNoPrivateAnswerInputs(string option)
    {
        var io = new CliFixture();
        io.Files["source.json"] = Encoding.UTF8.GetBytes(Source);
        CliExitCode exit = await io.RunAsync("definition", "answer-schema", "--definition", "source.json",
            option, "answers.json", "--output", "answers.schema.json", "--machine").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(exit).IsEqualTo(CliExitCode.Usage);
        await Assert.That(io.Files.ContainsKey("answers.schema.json")).IsFalse();
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).DoesNotContain("private-answer-marker");
    }

    [Test]
    public async Task SchemaImportStripsTitlesThatOnlyEchoTheKey()
    {
        using var files = new DefinitionTestDirectory();
        string schema = files.Path("schema.json");
        await File.WriteAllTextAsync(path: schema, contents: """
            {"type":"object","additionalProperties":false,"properties":{
              "PUBLIC_BASE_URL":{"type":"string","title":"PUBLIC_BASE_URL"},
              "region":{"type":"string","title":"Deployment region"}}}
            """).ConfigureAwait(continueOnCapturedContext: true);
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await io.RunAsync("definition", "init", "--root", files.Root, "--project-id", "example.service",
            "--name", "Example Service", "--application-version", "1.0.0", "--format", "json", "--from-schema", schema,
            "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        JsonNode properties = JsonNode.Parse(await File.ReadAllTextAsync(files.Path("configurator.json")).ConfigureAwait(continueOnCapturedContext: true))!["configuration"]!["properties"]!;

        await Assert.That(properties["PUBLIC_BASE_URL"]!.AsObject().ContainsKey("title")).IsFalse();
        await Assert.That(properties["region"]!["title"]!.GetValue<string>()).IsEqualTo("Deployment region");
    }

    [Test]
    public async Task QualityLintReportsEveryAdvisoryWithoutChangingAdmission()
    {
        using var files = new DefinitionTestDirectory();
        string path = files.Path("configurator.json");
        await File.WriteAllTextAsync(path: path, contents: """
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"7d1c2b3a-4e5f-4a6b-8c7d-9e0f1a2b3c4d","revision":1},
             "project":{"id":"lint.sample","name":"Lint Sample"},"applicationVersions":["1.0"],
             "configuration":{"type":"object","additionalProperties":false,"required":["SIGNING_KEY","PUBLIC_BASE_URL"],
               "x-configurator":{"sensitivity":"public"},"properties":{
                 "PUBLIC_BASE_URL":{"type":"string","title":"PUBLIC_BASE_URL","x-configurator":{"sensitivity":"public"}},
                 "provider":{"type":"string","enum":["OPENAI_COMPATIBLE","local"],"description":"Copied from $.spec.ai.provider.",
                   "x-configurator":{"sensitivity":"public","choices":[{"value":"OPENAI_COMPATIBLE","label":"OPENAI_COMPATIBLE"},
                     {"value":"local","deprecated":true}]}},
                 "mode":{"type":"string","deprecated":true,"description":"Host validator: security-setting. Host restart: process",
                   "x-configurator":{"sensitivity":"public"}},
                 "SIGNING_KEY":{"type":"string","x-configurator":{"sensitivity":"secret"}}}},
             "presentation":{"defaultJourney":"setup","sections":[
               {"id":"general","title":"General","pointers":["/PUBLIC_BASE_URL","/provider","/mode","/SIGNING_KEY"]},
               {"id":"orphan","title":"Orphan","description":"Never shown.","pointers":[]}],
              "journeys":[{"id":"setup","title":"Setup","sections":["general"]}]},
             "outputs":{"settings.json":{"format":"json","targetUpdateMode":"replace","restartRequirement":"process"}}}
            """).ConfigureAwait(continueOnCapturedContext: true);
        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await io.RunAsync("definition", "lint", "--source", path, "--quality", "--machine").ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(CliExitCode.Success);
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        using JsonDocument output = JsonDocument.Parse(io.StandardOutput);
        string[] codes = output.RootElement.GetProperty("diagnostics").EnumerateArray()
            .Select(item => item.GetProperty("code").GetString()!).ToArray();

        foreach (string code in new[]
        {
            "raw-identifier-title", "verbatim-choice-label", "jsonpath-description", "exporter-diagnostic-description",
            "missing-deprecation-message", "missing-section-description", "required-secret-missing-guidance",
            "required-setting-missing-guidance", "choice-missing-guidance",
            "unreferenced-journey-section"
        })
            await Assert.That(codes).Contains(code);
        await Assert.That(output.RootElement.GetProperty("diagnostics").EnumerateArray()
            .Any(item => item.GetProperty("severity").GetString() == "error")).IsFalse();
        await Assert.That(output.RootElement.GetProperty("diagnostics").EnumerateArray()
            .Any(item => item.GetProperty("code").GetString() == "required-setting-missing-guidance"
                && item.GetProperty("source").GetProperty("schemaPath").GetString() == "/configuration/properties/PUBLIC_BASE_URL")).IsTrue();
        await Assert.That(await io.RunAsync("definition", "lint", "--source", path, "--machine").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        using JsonDocument plain = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(plain.RootElement.GetProperty("diagnostics").EnumerateArray()
            .Any(item => item.GetProperty("code").GetString() == "raw-identifier-title")).IsFalse();
    }

    [Test]
    public async Task StrictLintFailsWithDataExitCodeWhenWarningsExistAndPassesWhenClean()
    {
        using var files = new DefinitionTestDirectory();
        string warnedPath = files.Path("warned.json");
        await File.WriteAllTextAsync(path: warnedPath, contents: """
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"8a1c2b3a-4e5f-4a6b-8c7d-9e0f1a2b3c4e","revision":1},
             "project":{"id":"lint.strict","name":"Lint Strict"},"applicationVersions":["1.0"],
             "configuration":{"type":"object","additionalProperties":false,"required":["PUBLIC_KEY"],
               "x-configurator":{"sensitivity":"public"},"properties":{
                 "PUBLIC_KEY":{"type":"string","x-configurator":{"sensitivity":"public"}}}},
             "presentation":{"defaultJourney":"setup","sections":[
               {"id":"general","title":"General","description":"Primary settings.","pointers":["/PUBLIC_KEY"]}],
              "journeys":[{"id":"setup","title":"Setup","sections":["general"]}]},
             "outputs":{"settings.json":{"format":"json","targetUpdateMode":"replace","restartRequirement":"process"}}}
            """).ConfigureAwait(continueOnCapturedContext: true);

        var standard = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await standard.RunAsync("definition", "lint", "--source", warnedPath, "--strict", "--machine").ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(CliExitCode.Success);
        using JsonDocument standardDoc = JsonDocument.Parse(standard.StandardOutput);
        await Assert.That(standardDoc.RootElement.GetProperty("diagnosticsTotal").GetInt32()).IsEqualTo(0);

        var io = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await io.RunAsync("definition", "lint", "--source", warnedPath, "--quality", "--strict", "--machine").ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(CliExitCode.Data);
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        using JsonDocument strictDoc = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(strictDoc.RootElement.GetProperty("diagnosticsTotal").GetInt32()).IsGreaterThan(0);

        string cleanPath = files.Path("clean.json");
        await File.WriteAllTextAsync(path: cleanPath, contents: """
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"8a1c2b3a-4e5f-4a6b-8c7d-9e0f1a2b3c4e","revision":1},
             "project":{"id":"lint.strict","name":"Lint Strict"},"applicationVersions":["1.0"],
             "configuration":{"type":"object","additionalProperties":false,"required":["endpoint"],
               "x-configurator":{"sensitivity":"public"},"properties":{
                 "endpoint":{"title":"Endpoint address","type":"string","format":"uri","description":"Public API origin, e.g. https://api.example.org.","x-configurator":{"sensitivity":"public"}}}},
             "presentation":{"defaultJourney":"setup","sections":[
               {"id":"general","title":"General","description":"Primary settings.","pointers":["/endpoint"]}],
              "journeys":[{"id":"setup","title":"Setup","sections":["general"]}]},
             "outputs":{"settings.json":{"format":"json","targetUpdateMode":"replace","restartRequirement":"process"}}}
            """).ConfigureAwait(continueOnCapturedContext: true);
        var cleanIo = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
        await Assert.That(await cleanIo.RunAsync("definition", "lint", "--source", cleanPath, "--quality", "--strict", "--machine").ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(CliExitCode.Success);
        await Assert.That(CliMachineContractVerifier.Validate(cleanIo.StandardOutput)).IsEmpty();
        using JsonDocument cleanDoc = JsonDocument.Parse(cleanIo.StandardOutput);
        await Assert.That(cleanDoc.RootElement.GetProperty("diagnosticsTotal").GetInt32()).IsEqualTo(0);
    }
}
