using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Configurator.Cli.Tests;

internal sealed class CliExecutableRouteTests
{
    // Literal public-contract cases. Registry enumeration below detects omissions only.
    private static readonly Route[] Routes =
    [
        new() { Path = "info" },
        new() { Path = "schema list" },
        new() { Path = "schema export", Options = "--kind command" },
        new() { Path = "catalogue list", Options = "--definition definition.json --output result.json", Required = "definition output", Kind = "catalogue", Intent = "output", Status = "written" },
        new() { Path = "catalogue describe", Options = "--definition definition.json --key service.name --output result.json", Required = "definition key output", Kind = "catalogue", Intent = "output", Status = "written" },
        new() { Path = "artifact create", Options = "--definition definition.json --artifact config --input answers.json --output result.json", Required = "definition artifact input output", Kind = "definition-artifact", Intent = "output", Status = "written" },
        new() { Path = "artifact validate", Options = "--definition definition.json --artifact config --input answers.json", Required = "definition artifact input", Kind = "definition-artifact", Intent = "input", Status = "none" },
        new() { Path = "artifact diff", Options = "--definition definition.json --artifact config --input answers.json --baseline baseline.json", Required = "definition artifact input baseline" },
        new() { Path = "artifact coverage", Options = "--definition definition.json --artifact config --input answers.json", Required = "definition artifact input" },
        new() { Path = "artifact import", Options = "--definition definition.json --artifact request --input answers.json --output result.json --expected-revision absent --revision-field expectedRevision", Required = "definition artifact input output expected-revision revision-field", Kind = "definition-artifact", Intent = "output", Status = "written" },
        new() { Path = "artifact check-existing", Options = "--definition definition.json --artifact config --input existing.json", Required = "definition artifact input" },
        new() { Path = "artifact compare", Options = "--definition definition.json --artifact config --input existing.json", Required = "definition artifact input" },
        new() { Path = "artifact prefill", Options = "--definition definition.json --artifact config --input existing.json --output result.json", Required = "definition artifact input output", Kind = "answer-snapshot", Intent = "output", Status = "written" },
        new() { Path = "artifact bundle-check", Options = "--definition definition.json --artifact config --artifact yaml --input answers.json", Required = "definition artifact input", Kind = "definition-artifact", Intent = "none", Status = "none", Count = 2 },
        new() { Path = "artifact bundle-create", Options = "--definition definition.json --artifact config --artifact yaml --input answers.json --output bundle", Required = "definition artifact input output", Kind = "definition-artifact", Intent = "output", Status = "written", Count = 2 },
        new() { Path = "doctor", Kind = "doctor-report", Intent = "none", Status = "none" },
        new() { Path = "definition init", Options = "--root {root} --project-id example.route --name Route --application-version 1", Required = "project-id name application-version", Kind = "authoring-source", Intent = "output", Status = "written" },
        new() { Path = "definition check", Options = "--source {source}", Kind = "compiled-definition", Intent = "input", Status = "none" },
        new() { Path = "definition lint", Options = "--source {source} --detail diagnostics", Kind = "compiled-definition", Intent = "input", Status = "none" },
        new() { Path = "definition describe", Options = "--source {source}" },
        new() { Path = "definition build", Options = "--source {source}", Kind = "compiled-definition", Intent = "output", Status = "written" },
        new() { Path = "definition revise", Options = "--source {source} --output {candidate}", Kind = "authoring-source", Intent = "output", Status = "written" },
        new() { Path = "secret generate", Options = "--definition definition.json --pointer /password --input answers.json --output result.json", Required = "definition pointer input output", Kind = "answer-snapshot", Intent = "output", Status = "written" },
        new() { Path = "secret derive", Options = "--definition definition.json --pointer /password --input answers.json --output result.json --secret-input-file secret.txt", Required = "definition pointer input output", Kind = "answer-snapshot", Intent = "output", Status = "written" },
        new() { Path = "definition answer-schema", Options = "--definition definition.json --output result.json", Required = "definition output", Kind = "answer-schema", Intent = "output", Status = "written" }
    ];

    // These operations have dedicated behavioral suites with their own input and custody fixtures.
    // Keep this literal list independent of the registry so a new route cannot silently escape coverage.
    private static readonly string[] DedicatedRoutes =
    [
        "definition inspect", // DefinitionWorkflowInspectionTests
        "definition diff", "definition test", // CliDefinitionTests & CliInstalledAdoptionTests
        "profile adopt", "profile diff", "profile inspect", "profile list",
        "profile recovery-check", "profile save", "profile slots", "profile unlock",
        "profile upgrade-plan" // CliProfileCommandTests
    ];

    [Test]
    public async Task EveryExecutableRegistrationHasAnIndependentBehavioralCase()
    {
        string[] actual = CliCommandRegistry.Families.SelectMany(family => family.Operations.Select(operation =>
            family.Name is "doctor" or "info" ? family.Name : family.Name + " " + operation.Name)).Order(StringComparer.Ordinal).ToArray();
        await Assert.That(actual).IsEquivalentTo(Routes.Select(route => route.Path)
            .Concat(DedicatedRoutes).Order(StringComparer.Ordinal).ToArray());
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    [Arguments(4)]
    [Arguments(5)]
    [Arguments(6)]
    [Arguments(7)]
    [Arguments(8)]
    [Arguments(9)]
    [Arguments(10)]
    [Arguments(11)]
    [Arguments(12)]
    [Arguments(13)]
    [Arguments(14)]
    [Arguments(15)]
    [Arguments(16)]
    [Arguments(17)]
    [Arguments(18)]
    [Arguments(19)]
    [Arguments(20)]
    [Arguments(21)]
    [Arguments(22)]
    [Arguments(23)]
    [Arguments(24)]
    public async Task ExecutableRouteHonorsIndependentInputEffectAndReceiptContract(int index)
    {
        Route route = Routes[index];
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-routes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string source = Path.Combine(path1: directory, path2: "source.json");
            string candidate = Path.Combine(path1: directory, path2: "candidate.json");
            await File.WriteAllTextAsync(path: source, contents: CliFixture.Definition).ConfigureAwait(continueOnCapturedContext: true);
            var fixture = new CliFixture { AuthoringFiles = new PublicDefinitionFiles() };
            fixture.Files["existing.json"] = """{"enabled":true,"name":"private-answer-marker"}"""u8.ToArray();
            fixture.Files["secret.txt"] = "abc"u8.ToArray();
            if (route.Path.StartsWith("secret ", StringComparison.Ordinal))
            {
                JsonObject definition = JsonNode.Parse(CliFixture.Definition)!.AsObject();
                definition["configuration"]!["properties"]!["password"] = JsonNode.Parse(
                    route.Path == "secret generate"
                        ? """{"type":"string","x-configurator":{"sensitivity":"secret","secret":{"kind":"password","acquisition":"local","generation":{"length":32}}}}"""
                        : """{"type":"string","x-configurator":{"sensitivity":"secret","secret":{"kind":"digest","acquisition":"local","algorithm":"SHA256","encoding":"hex","generation":{"input":"entered"}}}}""");
                fixture.Files["definition.json"] = Encoding.UTF8.GetBytes(definition.ToJsonString());
            }
            if (route.Path == "definition revise")
            {
                await Assert.That(await fixture.RunAsync("definition", "build", "--source", source, "--machine").ConfigureAwait(continueOnCapturedContext: true))
                    .IsEqualTo(CliExitCode.Success);
                await File.WriteAllTextAsync(path: source, contents: CliFixture.Definition.Replace(oldValue: "Example service", newValue: "Revised service", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
            }
            byte[] originalSource = await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true);
            Dictionary<string, byte[]> before = fixture.Files.ToDictionary(item => item.Key, item => item.Value.ToArray());
            string[] options = route.Options.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(value => value.Replace(oldValue: "{root}", newValue: directory, StringComparison.Ordinal)
                    .Replace(oldValue: "{source}", newValue: source, StringComparison.Ordinal)
                    .Replace(oldValue: "{candidate}", newValue: candidate, StringComparison.Ordinal)).ToArray();
            string[] arguments = [.. route.Path.Split(' '), .. options, "--machine"];

            await Assert.That(await fixture.RunAsync(arguments).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
            await CheckEnvelope(fixture, 0).ConfigureAwait(continueOnCapturedContext: true);
            using (JsonDocument receipt = JsonDocument.Parse(fixture.StandardOutput))
            {
                JsonElement root = receipt.RootElement;
                await Assert.That(root.GetProperty("invocation").GetProperty("commandFamily").GetString()).IsEqualTo(route.Path.Split(' ')[0]);
                await Assert.That(root.GetProperty("invocation").GetProperty("operation").GetString()).IsEqualTo(route.Path.Split(' ').Last());
                await Assert.That(root.GetProperty("completion").GetString()).IsEqualTo("completed");
                JsonElement artifacts = root.GetProperty("artifacts");
                await Assert.That(artifacts.GetArrayLength()).IsEqualTo(route.Kind is null ? 0 : route.Count);
                foreach (JsonElement artifact in artifacts.EnumerateArray())
                {
                    await Assert.That(artifact.GetProperty("kind").GetString()).IsEqualTo(route.Kind);
                    await Assert.That(artifact.GetProperty("pathIntent").GetString()).IsEqualTo(route.Intent);
                    await Assert.That(artifact.GetProperty("writeStatus").GetString()).IsEqualTo(route.Status);
                    await Assert.That(artifact.GetProperty("sensitivity").GetString())
                        .IsEqualTo(route.Path.StartsWith("catalogue ", StringComparison.Ordinal)
                            || route.Path.StartsWith("definition ", StringComparison.Ordinal) || route.Path == "doctor" ? "public" : "restricted");
                }
                if (route.Path == "schema export")
                    await Assert.That(root.GetProperty("schema").GetProperty("id").GetString()).IsEqualTo("urn:islamu:configurator:cli:v0.0.1");
                if (route.Path == "schema list")
                    await Assert.That(root.GetProperty("schemaCatalog").GetProperty("schemas").GetArrayLength()).IsEqualTo(6);
                if (route.Path == "definition describe")
                    await Assert.That(root.GetProperty("definitionDescription").GetProperty("fields").GetArrayLength()).IsGreaterThan(0);
                if (route.Path == "artifact compare")
                {
                    await Assert.That(root.GetProperty("assessment").GetProperty("compatibility").GetString()).IsEqualTo("compatible");
                    await Assert.That(root.GetProperty("assessment").GetProperty("coverage").GetString()).IsEqualTo("complete");
                }
                if (route.Path == "definition lint")
                    await Assert.That(root.GetProperty("detail").GetProperty("kind").GetString()).IsEqualTo("diagnostics");
            }
            foreach ((string path, byte[] bytes) in before)
                await Assert.That(fixture.Files[path].SequenceEqual(bytes)).IsTrue();
            await Assert.That((await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)).SequenceEqual(originalSource)).IsTrue();
            string[] added = fixture.Files.Keys.Except(before.Keys).Order(StringComparer.Ordinal).ToArray();
            await Assert.That(added).IsEquivalentTo(route.Path == "artifact bundle-create"
                ? new[] { Path.Combine(path1: "bundle", path2: "service.json"), Path.Combine(path1: "bundle", path2: "service.yaml") }
                : route.Status == "written" && (!route.Path.StartsWith("definition ", StringComparison.Ordinal)
                    || route.Path == "definition answer-schema") ? ["result.json"] : []);
            if (route.Path == "artifact create")
                await Assert.That(Encoding.UTF8.GetString(fixture.Files["result.json"])).IsEqualTo("""{"enabled":true,"name":"private-answer-marker"}""");
            if (route.Path == "artifact import")
                await Assert.That(Encoding.UTF8.GetString(fixture.Files["result.json"])).IsEqualTo("""{"expectedRevision":"absent","name":"private-answer-marker"}""");
            if (route.Path == "secret derive")
            {
                using JsonDocument answers = JsonDocument.Parse(fixture.Files["result.json"]);
                await Assert.That(answers.RootElement.GetProperty("values").GetProperty("password").GetString())
                    .IsEqualTo("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
            }
            if (route.Path == "definition init")
                await Assert.That(File.Exists(Path.Combine(path1: directory, path2: "configurator.yaml"))).IsTrue();
            if (route.Path == "definition build")
                await Assert.That(File.Exists(Path.Combine(directory, "dist", "configurator", "revisions", "1.json"))).IsTrue();
            if (route.Path == "definition revise")
                await Assert.That(File.Exists(candidate)).IsTrue();

            // Each required input is removed independently; repeated artifact selection is removed as a group.
            foreach (string required in route.Required.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var missing = new List<string>();
                for (int position = 0; position < options.Length; position++)
                {
                    if (options[position] == "--" + required) { position++; continue; }
                    missing.Add(options[position]);
                }
                await Assert.That(await fixture.RunAsync([.. route.Path.Split(' '), .. missing, "--machine"]).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Usage);
                await CheckEnvelope(fixture, 64).ConfigureAwait(continueOnCapturedContext: true);
            }
            foreach (string[] invalid in new[] { new[] { "--unknown-route-option", "synthetic-private-option" }, new[] { "--text" }, new[] { "--machine" } })
            {
                await Assert.That(await fixture.RunAsync([.. arguments, .. invalid]).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Usage);
                await CheckEnvelope(fixture, 64).ConfigureAwait(continueOnCapturedContext: true);
            }
            await Assert.That(fixture.Files.Keys.Order(StringComparer.Ordinal).ToArray())
                .IsEquivalentTo(before.Keys.Concat(added).Order(StringComparer.Ordinal).ToArray());
            if (options.Contains("--definition", StringComparer.Ordinal))
            {
                // Valid grammar with malformed data must reach the data boundary, without publishing.
                fixture.Files["definition.json"] = "{"u8.ToArray();
                await Assert.That(await fixture.RunAsync(arguments).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
                await CheckEnvelope(fixture, 65).ConfigureAwait(continueOnCapturedContext: true);
            }
            if (options.Contains("--source", StringComparer.Ordinal))
            {
                await File.WriteAllTextAsync(path: source, contents: "{").ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(await fixture.RunAsync(arguments).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Data);
                await CheckEnvelope(fixture, 65).ConfigureAwait(continueOnCapturedContext: true);
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static async Task CheckEnvelope(CliFixture fixture, int exit)
    {
        await Assert.That(fixture.StandardError).IsEmpty();
        await Assert.That(CliMachineContractVerifier.Validate(fixture.StandardOutput)).IsEmpty();
        await Assert.That(fixture.StandardOutput.Count(value => value == (byte)'\n')).IsEqualTo(1);
        string output = Encoding.UTF8.GetString(fixture.StandardOutput);
        await Assert.That(output).DoesNotContain("private-answer-marker");
        await Assert.That(output).DoesNotContain("synthetic-private-option");
        await Assert.That(output).DoesNotContain("configurator-routes-");
        using JsonDocument receipt = JsonDocument.Parse(fixture.StandardOutput);
        await Assert.That(receipt.RootElement.GetProperty("exitCode").GetInt32()).IsEqualTo(exit);
        await Assert.That(receipt.RootElement.GetProperty("targetAcceptance").GetString()).IsEqualTo("unassessed");
        await Assert.That(receipt.RootElement.GetProperty("delivery").GetString()).IsEqualTo("attempt");
    }

    private sealed record Route
    {
        internal required string Path { get; init; }
        internal string Options { get; init; } = "";
        internal string Required { get; init; } = "";
        internal string? Kind { get; init; }
        internal string? Intent { get; init; }
        internal string? Status { get; init; }
        internal int Count { get; init; } = 1;
    }
}
