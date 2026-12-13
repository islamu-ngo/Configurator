using System.Text.Json;
using System.Text.Json.Nodes;

namespace Configurator.Architecture.Tests;

internal sealed partial class BuildInputCaptureTests
{
    [Test]
    [Arguments("valid")]
    [Arguments("destination")]
    [Arguments("recreated")]
    [Arguments("duplicate")]
    [Arguments("missing-array")]
    [Arguments("invocation")]
    [Arguments("recipe")]
    [Arguments("snapshot")]
    [Arguments("pairing")]
    public async Task LifecycleMoveBindsConsumedVersionToFinalPayload(string attack)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "eng/configurator/Configurator.Release.proj", text: """
            <Project><Import Project="$(ConfiguratorCaptureOverrides)" />
              <Target Name="PublishConfigurator">
                <MakeDir Directories="../../artifacts/configurator/cli/linux-x64" />
                <WriteLinesToFile File="../../artifacts/configurator/cli/linux-x64/Configurator.Cli" Lines="synthetic apphost" Overwrite="true" />
                <Move SourceFiles="../../artifacts/configurator/cli/linux-x64/Configurator.Cli"
                  DestinationFiles="../../artifacts/configurator/cli/linux-x64/islamu-configurator" />
              </Target>
            </Project>
            """);
        var captured = await fixture.Capture(project: "eng/configurator/Configurator.Release.proj", target: "PublishConfigurator").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(captured.ExitCode).IsEqualTo(0).Because(captured.Output);
        var record = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))!.AsObject();
        await Assert.That(record["movedInputs"]!.AsArray().Count).IsEqualTo(1);
        var move = record["movedInputs"]![0]!;
        string directory = Path.Combine(path1: fixture.Session, path2: "work/repo/artifacts/configurator/cli/linux-x64");
        switch (attack)
        {
            case "valid":
                var valid = await fixture.VerifyWithoutSdk("--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(valid.ExitCode).IsEqualTo(0).Because(valid.Output);
                return;
            case "destination": await File.AppendAllTextAsync(path: Path.Combine(path1: directory, path2: "islamu-configurator"), contents: "wrong").ConfigureAwait(continueOnCapturedContext: true); break;
            case "recreated": await File.WriteAllTextAsync(path: Path.Combine(path1: directory, path2: "Configurator.Cli"), contents: "synthetic apphost").ConfigureAwait(continueOnCapturedContext: true); break;
            case "duplicate": record["movedInputs"]!.AsArray().Add(move.DeepClone()); break;
            case "missing-array": record.Remove("movedInputs"); break;
            case "invocation": move["invocation"] = "orphan"; break;
            case "recipe": move["recipe"]!["sha256"] = new string('0', 64); break;
            case "snapshot":
                await File.AppendAllTextAsync(path: Path.Combine(path1: fixture.Session, path2: "frozen", path3: move["source"]!["path"]!.GetValue<string>()), contents: "wrong").ConfigureAwait(continueOnCapturedContext: true);
                break;
            case "pairing":
                record["invocations"]!.AsArray().Single(item => item!["id"]!.GetValue<string>() == move["invocation"]!.GetValue<string>())!
                    ["parameters"]!.AsArray().Single(item => item!["name"]!.GetValue<string>() == "DestinationFiles")!
                    ["value"]!["paths"]![0] = "generated/repo/artifacts/configurator/cli/linux-x64/wrong-payload";
                break;
        }
        await File.WriteAllTextAsync(path: fixture.Record, contents: record.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
        await File.WriteAllTextAsync(path: Path.Combine(path1: fixture.Session, path2: "capture.sha256"),
            contents: ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))).ConfigureAwait(continueOnCapturedContext: true);
        var rejected = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(rejected.ExitCode).IsNotEqualTo(0);
    }

    [Test]
    [Arguments("delete")]
    [Arguments("skipped")]
    [Arguments("original")]
    public async Task LifecycleUnadmittedDisappearanceCannotAcquireMoveAuthority(string scenario)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "original.txt", text: "immutable synthetic original");
        fixture.Write(relative: "eng/configurator/Configurator.Release.proj", text: """
            <Project><Import Project="$(ConfiguratorCaptureOverrides)" />
              <Target Name="PublishConfigurator">
                <MakeDir Directories="../../artifacts/configurator/cli/linux-x64" />
                <WriteLinesToFile File="../../artifacts/configurator/cli/linux-x64/Configurator.Cli" Lines="synthetic apphost" Overwrite="true" />
                <ReadLinesFromFile File="../../artifacts/configurator/cli/linux-x64/Configurator.Cli" />
                OPERATION
              </Target></Project>
            """.Replace(oldValue: "OPERATION", newValue: scenario switch
        {
            "original" => """
                    <Move SourceFiles="../../original.txt" DestinationFiles="../../artifacts/configurator/cli/linux-x64/islamu-configurator" />
                    """,
            "skipped" => """
                    <Move Condition="false" SourceFiles="../../artifacts/configurator/cli/linux-x64/Configurator.Cli"
                      DestinationFiles="../../artifacts/configurator/cli/linux-x64/islamu-configurator" />
                    <Delete Files="../../artifacts/configurator/cli/linux-x64/Configurator.Cli" />
                    """,
            _ => """<Delete Files="../../artifacts/configurator/cli/linux-x64/Configurator.Cli" />"""
        }, StringComparison.Ordinal));
        var captured = await fixture.Capture(project: "eng/configurator/Configurator.Release.proj", target: "PublishConfigurator").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(captured.ExitCode).IsNotEqualTo(0);
        await Assert.That(File.Exists(fixture.Record)).IsFalse();
    }

    [Test]
    [Arguments("valid")]
    [Arguments("mutation")]
    [Arguments("replay")]
    [Arguments("failed-query")]
    [Arguments("recreated")]
    [Arguments("original")]
    [Arguments("wrong-query")]
    [Arguments("wrong-surface")]
    [Arguments("wrong-output")]
    [Arguments("missing-consume")]
    [Arguments("wrong-generator")]
    [Arguments("wrong-parent")]
    [Arguments("recreated-link")]
    public async Task LifecycleRetirementRequiresSuccessfulQueryAndNativeDeletion(string scenario)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "main.proj", text: """
            <Project><Import Project="$(ConfiguratorCaptureOverrides)" />
              <UsingTask TaskName="Configurator.BuildCapture.BuildCaptureTask" AssemblyFile="$(ConfiguratorCaptureTool)"
                         TaskFactory="Configurator.BuildCapture.CaptureGraphTaskFactory" />
              <Target Name="Build"><BuildCaptureTask Session="$(ConfiguratorCaptureSession)"
                Project="$(MSBuildProjectFullPath)" Operation="ratchets" Arguments="--check" /></Target>
            </Project>
            """);
        fixture.Write(relative: "eng/configurator/Configurator.Release.proj", text: """
            <Project><Import Project="$(ConfiguratorCaptureOverrides)" />
              <Target Name="WriteConfiguratorReleaseContract">
                <WriteLinesToFile File="$(ConfiguratorContractOutput)" Lines="synthetic contract" Overwrite="true" />
                FAILURE
              </Target></Project>
            """.Replace(oldValue: "FAILURE", newValue: scenario == "failed-query" ? """<Error Text="synthetic query failure" />""" : "", StringComparison.Ordinal));
        fixture.Write(relative: "eng/configurator/GenerateConfiguratorRatchets.cs", text: """
            #:project Configurator.BuildCapture/Tasks/Configurator.BuildCapture.Tasks.csproj
            using System.Diagnostics;
            using Configurator.BuildCapture;
            string scenario = "SCENARIO";
            string output = Path.Combine(Path.GetTempPath(), "configurator-contract-" + Guid.NewGuid().ToString("N") + ".json");
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
            foreach (string argument in new[] { "msbuild", "eng/configurator/Configurator.Release.proj", "-nologo",
                "-verbosity:quiet", "-target:WriteConfiguratorReleaseContract", "-property:ConfiguratorSurface=cli",
                "-property:ConfiguratorContractOutput=" + output }) start.ArgumentList.Add(argument);
            try
            {
                CaptureSession.Instrument(start);
                if (scenario == "wrong-query") start.ArgumentList[4] = "UnadmittedQuery";
                if (scenario == "wrong-surface") start.ArgumentList[5] = "ConfiguratorSurface=terminal";
                if (scenario == "wrong-output") start.ArgumentList[6] += ".other";
                using var process = Process.Start(start)!;
                process.WaitForExit();
                if (process.ExitCode != 0) return process.ExitCode;
                if (scenario != "missing-consume") CaptureSession.Consume(output);
                _ = File.ReadAllText(output);
                if (scenario == "mutation") File.AppendAllText(output, "changed");
                if (scenario == "wrong-generator")
                    Environment.SetEnvironmentVariable("CONFIGURATOR_CAPTURE_GENERATOR_ID", Guid.NewGuid().ToString("N"));
                if (scenario == "wrong-parent")
                    Environment.SetEnvironmentVariable("CONFIGURATOR_CAPTURE_PARENT_INVOCATION", "orphan");
                var retire = typeof(CaptureSession).GetMethod("RetireContractOutput")
                    ?? throw new InvalidOperationException("RETIREMENT_API_MISSING");
                retire.Invoke(null, new object[] { scenario == "original" ? "main.proj" : output });
                if (scenario == "replay") retire.Invoke(null, new object[] { output });
                if (scenario == "recreated") File.WriteAllText(output, "recreated");
                if (scenario == "recreated-link") File.CreateSymbolicLink(output, output + ".missing");
                return 0;
            }
            finally { if (scenario is not ("recreated" or "recreated-link") && File.Exists(output)) File.Delete(output); }
            """.Replace(oldValue: "SCENARIO", newValue: scenario, StringComparison.Ordinal));
        var captured = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(captured.ExitCode == 0).IsEqualTo(scenario == "valid").Because(captured.Output);
        if (scenario == "valid")
        {
            var record = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))!;
            await Assert.That(record["retiredInputs"]!.AsArray().Count).IsEqualTo(1);
            var verified = await fixture.VerifyWithoutSdk("--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(verified.ExitCode).IsEqualTo(0).Because(verified.Output);
            foreach (string attack in new[] { "query", "surface", "recipe", "invocation", "duplicate", "missing-array" })
            {
                var altered = record.DeepClone();
                var retirement = altered["retiredInputs"]![0]!;
                switch (attack)
                {
                    case "query": retirement["queryGraph"] = Guid.NewGuid().ToString("N"); break;
                    case "surface": retirement["surface"] = "terminal"; break;
                    case "recipe": retirement["recipe"]!["sha256"] = new string('0', 64); break;
                    case "invocation": retirement["generatorInvocation"] = "orphan"; break;
                    case "duplicate": altered["retiredInputs"]!.AsArray().Add(retirement.DeepClone()); break;
                    case "missing-array": altered.AsObject().Remove("retiredInputs"); break;
                }
                await File.WriteAllTextAsync(path: fixture.Record, contents: altered.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
                await File.WriteAllTextAsync(path: Path.Combine(path1: fixture.Session, path2: "capture.sha256"),
                    contents: ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))).ConfigureAwait(continueOnCapturedContext: true);
                var rejected = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(rejected.ExitCode).IsNotEqualTo(0).Because(attack);
            }
            await File.WriteAllTextAsync(path: fixture.Record, contents: record.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
            await File.WriteAllTextAsync(path: Path.Combine(path1: fixture.Session, path2: "capture.sha256"),
                contents: ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))).ConfigureAwait(continueOnCapturedContext: true);
            string relocated = fixture.Session + "-relocated";
            Directory.Move(sourceDirName: fixture.Session, destDirName: relocated);
            Directory.Move(sourceDirName: fixture.Root, destDirName: fixture.Root + "-unavailable");
            await Assert.That(Directory.Exists(fixture.Session)).IsFalse();
            await Assert.That(Directory.Exists(fixture.Root)).IsFalse();
            string runtime = Path.Combine(Path.GetDirectoryName(fixture.Root)!, "runtime-only");
            string muxer = Path.Combine(path1: runtime, path2: OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
            var relocatedVerification = await ReleaseTestPaths.Run(muxer,
                Path.Combine(path1: runtime, path2: "capture/Configurator.BuildCapture.dll"), "--verify", relocated).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(relocatedVerification.ExitCode).IsEqualTo(0).Because(relocatedVerification.Output);
        }
    }

    [Test]
    public async Task RepositorySchemaRequiresNamespaceAndAdmitsTargetOutcomes()
    {
        var schema = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(path1: ReleaseTestPaths.Root,
            path2: "schemas/configurator-build-inputs.schema.json")).ConfigureAwait(continueOnCapturedContext: true))!;
        await Assert.That(schema.AsObject().ContainsKey("required")).IsTrue();
        await Assert.That(schema["required"]!.AsArray().Select(name => name!.GetValue<string>()))
            .Contains("repositoryNamespace");
        await Assert.That(schema["required"]!.AsArray().Select(name => name!.GetValue<string>())).Contains("movedInputs");
        await Assert.That(schema["required"]!.AsArray().Select(name => name!.GetValue<string>())).Contains("retiredInputs");
        var names = Resolve(schema["properties"]!["repositoryNamespace"]!);
        await Assert.That(names["type"]!.GetValue<string>()).IsEqualTo("array");
        await Assert.That(names["uniqueItems"]!.GetValue<bool>()).IsTrue();
        var target = Resolve(Resolve(schema["properties"]!["targets"]!)["items"]!);
        await Assert.That(target["properties"]!["outcome"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()))
            .IsEquivalentTo(["started", "succeeded", "failed", "skipped"]);

        JsonNode Resolve(JsonNode value)
        {
            while (value["$ref"] is { } reference)
            {
                string pointer = reference.GetValue<string>();
                if (!pointer.StartsWith("#/", StringComparison.Ordinal)) throw new InvalidOperationException();
                value = schema;
                foreach (string segment in pointer[2..].Split('/'))
                    value = value[segment.Replace(oldValue: "~1", newValue: "/", StringComparison.Ordinal).Replace(oldValue: "~0", newValue: "~", StringComparison.Ordinal)]!;
            }
            return value;
        }
    }

    [Test]
    [Arguments("none")]
    [Arguments("generated-work")]
    [Arguments("missing-public")]
    [Arguments("missing-private")]
    [Arguments("null-public")]
    [Arguments("duplicate-private")]
    [Arguments("unsorted-public")]
    [Arguments("malformed-private")]
    [Arguments("extra-frozen")]
    [Arguments("missing-frozen")]
    [Arguments("link-frozen")]
    [Arguments("link-private")]
    [Arguments("link-public")]
    public async Task RepositoryNamespaceRequiresFrozenPrivatePublicAgreement(string attack)
    {
        using var fixture = new Fixture();
        fixture.WriteNamespaceProject(attack == "generated-work");
        var captured = await fixture.Capture(project: "src/probe/main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(captured.ExitCode).IsEqualTo(0).Because(captured.Output);
        var record = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))!.AsObject();
        string configurationPath = Path.Combine(path1: fixture.Session, path2: "private/session.json");
        var configuration = JsonNode.Parse(await File.ReadAllTextAsync(configurationPath).ConfigureAwait(continueOnCapturedContext: true))!.AsObject();
        if (attack is "none" or "generated-work")
        {
            await Assert.That(record.ContainsKey("repositoryNamespace")).IsTrue();
            await Assert.That(configuration.ContainsKey("repositoryNamespace")).IsTrue();
            await Assert.That(record["repositoryNamespace"]!.AsArray().Select(name => name!.GetValue<string>())
                .SequenceEqual(NamespaceNames, StringComparer.Ordinal)).IsTrue();
            await Assert.That(configuration["repositoryNamespace"]!.AsArray().Select(name => name!.GetValue<string>())
                .SequenceEqual(NamespaceNames, StringComparer.Ordinal)).IsTrue();
            var verified = await fixture.VerifyWithoutSdk("--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(verified.ExitCode).IsEqualTo(0).Because(verified.Output);
            return;
        }
        switch (attack)
        {
            case "missing-public": record.Remove("repositoryNamespace"); break;
            case "missing-private": configuration.Remove("repositoryNamespace"); break;
            case "null-public": record["repositoryNamespace"] = null; break;
            case "duplicate-private":
                configuration["repositoryNamespace"] = JsonSerializer.SerializeToNode(
                    NamespaceNames.Append(NamespaceNames[0]).Order(StringComparer.Ordinal).ToArray());
                break;
            case "unsorted-public":
                record["repositoryNamespace"] = JsonSerializer.SerializeToNode(NamespaceNames.Reverse().ToArray());
                break;
            case "malformed-private":
                configuration["repositoryNamespace"] = JsonSerializer.SerializeToNode(
                    NamespaceNames.Select(name => name == NamespaceNames[0] ? "repo/src/../probe/input.txt" : name).ToArray());
                break;
            case "extra-frozen":
                await File.WriteAllTextAsync(path: Path.Combine(path1: fixture.Session, path2: "frozen/repo/src/probe/late.cs"), contents: "late source").ConfigureAwait(continueOnCapturedContext: true);
                await File.WriteAllTextAsync(path: Path.Combine(path1: fixture.Session, path2: "work/repo/src/probe/late.cs"), contents: "late source").ConfigureAwait(continueOnCapturedContext: true);
                break;
            case "missing-frozen":
                File.Delete(Path.Combine(path1: fixture.Session, path2: "frozen/repo/src/probe/unused.txt"));
                File.Delete(Path.Combine(path1: fixture.Session, path2: "work/repo/src/probe/unused.txt"));
                break;
            case "link-frozen":
                foreach (string root in new[] { "frozen/repo", "work/repo" })
                {
                    string unused = Path.Combine(path1: fixture.Session, path2: root, path3: "src/probe/unused.txt");
                    File.Delete(unused);
                    File.CreateSymbolicLink(path: unused, pathToTarget: Path.Combine(path1: fixture.Session, path2: root, path3: "src/probe/input.txt"));
                }
                break;
            case "link-private":
                {
                    string retained = Path.Combine(path1: fixture.Session, path2: "private/retained-session.json");
                    File.Copy(sourceFileName: configurationPath, destFileName: retained);
                    File.Delete(configurationPath);
                    File.CreateSymbolicLink(path: configurationPath, pathToTarget: retained);
                    break;
                }
            case "link-public":
                {
                    string retained = Path.Combine(path1: fixture.Session, path2: "private/retained-capture.json");
                    File.Copy(sourceFileName: fixture.Record, destFileName: retained);
                    File.Delete(fixture.Record);
                    File.CreateSymbolicLink(path: fixture.Record, pathToTarget: retained);
                    break;
                }
            default: throw new InvalidOperationException();
        }
        await File.WriteAllTextAsync(path: fixture.Record, contents: record.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
        await File.WriteAllTextAsync(path: Path.Combine(path1: fixture.Session, path2: "capture.sha256"),
            contents: ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))).ConfigureAwait(continueOnCapturedContext: true);
        await File.WriteAllTextAsync(path: configurationPath, contents: configuration.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
        var rejected = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(rejected.ExitCode).IsNotEqualTo(0);
    }

    [Test]
    [Arguments("matching")]
    [Arguments("excluded-metadata")]
    [Arguments("late-source")]
    [Arguments("missing-source")]
    [Arguments("renamed-source")]
    [Arguments("late-test")]
    [Arguments("duplicate")]
    [Arguments("unsorted")]
    [Arguments("raw-name")]
    [Arguments("traversal")]
    [Arguments("invalid-utf8")]
    [Arguments("non-array")]
    [Arguments("non-string")]
    [Arguments("oversized")]
    public async Task RepositoryNamesRequireTheExactEligibleCandidateNamespace(string scenario)
    {
        using var fixture = new Fixture();
        fixture.WriteNamespaceProject();
        var captured = await fixture.Capture(project: "src/probe/main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(captured.ExitCode).IsEqualTo(0).Because(captured.Output);
        var names = NamespaceNames.ToList();
        switch (scenario)
        {
            case "excluded-metadata":
                names.Add("repo/docs/internal/detached-note.md");
                names.Add("repo/src/probe/obj/generated.cs");
                break;
            case "late-source": names.Add("repo/src/probe/LateAdded.cs"); break;
            case "missing-source": names.Remove("repo/src/probe/unused.txt"); break;
            case "renamed-source": names[2] = "repo/src/probe/renamed.txt"; break;
            case "late-test": names.Add("repo/tests/Probe/LateTests.cs"); break;
            case "duplicate":
                names.Add("repo/docs/detached.md");
                names.Add("repo/docs/detached.md");
                break;
            case "raw-name": names[0] = "src/probe/input.txt"; break;
            case "traversal": names.Add("repo/docs/../src/probe/forged.cs"); break;
        }
        names.Sort(StringComparer.Ordinal);
        if (scenario == "unsorted") names.Reverse();
        string namesPath = Path.Combine(Path.GetDirectoryName(fixture.Root)!, "candidate-names.json");
        if (scenario == "invalid-utf8")
        {
            byte[] invalid = [0xff];
            await File.WriteAllBytesAsync(namesPath, invalid).ConfigureAwait(continueOnCapturedContext: true);
        }
        else if (scenario == "oversized")
        {
            byte[] oversized = new byte[16 * 1024 * 1024 + 1];
            Array.Fill(oversized, (byte)' ');
            await File.WriteAllBytesAsync(namesPath, oversized).ConfigureAwait(continueOnCapturedContext: true);
        }
        else
            await File.WriteAllTextAsync(path: namesPath, contents: scenario switch
            {
                "non-array" => "{}",
                "non-string" => "[17]",
                _ => JsonSerializer.Serialize(names)
            }).ConfigureAwait(continueOnCapturedContext: true);
        var verified = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session, "--repository-names", namesPath).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(verified.ExitCode == 0).IsEqualTo(scenario is "matching" or "excluded-metadata").Because(verified.Output);
        if (scenario == "oversized") await Assert.That(verified.Output).Contains("CAPTURE_NAMESPACE_LIMIT");
        if (scenario == "matching")
        {
            var staged = await fixture.VerifyWithoutSdk("--verify", fixture.Session, "--repository-names", namesPath).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(staged.ExitCode).IsEqualTo(0).Because(staged.Output);
        }
    }
}
