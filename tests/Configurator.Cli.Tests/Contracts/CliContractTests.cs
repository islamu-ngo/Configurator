using System.Text.Json;
using System.Text.Json.Nodes;

namespace Configurator.Cli.Tests;

internal sealed partial class CliContractTests
{
    [Test]
    [Arguments("/a.b/~0/~1/0", "/a.b/~0/~1/0")]
    [Arguments("/", "/")]
    [Arguments("", "")]
    [Arguments("$.input", "")]
    [Arguments("/bad~2escape", "")]
    public async Task DiagnosticPointersPreserveEscapedSegmentsAndRejectOtherSyntax(string path, string expected)
    {
        CliMachineDiagnostic diagnostic = CliMachineOutput.Sanitize(new(Code: "invalid-input", Path: path, Severity: "error"));
        await Assert.That(diagnostic.Path).IsEqualTo(expected);
    }

    private static readonly string[] SourceFields = ["schemaPath", "documentIndex", "startLine", "startColumn", "endLine", "endColumn"];
    private static readonly string[] CorrectionFields = ["inputRevision", "fieldId", "segments"];
    private static readonly string[] SchemaFields = ["kind", "id", "digest", "profile", "authoringContractVersion",
        "runtimeSchemaVersion", "answerContractVersion", "capabilities", "document"];

    [Test]
    public async Task GeneratedSchemaIsClosedBoundedDeterministicAndRegistryOwned()
    {
        byte[] first = CliCommandSchemaMetadata.GenerateSchema();
        await Assert.That(CliCommandSchemaMetadata.GenerateSchema().AsSpan().SequenceEqual(first)).IsTrue();
        JsonObject schema = CliMachineSchema.ParseSchema(first);
        await Assert.That(CliMachineSchema.InspectSchema(schema)).IsEmpty();
        await Assert.That(schema["_metadata"]!["commands"]!.AsArray().Select(node => node!["name"]!.GetValue<string>()))
            .IsEquivalentTo(["info", "schema", "catalogue", "artifact", "doctor", "definition", "secret", "profile"]);
        await Assert.That(schema["_metadata"]!["commandOptions"]!.AsArray().Select(node => node!.GetValue<string>()))
            .IsEquivalentTo(["--help", "--machine", "--text", "--dry-run", "--input", "--baseline",
                "--output", "--key", "--definition", "--artifact", "--format", "--expected-revision",
                "--revision-field", "--input-revision", "--answers", "--source", "--root", "--against",
                "--id-map", "--project-id", "--name", "--application-version", "--fork-from", "--from-env-example",
                "--from-schema", "--from-env-schema", "--source-format", "--environment-dialect", "--on-unsupported",
                "--accept-bounded-semantics", "--kind", "--detail", "--offset", "--limit", "--expected-detail-digest",
                "--pointer", "--tag", "--generated-password-output", "--secret-input-file", "--secret-input-stdin", "--quality", "--strict",
                "--draft", "--fixtures", "--require", "--store", "--mode", "--environment-context", "--confirm-passphrase-stdin", "--confirm-passphrase-file",
                "--acknowledge-device-only", "--cipher", "--kdf", "--passphrase-stdin", "--passphrase-file", "--device",
                "--profile-id", "--snapshot-id", "--recipient", "--comparison", "--source-definition",
                "--expected-digest", "--device-recipient-id", "--action", "--new-passphrase-stdin", "--new-passphrase-file"]);
        await Assert.That(schema["_metadata"]!["repeatableOptions"]!.AsArray().Select(node => node!.GetValue<string>()))
            .IsEquivalentTo(["--artifact", "--require"]);
        await Assert.That(schema["properties"]!["exitCode"]!["enum"]!.AsArray().Select(node => node!.GetValue<int>()))
            .IsEquivalentTo([0, 2, 3, 4, 64, 65, 70, 74, 130]);
        JsonArray definition = schema["_metadata"]!["commands"]!.AsArray()
            .Single(command => command!["name"]!.GetValue<string>() == "definition")!["operations"]!.AsArray();
        JsonArray check = definition.Single(operation => operation!["name"]!.GetValue<string>() == "check")!["options"]!.AsArray();
        JsonArray lint = definition.Single(operation => operation!["name"]!.GetValue<string>() == "lint")!["options"]!.AsArray();
        string[] sourceOptions = ["--help", "--machine", "--text", "--source", "--root", "--against",
            "--detail", "--offset", "--limit", "--expected-detail-digest"];
        await Assert.That(check.Select(option => option!.GetValue<string>()))
            .IsEquivalentTo(sourceOptions.Concat(["--source-format", "--environment-dialect"]));
        await Assert.That(lint.Select(option => option!.GetValue<string>()))
            .IsEquivalentTo(sourceOptions.Concat(["--quality", "--strict"]));
        JsonArray schemaOps = schema["_metadata"]!["commands"]!.AsArray()
            .Single(command => command!["name"]!.GetValue<string>() == "schema")!["operations"]!.AsArray();
        JsonArray discovery = schemaOps.Single(operation => operation!["name"]!.GetValue<string>() == "export")!["options"]!.AsArray();
        await Assert.That(discovery.Select(option => option!.GetValue<string>()))
            .IsEquivalentTo(["--dry-run", "--help", "--kind", "--machine", "--output", "--text"]);
    }

    [Test]
    public async Task MachineContractRejectsUnsupportedEnvelopesAndCompilerHandshake()
    {
        foreach (string version in new[] { "islamu-configurator-command/unsupported",
            "islamu-configurator-command/v0.0.1 ", "ISLAMU-CONFIGURATOR-COMMAND/v0.0.1", "0.0.1", "" })
            await Assert.That(CliMachineContractVerifier.Validate(CliMachineFixture.Mutate(
                root => root["schemaVersion"] = version))).Contains("machine-version");
        foreach (string operation in new[] { "check", "build", "lint" })
        {
            byte[] valid = CliMachineFixture.Mutate(root =>
            {
                root["invocation"]!["commandFamily"] = "definition";
                root["invocation"]!["operation"] = operation;
                root["authoringContractVersion"] = "0.0.1";
                root["runtimeSchemaVersion"] = "0.0.1";
            });
            await Assert.That(CliMachineContractVerifier.Validate(valid)).IsEmpty();
            JsonObject unsupported = JsonNode.Parse(valid)!.AsObject();
            unsupported["authoringContractVersion"] = "unsupported";
            await Assert.That(CliMachineContractVerifier.Validate(System.Text.Encoding.UTF8.GetBytes(unsupported.ToJsonString() + "\n")))
                .Contains("machine-compiler-handshake");
        }
    }

    [Test]
    public async Task MachineVerifierRejectsNonObjectLocalLosses()
    {
        byte[] receipt = CliMachineFixture.Mutate(root =>
        {
            root["artifacts"]![0]!.AsObject().Remove("digest");
            root["localOrigin"] = JsonNode.Parse("""
                {"profile":"env-spec","dialect":"compose","uninitializedManualInputs":0,
                 "artifactIds":["config"],"draftRequested":false,"losses":["unexpected"]}
                """);
        });
        await Assert.That(CliMachineContractVerifier.Validate(receipt)).Contains("machine-local-origin-invalid");
    }

    [Test]
    public async Task MachineVerifierRejectsNonObjectWorkflowItems()
    {
        byte[] receipt = CliMachineFixture.Mutate(root =>
        {
            root["invocation"]!["commandFamily"] = "definition";
            root["invocation"]!["operation"] = "inspect";
            root["artifacts"] = new JsonArray();
            root["workflow"] = JsonNode.Parse("""
                {"offset":0,"limit":1,"total":1,"optionCount":1,"nextActionCount":0,"suggestionCount":0,
                 "digest":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                 "items":[null],"retainedCount":1,"returnedCount":1,"terminal":true,"nextOffset":null}
                """);
        });
        await Assert.That(CliMachineContractVerifier.Validate(receipt)).Contains("machine-workflow-items");
    }

    [Test]
    public async Task SecretReceiptsExcludeAnswerDigests()
    {
        byte[] receipt = CliMachineFixture.Mutate(root =>
        {
            root["invocation"]!["commandFamily"] = "secret";
            root["invocation"]!["operation"] = "generate";
        });
        await Assert.That(CliMachineContractVerifier.Validate(receipt))
            .Contains("machine-secret-artifact-digest");
        JsonObject safe = JsonNode.Parse(receipt)!.AsObject();
        safe["artifacts"]![0]!.AsObject().Remove("digest");
        await Assert.That(CliMachineContractVerifier.Validate(
            System.Text.Encoding.UTF8.GetBytes(safe.ToJsonString() + "\n"))).IsEmpty();
    }

    [Test]
    public async Task StructuredDiagnosticLocationsAreClosedBoundedAndMutuallyExclusive()
    {
        await Assert.That(CliMachineContractVerifier.Validate(CliMachineFixture.Mutate(root =>
            AddDiagnostic(root)["source"] = SourceLocation()))).IsEmpty();
        await Assert.That(CliMachineContractVerifier.Validate(CliMachineFixture.Mutate(root =>
            AddDiagnostic(root)["correction"] = CorrectionLocation()))).IsEmpty();
        Action<JsonObject>[] sourceMutations =
        [
            source => source["schemaPath"] = "/bad~2",
            source => source["schemaPath"] = new string('x', 257),
            source => source["schemaPath"] = null,
            source => source["documentIndex"] = -1,
            source => source["documentIndex"] = (long)int.MaxValue + 1,
            source => source["startLine"] = 0,
            source => source["startColumn"] = "1",
            source => source["endLine"] = 0,
            source => source["endColumn"] = 1,
            source => source["endColumn"] = 1.5,
            source => source["file"] = "private-path",
            source => source["value"] = "private-answer-marker"
        ];
        foreach (Action<JsonObject> mutation in sourceMutations.Concat(
            SourceFields.Select<string, Action<JsonObject>>(name => source => source.Remove(name))))
            await Assert.That(CliMachineContractVerifier.Validate(CliMachineFixture.Mutate(root =>
            {
                JsonObject source = SourceLocation();
                mutation(source);
                AddDiagnostic(root)["source"] = source;
            })).Count).IsGreaterThan(0);
        Action<JsonObject>[] correctionMutations =
        [
            correction => correction["inputRevision"] = -1,
            correction => correction["inputRevision"] = 9223372036854775808m,
            correction => correction["fieldId"] = new string('a', 129),
            correction => correction["fieldId"] = "/private",
            correction => correction["segments"] = null,
            correction => correction["segments"] = new JsonArray(Enumerable.Range(start: 0, count: 33)
                .Select(_ => (JsonNode?)new JsonObject { ["kind"] = "arrayRow", ["index"] = 0 }).ToArray()),
            correction => correction["key"] = "private-answer-marker"
        ];
        foreach (Action<JsonObject> mutation in correctionMutations.Concat(
            CorrectionFields.Select<string, Action<JsonObject>>(name => correction => correction.Remove(name))))
            await Assert.That(CliMachineContractVerifier.Validate(CliMachineFixture.Mutate(root =>
            {
                JsonObject correction = CorrectionLocation();
                mutation(correction);
                AddDiagnostic(root)["correction"] = correction;
            })).Count).IsGreaterThan(0);
        await Assert.That(CliMachineContractVerifier.Validate(CliMachineFixture.Mutate(root =>
        {
            JsonObject diagnostic = AddDiagnostic(root);
            diagnostic["source"] = SourceLocation();
            diagnostic["correction"] = CorrectionLocation();
        }))).Contains("machine-diagnostic-location-kind");
        foreach (string name in new[] { "source", "correction" })
            await Assert.That(CliMachineContractVerifier.Validate(CliMachineFixture.Mutate(root =>
                AddDiagnostic(root)[name] = null)).Count).IsGreaterThan(0);
    }

    [Test]
    public async Task TypedCorrectionSegmentsRejectAmbiguousDynamicAndUnknownShapes()
    {
        JsonObject[] rejected =
        [
            new() { ["kind"] = "property" },
            new() { ["kind"] = "property", ["propertyName"] = "declared", ["index"] = 0 },
            new() { ["kind"] = "property", ["propertyName"] = null },
            new() { ["kind"] = "property", ["propertyName"] = 1 },
            new() { ["kind"] = "property", ["propertyName"] = new string('a', 65537) },
            new() { ["kind"] = "arrayRow" },
            new() { ["kind"] = "arrayRow", ["index"] = -1 },
            new() { ["kind"] = "arrayRow", ["index"] = 4096 },
            new() { ["kind"] = "arrayRow", ["index"] = 1.5 },
            new() { ["kind"] = "arrayRow", ["index"] = 0, ["propertyName"] = "" },
            new() { ["kind"] = "mapEntry", ["index"] = "0" },
            new() { ["kind"] = "mapEntry", ["index"] = 0, ["key"] = "private-answer-marker" },
            new() { ["kind"] = "map-entry", ["index"] = 0 },
            new() { ["index"] = 0 }
        ];
        foreach (JsonObject segment in rejected)
            await Assert.That(CliMachineContractVerifier.Validate(CliMachineFixture.Mutate(root =>
            {
                JsonObject correction = CorrectionLocation();
                correction["segments"] = new JsonArray(segment.DeepClone());
                AddDiagnostic(root)["correction"] = correction;
            })).Count).IsGreaterThan(0);
    }

    [Test]
    public async Task SchemaDiscoveryRequiresItsOwnAxesKnownIdentityAndCanonicalDocumentDigest()
    {
        foreach (string kind in CliContractSpecification.SchemaIds.Keys)
            await Assert.That(CliMachineContractVerifier.Validate(CliMachineFixture.Mutate(
                root => AddSchemaDiscovery(root, kind)))).IsEmpty();
        Action<JsonObject>[] mutations =
        [
            root => root.Remove("schema"),
            root => root["schema"] = null,
            root => root["schema"]!["kind"] = "capabilities",
            root => root["schema"]!["id"] = "urn:islamu:configurator:answers:v0.0.1",
            root => root["schema"]!["digest"] = new string('0', 64),
            root => root["schema"]!["digest"] = new string('A', 64),
            root => root["schema"]!["profile"] = "bounded-unsupported",
            root => root["schema"]!["authoringContractVersion"] = 1,
            root => root["schema"]!["runtimeSchemaVersion"] = 1,
            root => root["schema"]!["answerContractVersion"] = 2,
            root => root["schema"]!["capabilities"] = new JsonArray("schema.unknown"),
            root => root["schema"]!["capabilities"] = new JsonArray("schema.object", "schema.object"),
            root => root["schema"]!["capabilities"] = new JsonArray(7),
            root => root["schema"]!["document"] = new JsonArray(),
            root => root["schema"]!["document"]!["$id"] = "unknown",
            root => root["schema"]!["document"]!["type"] = "array",
            root => root["schema"]!["body"] = "private-answer-marker",
            root => root["authoringContractVersion"] = 2,
            root => root["invocation"]!["operation"] = "check",
            root => { root["exitCode"] = 2; root["exitCategory"] = "validation"; root["status"] = "validation"; root["completion"] = "failed"; },
            root => root["help"] = new JsonObject()
        ];
        foreach (Action<JsonObject> mutation in mutations.Concat(
            SchemaFields.Select<string, Action<JsonObject>>(name => root => root["schema"]!.AsObject().Remove(name))))
            await Assert.That(CliMachineContractVerifier.Validate(CliMachineFixture.Mutate(root =>
            {
                AddSchemaDiscovery(root, "authoring");
                mutation(root);
            })).Count).IsGreaterThan(0);
    }

    [Test]
    public async Task SchemaVerifierRejectsWeakenedStructuredFieldContracts()
    {
        Action<JsonObject>[] mutations =
        [
            schema => schema["$defs"]!["source"]!["additionalProperties"] = true,
            schema => schema["$defs"]!["source"]!["properties"]!["schemaPath"]!["maxLength"] = 257,
            schema => schema["$defs"]!["diagnostic"]!.AsObject().Remove("not"),
            schema => schema["$defs"]!["correction"]!["properties"]!["segments"]!["maxItems"] = 33,
            schema => schema["$defs"]!["correctionSegment"]!.AsObject().Remove("oneOf"),
            schema => schema["$defs"]!["correctionSegment"]!["properties"]!["index"]!["maximum"] = 4096,
            schema => schema["$defs"]!["schema"]!["properties"]!["answerContractVersion"]!["const"] = "unsupported",
            schema => schema["$defs"]!["schema"]!["properties"]!["document"]!["$ref"] = "#/$defs/source",
            schema => schema["$defs"]!["schema"]!.AsObject().Remove("oneOf")
        ];
        foreach (Action<JsonObject> mutation in mutations)
        {
            JsonObject schema = CliMachineSchema.ParseSchema(CliCommandSchemaMetadata.GenerateSchema());
            mutation(schema);
            await Assert.That(CliMachineSchema.InspectSchema(schema).Count).IsGreaterThan(0);
        }
    }

    private static JsonObject SourceLocation() => new()
    {
        ["schemaPath"] = "/configuration/properties/a~1b~0c",
        ["documentIndex"] = 0,
        ["startLine"] = 1,
        ["startColumn"] = 2,
        ["endLine"] = 1,
        ["endColumn"] = 3
    };

    private static JsonObject CorrectionLocation() => new()
    {
        ["inputRevision"] = long.MaxValue,
        ["fieldId"] = "",
        ["segments"] = new JsonArray(
            new JsonObject { ["kind"] = "property", ["propertyName"] = "" },
            new JsonObject { ["kind"] = "arrayRow", ["index"] = 0 },
            new JsonObject { ["kind"] = "mapEntry", ["index"] = 4095 })
    };

    private static JsonObject AddDiagnostic(JsonObject root)
    {
        var diagnostic = new JsonObject { ["code"] = "invalid-source", ["path"] = "", ["severity"] = "error" };
        root["diagnostics"] = new JsonArray(diagnostic);
        root["diagnosticsTotal"] = 1;
        return diagnostic;
    }

    private static void AddSchemaDiscovery(JsonObject root, string kind)
    {
        string id = CliContractSpecification.SchemaIds[kind];
        // This literal ordering is canonical independently of the production canonicalizer.
        string document = $$"""{"$id":"{{id}}","$schema":"https://json-schema.org/draft/2020-12/schema","type":"object"}""";
        root["invocation"]!["commandFamily"] = "schema";
        root["invocation"]!["operation"] = "export";
        root["schema"] = new JsonObject
        {
            ["kind"] = kind,
            ["id"] = id,
            ["digest"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(document))),
            ["profile"] = "bounded-v0.0.1",
            ["authoringContractVersion"] = "0.0.1",
            ["runtimeSchemaVersion"] = "0.0.1",
            ["answerContractVersion"] = "0.0.1",
            ["capabilities"] = new JsonArray("schema.object"),
            ["document"] = JsonNode.Parse(document)
        };
    }

    [Test]
    public async Task SchemaVerifierRejectsUndeclaredArtifactOperation()
    {
        JsonObject schema = CliMachineSchema.ParseSchema(CliCommandSchemaMetadata.GenerateSchema());
        JsonNode artifact = schema["_metadata"]!["commands"]!.AsArray()
            .Single(command => command!["name"]!.GetValue<string>() == "artifact")!;
        artifact["operations"]![0]!["name"] = "apply";
        await Assert.That(CliMachineSchema.InspectSchema(schema))
            .Contains("schema-operation-vocabulary");
    }

    [Test]
    public async Task SchemaVerifierRejectsLegacySummaryShapesAndUnboundedInlineDiagnostics()
    {
        JsonObject legacy = CliMachineSchema.ParseSchema(CliCommandSchemaMetadata.GenerateSchema());
        legacy["$defs"]!["artifact"]!["properties"]!["coverage"] = new JsonObject { ["$ref"] = "#/$defs/coverage" };
        await Assert.That(CliMachineSchema.InspectSchema(legacy)).Contains("schema-object-contract:$.artifacts[]");
        JsonObject unbounded = CliMachineSchema.ParseSchema(CliCommandSchemaMetadata.GenerateSchema());
        unbounded["properties"]!["diagnostics"]!["maxItems"] = 128;
        await Assert.That(CliMachineSchema.InspectSchema(unbounded)).Contains("schema-response-bounds");
    }

    [Test]
    public async Task CompiledCliClosureHasNoEventOrTransportAssembly()
    {
        var pending = new Queue<System.Reflection.Assembly>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        pending.Enqueue(typeof(CliApplication).Assembly);
        while (pending.TryDequeue(out var assembly))
        {
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                string name = reference.Name!;
                await Assert.That(name.StartsWith("Event.", StringComparison.Ordinal)
                    || name.StartsWith("Explore.", StringComparison.Ordinal)
                    || name.Contains("Wire.Contracts", StringComparison.Ordinal)
                    || name.Contains("SetupLive", StringComparison.Ordinal)).IsFalse();
                if (name.StartsWith("Configurator.", StringComparison.Ordinal) && visited.Add(name))
                    pending.Enqueue(System.Reflection.Assembly.Load(reference));
            }
        }
        await Assert.That(typeof(CliApplication).Assembly.EntryPoint).IsNotNull();
        await Assert.That(CliExecutableMarker.ExecutableName).IsEqualTo("islamu-configurator");
    }

    [Test]
    public async Task MachineReadinessNeverClaimsHostAcceptance()
    {
        var io = new CliFixture();
        await Assert.That(await io.ArtifactAsync("validate").ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
        using JsonDocument result = JsonDocument.Parse(io.StandardOutput);
        await Assert.That(result.RootElement.GetProperty("readiness").GetProperty("state").GetString()).IsEqualTo("incomplete");
        await Assert.That(result.RootElement.GetProperty("readiness").GetProperty("missingCount").GetInt32()).IsGreaterThan(0);
        await Assert.That(result.RootElement.GetProperty("targetAcceptance").GetString()).IsEqualTo("unassessed");
        await Assert.That(result.RootElement.GetProperty("artifacts")[0].GetProperty("sensitivity").GetString())
            .IsEqualTo("restricted");
    }
}
