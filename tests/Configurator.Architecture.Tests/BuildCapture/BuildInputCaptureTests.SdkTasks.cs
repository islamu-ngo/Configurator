using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace Configurator.Architecture.Tests;

internal sealed partial class BuildInputCaptureTests
{
    [Test]
    [Arguments("asynchronous", "CAPTURE_CALIBRATION_ORDERING")]
    [Arguments("early-read", "CAPTURE_EARLY_READ_UNSUPPORTED")]
    public async Task UnprovenEventOrderingOrEarlyReadsCannotSeal(string mode, string diagnostic)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "main.proj", text: """<Project><Target Name="Build" /></Project>""");
        var result = await fixture.Capture(project: "main.proj", target: "Build", "--property", "ConfiguratorCaptureCalibration=" + mode).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        await Assert.That(result.Output).Contains(diagnostic);
        await Assert.That(File.Exists(fixture.Record)).IsFalse();
    }

    [Test]
    public async Task StandardSdkResourceConsumptionBindsOriginalAndGeneratedBytes()
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "main.csproj", text: """
            <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>
            """);
        fixture.Write(relative: "Example.cs", text: "public sealed class Example;");
        fixture.Write(relative: "Strings.resx", text: """
            <root><data name="Greeting"><value>synthetic resource string</value></data></root>
            """);
        var result = await fixture.Capture(project: "main.csproj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        string hostMetadata = Path.Combine(path1: fixture.Session, path2: "private/task-hosts.log");
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output
            + (File.Exists(hostMetadata) ? await File.ReadAllTextAsync(hostMetadata).ConfigureAwait(continueOnCapturedContext: true) : ""));
        var capture = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))!;
        await Assert.That(capture["inputs"]!.AsArray().Any(input =>
            input!["path"]!.GetValue<string>() == "repo/Strings.resx")).IsTrue();
        await Assert.That(capture["inputs"]!.AsArray().Any(input =>
            input!["path"]!.GetValue<string>().EndsWith("/main.Strings.resources", StringComparison.Ordinal)
            && input["kind"]!.GetValue<string>() == "generated")).IsTrue();
        await Assert.That(capture["invocations"]!.AsArray().Any(invocation =>
            invocation!["task"]!.GetValue<string>() == "GenerateResource"
            && invocation["succeeded"]!.GetValue<bool>())).IsTrue();
    }

    [Test]
    [Arguments("none")]
    [Arguments("before")]
    [Arguments("after")]
    public async Task DeclaredGeneratedTransformationsBindBothVersionsAndDownstreamReads(string attack)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "main.proj", text: """
            <Project>
              <UsingTask TaskName="Configurator.BuildCapture.BuildCaptureTask" AssemblyFile="$(ConfiguratorCaptureTool)"
                         TaskFactory="Configurator.BuildCapture.CaptureGraphTaskFactory" />
              <Target Name="Build">
                <BuildCaptureTask Session="$(ConfiguratorCaptureSession)" Project="$(MSBuildProjectFullPath)" Operation="frameworks"
                  RuntimePacks="First.Pack" InventoryOutput="$(ConfiguratorCaptureSession)/private/tmp/frameworks.json" />
                <Copy SourceFiles="$(ConfiguratorCaptureSession)/private/tmp/frameworks.json" DestinationFiles="out/before.json" />
                <BuildCaptureTask Session="$(ConfiguratorCaptureSession)" Project="$(MSBuildProjectFullPath)" Operation="frameworks"
                  RuntimePacks="Second.Pack" InventoryOutput="$(ConfiguratorCaptureSession)/private/tmp/frameworks.json" />
                <Copy SourceFiles="$(ConfiguratorCaptureSession)/private/tmp/frameworks.json" DestinationFiles="out/after.json" />
              </Target>
            </Project>
            """);
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        var before = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(path1: fixture.Session, path2: "work/repo/out/before.json")).ConfigureAwait(continueOnCapturedContext: true))!;
        var after = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(path1: fixture.Session, path2: "work/repo/out/after.json")).ConfigureAwait(continueOnCapturedContext: true))!;
        await Assert.That(before["Items"]!["RuntimePack"]![0]!["Identity"]!.GetValue<string>()).IsEqualTo("First.Pack");
        await Assert.That(after["Items"]!["RuntimePack"]![0]!["Identity"]!.GetValue<string>()).IsEqualTo("Second.Pack");
        var capture = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))!;
        var packs = capture["invocations"]!.AsArray()
            .Where(invocation => invocation!["task"]!.GetValue<string>() == "BuildCaptureTask")
            .Select(invocation => invocation!["parameters"]!.AsArray()
                .Single(parameter => parameter!["name"]!.GetValue<string>() == "RuntimePacks")!);
        await Assert.That(packs.Select(parameter => parameter["type"]!.GetValue<string>()).ToArray())
            .IsEquivalentTo(["Microsoft.Build.Framework.ITaskItem[]", "Microsoft.Build.Framework.ITaskItem[]"]);
        var transformations = capture["invocations"]!.AsArray().SelectMany(invocation =>
            invocation!["transformations"]!.AsArray()).ToArray();
        await Assert.That(transformations.Length).IsEqualTo(2);
        var replacement = transformations.Single(transformation => transformation!["before"] is not null)!;
        string originalHash = replacement["before"]!["sha256"]!.GetValue<string>();
        string resultingHash = replacement["after"]!["sha256"]!.GetValue<string>();
        await Assert.That(originalHash).IsNotEqualTo(resultingHash);
        var consumed = capture["invocations"]!.AsArray()
            .Where(invocation => invocation!["task"]!.GetValue<string>() == "Copy")
            .SelectMany(invocation => invocation!["parameters"]!.AsArray())
            .Where(parameter => parameter!["name"]!.GetValue<string>() == "SourceFiles")
            .SelectMany(parameter => parameter!["inputs"]!.AsArray())
            .Select(input => input!["sha256"]!.GetValue<string>()).ToArray();
        await Assert.That(consumed).IsEquivalentTo([originalHash, resultingHash]);
        var valid = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(valid.ExitCode).IsEqualTo(0).Because(valid.Output);
        if (attack == "none") return;
        foreach (string path in Directory.EnumerateFiles(path: Path.Combine(path1: fixture.Session, path2: "private/events"), searchPattern: "*.json"))
        {
            var entry = JsonNode.Parse(await File.ReadAllTextAsync(path).ConfigureAwait(continueOnCapturedContext: true))!;
            if (entry["operation"]!.GetValue<string>() != "invocation-finished") continue;
            var versions = entry["value"]!["transformations"]!.AsArray();
            if (versions.Count != 1 || versions[0]!["before"] is null) continue;
            versions[0]![attack]!["sha256"] = new string('0', 64);
            await File.WriteAllTextAsync(path: path, contents: entry.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
            break;
        }
        var rejected = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(rejected.ExitCode).IsNotEqualTo(0);
        await Assert.That(rejected.Output).Contains("CAPTURE_TRANSFORMATION_UNADMITTED");
    }

    [Test]
    [Arguments("CurrentArchitecture", true)]
    [Arguments("x86", true)]
    [Arguments("CurrentArchitecture", false)]
    public async Task TaskHostAdmissionHonorsConditionsAndRejectsExplicitHosts(string architecture, bool active)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "input.txt", text: "synthetic task-host input");
        fixture.Write(relative: "main.proj", text: $"""
            <Project>
              <UsingTask TaskName="Copy" AssemblyFile="$(MSBuildToolsPath)/Microsoft.Build.Tasks.Core.dll"
                TaskFactory="TaskHostFactory" Runtime="NET" Architecture="{architecture}" Override="true"
                Condition="'{active}' == 'True'" />
              <Target Name="Build"><Copy SourceFiles="input.txt" DestinationFiles="out/result.txt" /></Target>
            </Project>
            """);
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode == 0).IsEqualTo(!active).Because(result.Output);
        if (active)
        {
            await Assert.That(result.Output).Contains("CAPTURE_TASK_HOST_UNSUPPORTED");
            await Assert.That(File.Exists(fixture.Record)).IsFalse();
        }
        else
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(path1: fixture.Session, path2: "work/repo/out/result.txt")).ConfigureAwait(continueOnCapturedContext: true))
                .IsEqualTo("synthetic task-host input");
    }

    [Test]
    [Arguments("GenerateBlazorBootExtensionJson",
        "sdk/sdk/10.0.404/Sdks/Microsoft.NET.Sdk.BlazorWebAssembly/tools/net10.0/Microsoft.NET.Sdk.BlazorWebAssembly.Tasks.dll", true)]
    [Arguments("MonoAOTCompiler",
        "sdk/packs/Microsoft.NET.Runtime.MonoAOTCompiler.Task/10.0.15/tasks/net10.0/MonoAOTCompiler.dll", false)]
    [Arguments("ComputeManagedAssemblies",
        "package/microsoft.net.illink.tasks/10.0.10/tools/net/ILLink.Tasks.dll", true)]
    public async Task GeneratedInventoryIncludesDeclaredShapesFromFrozenSdk(string task, string assembly, bool required)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "main.proj", text: """<Project><Target Name="Build" /></Project>""");
        if (assembly.StartsWith("package/", StringComparison.Ordinal))
            fixture.Write(relative: "packages.lock.json", text: await File.ReadAllTextAsync(
                Path.Combine(path1: ReleaseTestPaths.Root, path2: "src/Configurator.Browser/packages.lock.json")).ConfigureAwait(continueOnCapturedContext: true));
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        string frozenAssembly = Path.Combine(path1: fixture.Session, path2: "frozen", path3: assembly);
        bool present = File.Exists(frozenAssembly);
        if (required) await Assert.That(present).IsTrue();
        var inventory = JsonNode.Parse(await File.ReadAllTextAsync(
            Path.Combine(path1: fixture.Session, path2: "private/task-parameters.json")).ConfigureAwait(continueOnCapturedContext: true))!.AsArray();
        var shapes = inventory.Where(shape => shape!["name"]!.GetValue<string>() == task
            && shape["assembly"]!.GetValue<string>() == frozenAssembly).ToArray();
        Console.WriteLine($"SDK_TASK_SHAPES {task} present={present} count={shapes.Length} inventory={inventory.Count}");
        await Assert.That(shapes.Length).IsEqualTo(present ? 1 : 0);
        if (present)
        {
            await Assert.That(shapes[0]!["type"]!.GetValue<string>()).EndsWith(task);
            await Assert.That(shapes[0]!["parameters"]!.AsArray().Count).IsGreaterThan(0);
            var capture = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))!;
            var input = capture["inputs"]!.AsArray().SingleOrDefault(input =>
                input!["path"]!.GetValue<string>() == assembly && input["kind"]!.GetValue<string>() == "tool");
            await Assert.That(input is not null).IsTrue()
                .Because("Inspecting public task shapes consumes assembly bytes that must remain bound in the sealed input closure.");
            await Assert.That(input!["sha256"]!.GetValue<string>())
                .IsEqualTo(ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(frozenAssembly).ConfigureAwait(continueOnCapturedContext: true)));
        }
    }

    [Test]
    public async Task PublicTaskMetadataDoesNotAdmitAnUnknownConsumer()
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "main.proj", text: """
            <Project>
              <UsingTask TaskName="CreateItem" AssemblyFile="$(MSBuildToolsPath)/Microsoft.Build.Tasks.Core.dll" />
              <ItemGroup>
                <Probe Include="synthetic-item">
                  <AssetKind>synthetic-kind-value</AssetKind>
                  <SourceId>synthetic-source-value</SourceId>
                </Probe>
              </ItemGroup>
              <Target Name="Build"><CreateItem Include="@(Probe)" /></Target>
            </Project>
            """);
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        await Assert.That(result.Output).Contains("CAPTURE_TASK_UNSUPPORTED_CreateItem");
        await Assert.That(File.Exists(fixture.Record)).IsFalse();
        var records = Directory.EnumerateFiles(path: Path.Combine(path1: fixture.Session, path2: "private/rejections"), searchPattern: "*.json")
            .Select(path => JsonNode.Parse(File.ReadAllText(path))!).ToArray();
        var parameter = records.Single(record => record["kind"]!.GetValue<string>() == "parameter"
            && record["name"]!.GetValue<string>() == "Include"
            && record["direction"]!.GetValue<string>() == "TaskInput");
        var item = parameter["items"]!.AsArray().Single()!;
        await Assert.That(item["metadataNames"] is not null).IsTrue()
            .Because("A refused consumer's observed item shape must expose metadata names without exposing their values.");
        var metadata = item["metadataNames"]!;
        await Assert.That(metadata["availability"]!.GetValue<string>()).IsEqualTo("observed");
        var names = metadata["names"]!.AsArray().Select(name => name!.GetValue<string>()).ToArray();
        await Assert.That(names).Contains("AssetKind");
        await Assert.That(names).Contains("SourceId");
        await Assert.That(metadata.ToJsonString()).DoesNotContain("synthetic-kind-value");
        await Assert.That(metadata.ToJsonString()).DoesNotContain("synthetic-source-value");
    }

    [Test]
    [Arguments(129, false, "count-limit")]
    [Arguments(1, true, "size-limit")]
    public async Task RefusedItemMetadataNamesRemainBounded(int count, bool longName, string availability)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "main.proj", text: new XElement("Project",
            new XElement("UsingTask", new XAttribute("TaskName", "CreateItem"),
                new XAttribute("AssemblyFile", "$(MSBuildToolsPath)/Microsoft.Build.Tasks.Core.dll")),
            new XElement("ItemGroup", new XElement("Probe", new XAttribute("Include", "synthetic-item"),
                Enumerable.Range(start: 0, count: count).Select(index => new XElement(longName ? new string('m', 257) : "M" + index,
                    "synthetic-private-metadata-value")))),
            new XElement("Target", new XAttribute("Name", "Build"),
                new XElement("CreateItem", new XAttribute("Include", "@(Probe)")))).ToString());
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        await Assert.That(result.Output).Contains("CAPTURE_TASK_UNSUPPORTED_CreateItem");
        await Assert.That(File.Exists(fixture.Record)).IsFalse();
        var records = Directory.EnumerateFiles(path: Path.Combine(path1: fixture.Session, path2: "private/rejections"), searchPattern: "*.json")
            .Select(path => JsonNode.Parse(File.ReadAllText(path))!).ToArray();
        var parameter = records.Single(record => record["kind"]!.GetValue<string>() == "parameter"
            && record["name"]!.GetValue<string>() == "Include"
            && record["direction"]!.GetValue<string>() == "TaskInput");
        var metadata = parameter["items"]!.AsArray().Single()!["metadataNames"]!;
        await Assert.That(metadata["availability"]!.GetValue<string>()).IsEqualTo(availability);
        var names = metadata["names"]!.AsArray().Select(name => name!.GetValue<string>()).ToArray();
        await Assert.That(names.All(name => name.Length <= 256)).IsTrue();
        if (longName) await Assert.That(names).DoesNotContain(new string('m', 257));
        else await Assert.That(names.Length).IsEqualTo(128);
        await Assert.That(metadata.ToJsonString()).DoesNotContain("synthetic-private-metadata-value");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ChildTargetSkippingIsTypedAndDoesNotFabricateExecution(bool skip)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "child.proj", text: """
            <Project><Target Name="Build"><WriteLinesToFile File="required.bin" Lines="required output" /></Target></Project>
            """);
        fixture.Write(relative: "main.proj", text: $"""
            <Project><Target Name="Build">
              <MSBuild Projects="child.proj" Targets="Missing" SkipNonexistentTargets="{skip}" />
            </Target></Project>
            """);
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode == 0).IsEqualTo(skip).Because(result.Output);
        await Assert.That(File.Exists(Path.Combine(path1: fixture.Session, path2: "work/repo/required.bin"))).IsFalse();
        if (!skip)
        {
            await Assert.That(File.Exists(fixture.Record)).IsFalse();
            return;
        }
        var capture = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))!;
        var invocation = capture["invocations"]!.AsArray()
            .Single(invocation => invocation!["task"]!.GetValue<string>() == "MSBuild")!;
        var setting = invocation["parameters"]!.AsArray()
            .Single(parameter => parameter!["name"]!.GetValue<string>() == "SkipNonexistentTargets")!;
        await Assert.That(setting["type"]!.GetValue<string>()).IsEqualTo("System.Boolean");
        await Assert.That(setting["value"]!.GetValue<bool>()).IsTrue();
        var targets = invocation["parameters"]!.AsArray()
            .Single(parameter => parameter!["name"]!.GetValue<string>() == "Targets")!["value"]!.AsArray();
        await Assert.That(targets.Select(target => target!.GetValue<string>())).IsEquivalentTo(["Missing"]);
        await Assert.That(capture["targets"]!.AsArray().Any(target => target!["target"]!.GetValue<string>() == "Missing"
            && target["outcome"]!.GetValue<string>() == "succeeded")).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ChildCompletionMustRemainBoundToItsOwnTarget(bool replayUnderParent)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "child.proj", text: """
            <Project><Target Name="Prepare">
              <WriteLinesToFile File="bin/receipt.txt" Lines="child ran" />
            </Target></Project>
            """);
        fixture.Write(relative: "main.proj", text: """
            <Project><Target Name="Build"><MSBuild Projects="child.proj" Targets="Prepare" /></Target></Project>
            """);
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        var verified = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(verified.ExitCode).IsEqualTo(0).Because(verified.Output);
        string output = Path.Combine(path1: fixture.Session, path2: "work/repo/bin/receipt.txt");
        await Assert.That(await File.ReadAllTextAsync(output).ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo("child ran" + Environment.NewLine);

        var completions = Directory.EnumerateFiles(path: Path.Combine(path1: fixture.Session, path2: "private/events"), searchPattern: "*.json")
            .Select(path => (File: path, Event: JsonNode.Parse(File.ReadAllText(path))!))
            .Where(item => item.Event["operation"]!.GetValue<string>() == "target-event"
                && item.Event["value"]!["outcome"]!.GetValue<string>() == "succeeded").ToArray();
        var child = completions.Single(item => item.Event["value"]!["target"]!.GetValue<string>() == "Prepare");
        var parent = completions.Single(item => item.Event["value"]!["target"]!.GetValue<string>() == "Build");
        if (replayUnderParent)
        {
            child.Event["path"] = parent.Event["path"]!.GetValue<string>();
            await File.WriteAllTextAsync(path: child.File, contents: child.Event.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
        }
        else
            File.Delete(child.File);

        var rejected = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(rejected.ExitCode).IsNotEqualTo(0).Because(rejected.Output);
        await Assert.That(rejected.Output).Contains(replayUnderParent ? "CAPTURE_TARGET_INVALID" : "CAPTURE_TARGET_INCOMPLETE");
    }

    [Test]
    public async Task RepeatedGeneratedReadsBindOneFrozenByteVersion()
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "main.proj", text: """
            <Project><Target Name="Build">
              <MakeDir Directories="obj" />
              <WriteLinesToFile File="obj/consumed.txt" Lines="first" Overwrite="true" />
              <Copy SourceFiles="obj/consumed.txt" DestinationFiles="out/first.txt" />
              <Copy SourceFiles="obj/consumed.txt" DestinationFiles="out/second.txt" />
            </Target></Project>
            """);
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        var record = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))!;
        var generated = record["inputs"]!.AsArray().Where(input =>
            input!["kind"]!.GetValue<string>() == "generated"
            && input["path"]!.GetValue<string>().EndsWith("/obj/consumed.txt", StringComparison.Ordinal)).ToArray();
        await Assert.That(generated.Length).IsEqualTo(1);
        string path = Path.Combine(path1: fixture.Session, path2: "frozen", path3: generated[0]!["path"]!.GetValue<string>());
        await Assert.That(await File.ReadAllTextAsync(path).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("first" + Environment.NewLine);
        await File.WriteAllTextAsync(path: path, contents: "substituted frozen generated input").ConfigureAwait(continueOnCapturedContext: true);
        var rejected = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(rejected.ExitCode).IsNotEqualTo(0);
    }

    [Test]
    public async Task VerificationUsesOnlyTheRuntimeAndStagedCaptureTool()
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "input.txt", text: "synthetic runtime-only verification");
        fixture.Write(relative: "main.proj", text: """
            <Project><Target Name="Build"><Copy SourceFiles="input.txt" DestinationFiles="out/result.txt" /></Target></Project>
            """);
        var captured = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(captured.ExitCode).IsEqualTo(0).Because(captured.Output);
        var verified = await fixture.VerifyWithoutSdk("--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(verified.ExitCode).IsEqualTo(0).Because(verified.Output);
        await Assert.That(verified.Output).Contains("CAPTURE_VALID");
    }
}
