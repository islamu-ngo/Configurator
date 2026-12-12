using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Configurator.Cli.Tests;

internal sealed class CliInstalledAdoptionTests
{
    [Test]
    public async Task CompiledCliRunsFullMaintainerAndPreparationWorkflowOutsideRepositoryCheckout()
    {
        string workspace = Path.Combine(path1: Path.GetTempPath(), path2: "islamu-configurator-installed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
        try
        {
            // 1. info --machine outside repository checkout (zero git invocation, 0.0.1 contracts).
            ProcessResult info = await RunCliAsync(workspace, "info", "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(info.ExitCode).IsEqualTo(0);
            await Assert.That(info.StandardError).IsEmpty();
            await Assert.That(CliMachineContractVerifier.Validate(info.StandardOutput)).IsEmpty();
            using (JsonDocument infoDoc = JsonDocument.Parse(info.StandardOutput))
            {
                JsonElement infoObj = infoDoc.RootElement.GetProperty("info");
                await Assert.That(infoObj.GetProperty("authoringContractVersion").GetString()).IsEqualTo("0.0.1");
                await Assert.That(infoObj.GetProperty("runtimeSchemaVersion").GetString()).IsEqualTo("0.0.1");
                await Assert.That(infoObj.GetProperty("fixtureContractVersion").GetString()).IsEqualTo("0.0.1");
                await Assert.That(infoObj.GetProperty("version").GetString()).IsNotEmpty();
            }

            // 2. schema export --kind authoring --text produces valid JSON Schema outside checkout.
            ProcessResult schema = await RunCliAsync(workspace, "schema", "export", "--kind", "authoring", "--text").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(schema.ExitCode).IsEqualTo(0);
            await Assert.That(schema.StandardError).IsEmpty();
            using (JsonDocument schemaDoc = JsonDocument.Parse(schema.StandardOutput))
            {
                await Assert.That(schemaDoc.RootElement.GetProperty("$id").GetString())
                    .IsEqualTo("urn:islamu:configurator:authoring:v0.0.1");
            }

            // 3. definition init creates a valid standalone authoring source in the isolated workspace.
            ProcessResult init = await RunCliAsync(workspace, "definition", "init",
                "--project-id", "acme.worker",
                "--name", "Acme Worker",
                "--application-version", "1.2.0",
                "--format", "json",
                "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(init.ExitCode).IsEqualTo(0);
            await Assert.That(CliMachineContractVerifier.Validate(init.StandardOutput)).IsEmpty();
            string sourcePath = Path.Combine(path1: workspace, path2: "configurator.json");
            await Assert.That(File.Exists(sourcePath)).IsTrue();

            // Enhance scaffolded source with a guided required field and explicit output metadata so lint --quality --strict passes cleanly.
            JsonObject sourceObj = JsonNode.Parse(await File.ReadAllTextAsync(sourcePath).ConfigureAwait(continueOnCapturedContext: true))!.AsObject();
            JsonObject config = sourceObj["configuration"]!.AsObject();
            config["required"] = new JsonArray("applicationName");
            JsonObject properties = config["properties"]!.AsObject();
            properties["applicationName"] = new JsonObject
            {
                ["type"] = "string",
                ["minLength"] = 1,
                ["title"] = "Application name",
                ["description"] = "Display identifier written to the worker configuration file."
            };
            JsonObject outputDef = sourceObj["outputs"]!["config.json"]!.AsObject();
            outputDef["id"] = "config";
            outputDef["targetUpdateMode"] = "replace";
            outputDef["restartRequirement"] = "process";
            await File.WriteAllTextAsync(path: sourcePath, contents: sourceObj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n").ConfigureAwait(continueOnCapturedContext: true);

            // 4. definition check + definition lint --quality --strict.
            ProcessResult check = await RunCliAsync(workspace, "definition", "check", "--source", sourcePath, "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(check.ExitCode).IsEqualTo(0);
            await Assert.That(CliMachineContractVerifier.Validate(check.StandardOutput)).IsEmpty();

            ProcessResult lint = await RunCliAsync(workspace, "definition", "lint", "--source", sourcePath, "--quality", "--strict", "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(lint.ExitCode).IsEqualTo(0);
            await Assert.That(CliMachineContractVerifier.Validate(lint.StandardOutput)).IsEmpty();

            // 5. definition build writes canonical runtime definition.json.
            string builtV1 = Path.Combine(workspace, "dist", "configurator", "revisions", "1.json");
            ProcessResult build = await RunCliAsync(workspace, "definition", "build", "--source", sourcePath, "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(build.ExitCode).IsEqualTo(0);
            await Assert.That(File.Exists(builtV1)).IsTrue();

            // 6. definition describe pages declared fields and artifacts without answers.
            ProcessResult describe = await RunCliAsync(workspace, "definition", "describe", "--source", sourcePath, "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(describe.ExitCode).IsEqualTo(0);
            await Assert.That(CliMachineContractVerifier.Validate(describe.StandardOutput)).IsEmpty();
            using (JsonDocument descDoc = JsonDocument.Parse(describe.StandardOutput))
            {
                await Assert.That(descDoc.RootElement.GetProperty("definitionDescription").GetProperty("total").GetInt32())
                    .IsGreaterThan(0);
            }

            // 7. Edit source (add an optional port), revise to candidate rev 2, and compare via definition diff.
            JsonObject props = sourceObj["configuration"]!["properties"]!.AsObject();
            props["port"] = new JsonObject
            {
                ["type"] = "integer",
                ["minimum"] = 1024,
                ["maximum"] = 65535,
                ["title"] = "Listen port",
                ["description"] = "TCP port bound by the local worker."
            };
            await File.WriteAllTextAsync(path: sourcePath, contents: sourceObj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n").ConfigureAwait(continueOnCapturedContext: true);

            string revisedSource = Path.Combine(path1: workspace, path2: "configurator.rev2.json");
            ProcessResult revise = await RunCliAsync(workspace, "definition", "revise",
                "--source", sourcePath, "--against", builtV1, "--output", revisedSource, "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(revise.ExitCode).IsEqualTo(0);
            await Assert.That(File.Exists(revisedSource)).IsTrue();

            ProcessResult diff = await RunCliAsync(workspace, "definition", "diff",
                "--against", builtV1, "--source", revisedSource, "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(diff.ExitCode).IsEqualTo(0);
            await Assert.That(CliMachineContractVerifier.Validate(diff.StandardOutput)).IsEmpty();
            using (JsonDocument diffDoc = JsonDocument.Parse(diff.StandardOutput))
            {
                await Assert.That(diffDoc.RootElement.GetProperty("revisionDiff").GetProperty("hasBehavioralChanges").GetBoolean()).IsTrue();
                await Assert.That(diffDoc.RootElement.GetProperty("revisionDiff").GetProperty("changes").EnumerateArray()
                    .Any(c => c.GetProperty("category").GetString() == "field-added")).IsTrue();
            }

            // 8. Build rev 2 and execute synthetic fixtures via definition test.
            string builtV2 = Path.Combine(path1: workspace, path2: "definition.v2.json");
            ProcessResult buildV2 = await RunCliAsync(workspace, "definition", "build",
                "--source", revisedSource, "--output", builtV2, "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(buildV2.ExitCode).IsEqualTo(0);

            string fixturesPath = Path.Combine(path1: workspace, path2: "fixtures.json");
            const string artifactId = "config";
            await File.WriteAllTextAsync(path: fixturesPath, contents: $$"""
            {
              "fixtureContractVersion": "0.0.1",
              "cases": [
                {
                  "id": "nominal-worker",
                  "kind": "prepare",
                  "answers": {
                    "answerContractVersion": "0.0.1",
                    "values": { "applicationName": "acme-worker-prod", "port": 8080 },
                    "omitted": []
                  },
                  "expect": {
                    "ready": true,
                    "artifacts": [
                      { "id": "{{artifactId}}", "contentUtf8": "{\"applicationName\":\"acme-worker-prod\",\"port\":8080}" }
                    ]
                  }
                }
              ]
            }
            """).ConfigureAwait(continueOnCapturedContext: true);

            ProcessResult testRun = await RunCliAsync(workspace, "definition", "test",
                "--source", revisedSource, "--fixtures", fixturesPath, "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(testRun.ExitCode).IsEqualTo(0);
            await Assert.That(CliMachineContractVerifier.Validate(testRun.StandardOutput)).IsEmpty();
            using (JsonDocument testDoc = JsonDocument.Parse(testRun.StandardOutput))
            {
                await Assert.That(testDoc.RootElement.GetProperty("fixtureReport").GetProperty("passed").GetBoolean()).IsTrue();
            }

            // 9. artifact create prepares the declared output with exact expected bytes.
            string answersPath = Path.Combine(path1: workspace, path2: "answers.json");
            await File.WriteAllTextAsync(path: answersPath, contents: """{"answerContractVersion":"0.0.1","values":{"applicationName":"acme-worker-prod","port":8080},"omitted":[]}""").ConfigureAwait(continueOnCapturedContext: true);
            string preparedPath = Path.Combine(path1: workspace, path2: "prepared.json");

            ProcessResult create = await RunCliAsync(workspace, "artifact", "create",
                "--definition", builtV2, "--artifact", artifactId,
                "--input", answersPath, "--output", preparedPath, "--machine").ConfigureAwait(continueOnCapturedContext: true);
            if (OperatingSystem.IsLinux())
            {
                await Assert.That(create.ExitCode).IsEqualTo(0);
                await Assert.That(CliMachineContractVerifier.Validate(create.StandardOutput)).IsEmpty();
                await Assert.That(await File.ReadAllTextAsync(preparedPath).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("""{"applicationName":"acme-worker-prod","port":8080}""");
            }
            else
            {
                await Assert.That(create.ExitCode).IsEqualTo(4);
            }
        }
        finally
        {
            if (Directory.Exists(workspace)) Directory.Delete(workspace, recursive: true);
        }
    }

    private static async Task<ProcessResult> RunCliAsync(string workingDirectory, params string[] arguments)
    {
        string binary = Path.Combine(path1: AppContext.BaseDirectory, path2: OperatingSystem.IsWindows() ? "Configurator.Cli.exe" : "Configurator.Cli");
        var startInfo = new ProcessStartInfo
        {
            FileName = File.Exists(binary) ? binary : "dotnet",
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        if (!File.Exists(binary))
            startInfo.ArgumentList.Add(Path.Combine(path1: AppContext.BaseDirectory, path2: "Configurator.Cli.dll"));
        foreach (string arg in arguments)
            startInfo.ArgumentList.Add(arg);

        using Process process = Process.Start(startInfo)!;
        Task<byte[]> outCopy = CliProcessOutput.ReadAllAsync(process.StandardOutput.BaseStream);
        Task<byte[]> errCopy = CliProcessOutput.ReadAllAsync(process.StandardError.BaseStream);
        await Task.WhenAll(outCopy, errCopy, process.WaitForExitAsync()).ConfigureAwait(continueOnCapturedContext: true);
        return new(process.ExitCode, StandardOutput: await outCopy.ConfigureAwait(continueOnCapturedContext: true),
            StandardError: await errCopy.ConfigureAwait(continueOnCapturedContext: true));
    }

    private sealed record ProcessResult(int ExitCode, byte[] StandardOutput, byte[] StandardError);
}
