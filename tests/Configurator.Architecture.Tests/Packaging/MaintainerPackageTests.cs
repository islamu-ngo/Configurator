using System.Text;
using System.Text.Json;
using Configurator.Core.Definitions;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Configurator.Architecture.Tests;

[Category("Packaging")]
internal sealed class MaintainerPackageTests
{
    [Test]
    public async Task InstalledCliValidatesAndEnforcesHostProtectedCreateContract()
    {
        string package = ReleaseTestPaths.NativeCliPackage;
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-installed-cli-" + Guid.NewGuid().ToString("N"));
        await Assert.That(Path.GetRelativePath(relativeTo: ReleaseTestPaths.Root, path: directory)
            .StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)).IsTrue();
        Directory.CreateDirectory(directory);
        try
        {
            string installed = Path.Combine(path1: directory, path2: "installed");
            Directory.CreateDirectory(installed);
            foreach (string source in Directory.EnumerateDirectories(path: package, searchPattern: "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(path1: installed, path2: Path.GetRelativePath(relativeTo: package, path: source)));
            foreach (string source in Directory.EnumerateFiles(path: package, searchPattern: "*", SearchOption.AllDirectories))
                File.Copy(sourceFileName: source, destFileName: Path.Combine(path1: installed, path2: Path.GetRelativePath(relativeTo: package, path: source)));
            string executable = Path.Combine(path1: installed, path2: ReleaseTestPaths.CliExecutableName);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(executable, File.GetUnixFileMode(Path.Combine(path1: package, path2: ReleaseTestPaths.CliExecutableName)));

            string workspace = Path.Combine(path1: directory, path2: "workspace");
            Directory.CreateDirectory(workspace);
            byte[] definition = """
                {"schemaVersion":"0.0.1","profile":"bounded-v0.0.1","familyId":"ac899fc7-d7f7-4ef3-9926-7f447387fe8c",
                 "revision":1,"project":{"id":"example.service","name":"Installed service","publisher":"example"},"applicationVersions":["1.0"],
                 "entryPoints":["setup"],"locales":["en"],
                 "requiredCapabilities":["projection.copy","projection.object","schema.object","schema.string"],
                 "configuration":{"type":"object","additionalProperties":false,"required":["service.name"],"properties":{
                    "service.name":{"type":"string","title":"Service name","x-configurator":{"sensitivity":"sensitive","detail":"standard"}}}},
                 "artifacts":[{"id":"config","format":"json","fileName":"service.json",
                    "targetUpdateMode":"create","restartRequirement":"process",
                    "projection":{"op":"object","members":{"name":{"op":"copy","reference":{"scope":"root","path":"/service.name"}}}}}]}
                """u8.ToArray();
            _ = DefinitionCodec.ParseJson(definition);
            await File.WriteAllBytesAsync(Path.Combine(path1: workspace, path2: "definition.json"), definition).ConfigureAwait(continueOnCapturedContext: true);
            string answers = Path.Combine(path1: workspace, path2: "answers.json");
            await File.WriteAllTextAsync(path: answers, contents: """{"answerContractVersion":"0.0.1","values":{"service.name":"synthetic-installed-service"},"omitted":[]}""").ConfigureAwait(continueOnCapturedContext: true);
            string artifact = Path.Combine(path1: workspace, path2: "service.json");
            byte[] expected = """{"name":"synthetic-installed-service"}"""u8.ToArray();

            var validate = await ReleaseTestPaths.RunInDirectory(workingDirectory: workspace, executable: executable, "artifact", "validate",
                "--definition", "definition.json", "--artifact", "config", "--input", "answers.json", "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await AssertInstalledReceipt(validate, "validate", 0, "none", expected).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(File.Exists(artifact)).IsFalse();

            string[] create = ["artifact", "create", "--definition", "definition.json", "--artifact", "config",
                "--input", "answers.json", "--output", "service.json", "--machine"];
            var written = await ReleaseTestPaths.RunInDirectory(workingDirectory: workspace, executable: executable, create).ConfigureAwait(continueOnCapturedContext: true);
            if (!OperatingSystem.IsLinux())
            {
                await AssertInstalledReceipt(written, "create", 74, "blocked", expected).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(File.Exists(artifact)).IsFalse();
                await Assert.That(Directory.GetFiles(workspace).Length).IsEqualTo(2);
                Console.WriteLine($"COHORT installed-protected-create unsupported-refusal-verified rid={ReleaseTestPaths.NativeCliRid}");
                return;
            }
            await AssertInstalledReceipt(written, "create", 0, "written", expected).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That((await File.ReadAllBytesAsync(artifact).ConfigureAwait(continueOnCapturedContext: true)).SequenceEqual(expected)).IsTrue();
            await Assert.That(File.GetUnixFileMode(artifact)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);

            await File.WriteAllTextAsync(path: answers, contents: """{"answerContractVersion":"0.0.1","values":{"service.name":"synthetic-replacement"},"omitted":[]}""").ConfigureAwait(continueOnCapturedContext: true);
            var conflict = await ReleaseTestPaths.RunInDirectory(workingDirectory: workspace, executable: executable, create).ConfigureAwait(continueOnCapturedContext: true);
            await AssertInstalledReceipt(conflict, "create", 74, "conflict", """{"name":"synthetic-replacement"}"""u8.ToArray()).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That((await File.ReadAllBytesAsync(artifact).ConfigureAwait(continueOnCapturedContext: true)).SequenceEqual(expected)).IsTrue();
            await Assert.That(File.GetUnixFileMode(artifact)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Console.WriteLine($"COHORT installed-protected-create executed-create-and-conflict rid={ReleaseTestPaths.NativeCliRid}");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task AssertInstalledReceipt((int ExitCode, string Output, string StandardError) result,
        string operation, int exitCode, string writeStatus, byte[] expectedArtifact)
    {
        await Assert.That(result.ExitCode).IsEqualTo(exitCode);
        await Assert.That(result.StandardError).IsEmpty();
        await Assert.That(Encoding.UTF8.GetByteCount(result.Output)).IsLessThanOrEqualTo(65_536);
        await Assert.That(result.Output.EndsWith('\n')).IsTrue();
        await Assert.That(result.Output.Count(character => character == '\n')).IsEqualTo(1);
        using JsonDocument receipt = JsonDocument.Parse(result.Output);
        JsonElement root = receipt.RootElement;
        await Assert.That(root.GetProperty("schemaVersion").GetString()).IsEqualTo("islamu-configurator-command/v0.0.1");
        await Assert.That(root.GetProperty("invocation").GetProperty("commandFamily").GetString()).IsEqualTo("artifact");
        await Assert.That(root.GetProperty("invocation").GetProperty("operation").GetString()).IsEqualTo(operation);
        await Assert.That(root.GetProperty("exitCode").GetInt32()).IsEqualTo(exitCode);
        await Assert.That(root.GetProperty("completion").GetString()).IsEqualTo(exitCode == 0 ? "completed" : "failed");
        await Assert.That(root.GetProperty("preparation").GetString()).IsEqualTo("ready");
        await Assert.That(root.GetProperty("targetAcceptance").GetString()).IsEqualTo("unassessed");
        await Assert.That(root.GetProperty("delivery").GetString()).IsEqualTo("attempt");
        await Assert.That(root.GetProperty("artifacts").GetArrayLength()).IsEqualTo(1);
        JsonElement output = root.GetProperty("artifacts")[0];
        await Assert.That(output.GetProperty("id").GetString()).IsEqualTo("config");
        await Assert.That(output.GetProperty("sensitivity").GetString()).IsEqualTo("restricted");
        await Assert.That(output.GetProperty("digest").GetString()).IsEqualTo(ReleaseTestPaths.Hash(expectedArtifact));
        await Assert.That(output.GetProperty("writeStatus").GetString()).IsEqualTo(writeStatus);
        await Assert.That(output.GetProperty("installation").GetString())
            .IsEqualTo(operation == "validate" ? "not-applicable" : writeStatus == "written" ? "established" : "not-established");
        await Assert.That(output.GetProperty("verification").GetString())
            .IsEqualTo(operation == "validate" ? "not-applicable" : writeStatus == "written" ? "succeeded" : "not-attempted");
        await Assert.That(result.Output.Contains("synthetic-", StringComparison.Ordinal)).IsFalse();
        await Assert.That(result.Output.Contains("configurator-installed-cli-", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    [Arguments("authoring", "configurator-authoring.schema.json", "urn:islamu:configurator:authoring:v0.0.1")]
    [Arguments("runtime", "setup-definition.schema.json", "urn:islamu:configurator:setup-definition:v0.0.1")]
    [Arguments("answers", "configurator-answers.schema.json", "urn:islamu:configurator:answers:v0.0.1")]
    [Arguments("command", "configurator-cli.schema.json", "urn:islamu:configurator:cli:v0.0.1")]
    public async Task PublishedCliSchemaDiscoveryMatchesDistributedContract(string kind, string fileName, string id)
    {
        string package = ReleaseTestPaths.NativeCliPackage;
        string executable = Path.Combine(path1: package, path2: ReleaseTestPaths.CliExecutableName);
        var result = await ReleaseTestPaths.RunInDirectory(workingDirectory: package, executable: executable,
            "schema", "export", "--kind", kind, "--machine").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        await Assert.That(result.StandardError).IsEmpty();
        await Assert.That(Encoding.UTF8.GetByteCount(result.Output)).IsLessThanOrEqualTo(65_536);
        await Assert.That(result.Output.EndsWith('\n')).IsTrue();
        await Assert.That(result.Output.Count(character => character == '\n')).IsEqualTo(1);
        using JsonDocument receipt = JsonDocument.Parse(result.Output);
        JsonElement root = receipt.RootElement;
        await Assert.That(root.GetProperty("schemaVersion").GetString()).IsEqualTo("islamu-configurator-command/v0.0.1");
        await Assert.That(root.GetProperty("invocation").GetProperty("commandFamily").GetString()).IsEqualTo("schema");
        await Assert.That(root.GetProperty("invocation").GetProperty("operation").GetString()).IsEqualTo("export");
        await Assert.That(root.GetProperty("exitCode").GetInt32()).IsEqualTo(0);
        await Assert.That(root.GetProperty("targetAcceptance").GetString()).IsEqualTo("unassessed");
        await Assert.That(root.GetProperty("artifacts").EnumerateArray()).IsEmpty();
        JsonElement schema = root.GetProperty("schema");
        await Assert.That(schema.GetProperty("kind").GetString()).IsEqualTo(kind);
        await Assert.That(schema.GetProperty("id").GetString()).IsEqualTo(id);
        await Assert.That(schema.GetProperty("profile").GetString()).IsEqualTo("bounded-v0.0.1");
        await Assert.That(schema.GetProperty("authoringContractVersion").GetString()).IsEqualTo("0.0.1");
        await Assert.That(schema.GetProperty("runtimeSchemaVersion").GetString()).IsEqualTo("0.0.1");
        await Assert.That(schema.GetProperty("answerContractVersion").GetString()).IsEqualTo("0.0.1");
        byte[] distributedBytes = await File.ReadAllBytesAsync(Path.Combine(path1: package, path2: "schemas", path3: fileName)).ConfigureAwait(continueOnCapturedContext: true);
        using JsonDocument distributed = JsonDocument.Parse(distributedBytes);
        await Assert.That(distributed.RootElement.GetProperty("$id").GetString()).IsEqualTo(id);
        await Assert.That(JsonElement.DeepEquals(element1: schema.GetProperty("document"), element2: distributed.RootElement)).IsTrue();
        await Assert.That(schema.GetProperty("digest").GetString())
            .IsEqualTo(ReleaseTestPaths.Hash(DefinitionProfile.CanonicalizeJson(distributedBytes)));
        using JsonDocument runtime = JsonDocument.Parse(
            await File.ReadAllBytesAsync(Path.Combine(path1: package, path2: "schemas/setup-definition.schema.json")).ConfigureAwait(continueOnCapturedContext: true));
        await Assert.That(schema.GetProperty("capabilities").EnumerateArray().Select(item => item.GetString()))
            .IsEquivalentTo(runtime.RootElement.GetProperty("properties").GetProperty("requiredCapabilities")
                .GetProperty("items").GetProperty("enum").EnumerateArray().Select(item => item.GetString()));
    }

    [Test]
    public async Task PublishedCliCompilesOneSourceWithoutStoreAndRetainsImmutableRelease()
    {
        string package = ReleaseTestPaths.NativeCliPackage;
        string executable = Path.Combine(path1: package, path2: ReleaseTestPaths.CliExecutableName);
        foreach (string relative in new[] { "schemas/configurator-authoring.schema.json",
            "skills/configurator-integrate/SKILL.md", "skills/configurator-integrate/resources/authoring.md",
            "skills/configurator-integrate/resources/schema-import.md", "skills/configurator-integrate/resources/store-contribution.md" })
        {
            string distributed = Path.Combine(path1: package, path2: relative);
            await Assert.That(File.Exists(distributed)).IsTrue().Because(relative);
            await Assert.That(ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(distributed).ConfigureAwait(continueOnCapturedContext: true)))
                .IsEqualTo(ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(Path.Combine(path1: ReleaseTestPaths.Root, path2: relative)).ConfigureAwait(continueOnCapturedContext: true)));
        }

        string directory = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-maintainer-package-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string source = Path.Combine(path1: directory, path2: "configurator.json");
            string output = Path.Combine(path1: directory, path2: "release.json");
            await File.WriteAllTextAsync(path: source, contents: """
                {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
                 "identity":{"familyId":"d8b0a60f-27ee-4262-a2b3-3af0e12d5034","revision":1},
                 "project":{"id":"example.service","name":"Example Service"},
                 "applicationVersions":["1.0.0"],
                 "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
                    "properties":{"SERVICE_PORT":{"type":"integer","minimum":1,"maximum":65535,
                    "x-configurator":{"sensitivity":"public","initialValue":8080}}}},
                 "outputs":{".env":{"format":"dotenv","bindings":{"SERVICE_PORT":{"scope":"root","path":"/SERVICE_PORT"}}}}}
                """).ConfigureAwait(continueOnCapturedContext: true);
            byte[] original = await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true);
            var check = await ReleaseTestPaths.Run(executable, "definition", "check", "--source", source, "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(check.ExitCode).IsEqualTo(0).Because(check.Output);
            using (JsonDocument result = JsonDocument.Parse(check.Output))
            {
                await Assert.That(result.RootElement.GetProperty("schemaVersion").GetString())
                    .IsEqualTo("islamu-configurator-command/v0.0.1");
                await Assert.That(result.RootElement.GetProperty("authoringContractVersion").GetString()).IsEqualTo("0.0.1");
                await Assert.That(result.RootElement.GetProperty("runtimeSchemaVersion").GetString()).IsEqualTo("0.0.1");
            }
            await Assert.That(ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(source).ConfigureAwait(continueOnCapturedContext: true)))
                .IsEqualTo(ReleaseTestPaths.Hash(original));

            var build = await ReleaseTestPaths.Run(executable, "definition", "build", "--source", source, "--output", output, "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(build.ExitCode).IsEqualTo(0).Because(build.Output);
            byte[] compiled = await File.ReadAllBytesAsync(output).ConfigureAwait(continueOnCapturedContext: true);
            Definition admitted = DefinitionCodec.ParseJson(compiled);
            await Assert.That(admitted.ApplicationId).IsEqualTo("example.service");
            await Assert.That(admitted.Preparation.Fields.Single().Id).IsEqualTo(DefinitionFieldId.Parse("SERVICE_PORT"));
            await Assert.That(admitted.ApplicationVersions).IsEquivalentTo(["1.0.0"]);
            await Assert.That(compiled.SequenceEqual(admitted.CanonicalBytes.ToArray())).IsTrue();
            using (JsonDocument receipt = JsonDocument.Parse(build.Output))
            {
                await Assert.That(receipt.RootElement.GetProperty("schemaVersion").GetString())
                    .IsEqualTo("islamu-configurator-command/v0.0.1");
                await Assert.That(receipt.RootElement.GetProperty("artifacts")[0].GetProperty("digest").GetString())
                    .IsEqualTo(ReleaseTestPaths.Hash(compiled));
            }
            var repeat = await ReleaseTestPaths.Run(executable, "definition", "build", "--source", source, "--output", output, "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(repeat.ExitCode).IsEqualTo(0).Because(repeat.Output);
            await Assert.That(ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(output).ConfigureAwait(continueOnCapturedContext: true)))
                .IsEqualTo(ReleaseTestPaths.Hash(compiled));

            await File.WriteAllTextAsync(path: source, contents: (await File.ReadAllTextAsync(source).ConfigureAwait(continueOnCapturedContext: true)).Replace(oldValue: "8080", newValue: "8081", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
            var conflict = await ReleaseTestPaths.Run(executable, "definition", "build", "--source", source, "--output", output, "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(conflict.ExitCode).IsNotEqualTo(0);
            await Assert.That(ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(output).ConfigureAwait(continueOnCapturedContext: true)))
                .IsEqualTo(ReleaseTestPaths.Hash(compiled));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
