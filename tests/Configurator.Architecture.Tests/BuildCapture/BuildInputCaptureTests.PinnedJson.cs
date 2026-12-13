using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace Configurator.Architecture.Tests;

internal sealed partial class BuildInputCaptureTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task PinnedJsonManifestRequiresItsOwnRecipeAndCompletedReceipt(bool priorRefusal)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "input.json", text: """
            {"items":{"_MonoRuntimeAvailableComponents":[{"Identity":"synthetic-component"}]}}
            """);
        fixture.Write(relative: "main.proj", text: $$"""
            <Project Sdk="Microsoft.NET.Sdk.BlazorWebAssembly">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <Target Name="CaptureJson">
                {{(priorRefusal ? """<CreateItem Include="unadmitted" />""" : "")}}
                <MonoRuntimeComponentManifestReadTask JsonFilePath="input.json">
                  <Output TaskParameter="_MonoRuntimeAvailableComponents" ItemName="Observed" />
                </MonoRuntimeComponentManifestReadTask>
                <WriteLinesToFile File="result.txt" Lines="@(Observed)" Overwrite="true" />
              </Target>
            </Project>
            """);
        var result = await fixture.Capture(project: "main.proj", target: "CaptureJson").ConfigureAwait(continueOnCapturedContext: true);
        string output = Path.Combine(path1: fixture.Session, path2: "work/repo/result.txt");
        if (priorRefusal)
        {
            await Assert.That(result.ExitCode).IsNotEqualTo(0);
            await Assert.That(result.Output).Contains("CAPTURE_TASK_UNSUPPORTED_CreateItem");
            await Assert.That(result.Output).Contains("CAPTURE_JSON_ACK_INVALID");
            await Assert.That(File.Exists(output)).IsFalse();
            await Assert.That(File.Exists(fixture.Record)).IsFalse();
            return;
        }

        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        await Assert.That(await File.ReadAllTextAsync(output).ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo("synthetic-component" + Environment.NewLine);
        var verified = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(verified.ExitCode).IsEqualTo(0).Because(verified.Output);
        var capture = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))!;
        var setting = capture["settings"]!.AsArray().Single(item => item!["name"]!.GetValue<string>()
            .StartsWith("MonoRuntimeComponentManifestReadTask.", StringComparison.Ordinal))!["value"]!;
        await Assert.That(setting["parameterGroup"]!.GetValue<string>())
            .IsEqualTo("0a258a9bf239abf61c09d8d958525da9676179c688d41f31f0133ee504c82e26");
        await Assert.That(setting["outcome"]!["outputs"]!.AsArray().Select(value => value!["name"]!.GetValue<string>()))
            .IsEquivalentTo(["_MonoRuntimeAvailableComponents", "_MonoRuntimeComponentLinking",
                "_MonoRuntimeComponentSharedLibExt", "_MonoRuntimeComponentStaticLibExt"]);
        string events = Path.Combine(path1: fixture.Session, path2: "private/events");
        string receipt = Directory.EnumerateFiles(path: events, searchPattern: "*.json").Single(path =>
            JsonNode.Parse(File.ReadAllText(path))!["operation"]!.GetValue<string>() == "json-factory-outcome");
        var substituted = JsonNode.Parse(await File.ReadAllTextAsync(receipt).ConfigureAwait(continueOnCapturedContext: true))!;
        substituted["value"]!["outputs"]![0]!["name"] = "EmccProperties";
        await File.WriteAllTextAsync(path: receipt, contents: substituted.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
        var rejected = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(rejected.ExitCode).IsNotEqualTo(0);
        await Assert.That(rejected.Output).Contains("CAPTURE_JSON_RECEIPT_INVALID");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task PinnedJsonFactoryCapturesRuntimeInputAndUnsetOutputs(bool populated)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "input.json", text: populated ? """
            {"items":{"EmccProperties":[{"Identity":"synthetic-property","Value":"synthetic-value"}],
            "EmccDefaultExportedFunctions":[{"Identity":"synthetic-function"}],
            "EmccDefaultExportedRuntimeMethods":[{"Identity":"synthetic-method"}],
            "PropertiesThatTriggerRelinking":[{"Identity":"synthetic-trigger"}],
            "WasmOptConfigurationFlags":[{"Identity":"synthetic-flag"}]}}
            """ : """{"items":{}}""");
        fixture.Write(relative: "main.proj", text: """
            <Project Sdk="Microsoft.NET.Sdk.BlazorWebAssembly">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <Target Name="CaptureJson">
                <ReadWasmProps JsonFilePath="input.json">
                  <Output TaskParameter="EmccProperties" ItemName="Observed" />
                </ReadWasmProps>
                <WriteLinesToFile File="result.txt" Lines="@(Observed)" Overwrite="true" />
              </Target>
            </Project>
            """);
        var result = await fixture.Capture(project: "main.proj", target: "CaptureJson").ConfigureAwait(continueOnCapturedContext: true);
        if (result.ExitCode != 0)
        {
            string rejected = Path.Combine(path1: fixture.Session, path2: "private/rejections");
            if (Directory.Exists(rejected))
                foreach (string path in Directory.EnumerateFiles(path: rejected, searchPattern: "*.json"))
                {
                    var diagnostic = JsonNode.Parse(await File.ReadAllTextAsync(path).ConfigureAwait(continueOnCapturedContext: true))!;
                    if (diagnostic["kind"]!.GetValue<string>() == "started")
                        Console.WriteLine("JSON_FACTORY_DISPATCH " + diagnostic.ToJsonString());
                }
        }
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        var capture = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))!;
        var invocation = capture["invocations"]!.AsArray().Single(value => value!["task"]!.GetValue<string>() == "ReadWasmProps")!;
        var parameters = invocation["parameters"]!.AsArray();
        await Assert.That(parameters.Count).IsEqualTo(6);
        var input = parameters.Single(value => value!["name"]!.GetValue<string>() == "JsonFilePath")!;
        await Assert.That(input["type"]!.GetValue<string>()).IsEqualTo("System.String");
        await Assert.That(input["inputs"]!.AsArray().Single()!["path"]!.GetValue<string>()).IsEqualTo("repo/input.json");
        await Assert.That(invocation["assembly"]!["path"]!.GetValue<string>()).IsEqualTo("capture-tool/Configurator.BuildCapture.Tasks.dll");
        await Assert.That(parameters.Where(value => value!["name"]!.GetValue<string>() != "JsonFilePath")
            .All(value => value!["value"] is null && value["inputs"]!.AsArray().Count == 0)).IsTrue();
        var setting = capture["settings"]!.AsArray().Single(value =>
            value!["name"]!.GetValue<string>() == "ReadWasmProps." + invocation["id"]!.GetValue<string>())!["value"]!;
        await Assert.That(setting["outcome"]!["outputs"]!.AsArray().Count).IsEqualTo(5);
        await Assert.That(setting["barrier"]!["tools"]!.AsArray().Any(tool =>
            tool!["path"]!.GetValue<string>() == "sdk/packs/Microsoft.NET.Runtime.MonoTargets.Sdk/10.0.15/tasks/net10.0/MonoTargetsTasks.dll"
            && tool["sha256"]!.GetValue<string>() == "1b0f12c5506b95357e45e17ed383f185a58b09c096d4676a3c12cf6f178dcb4d")).IsTrue();
        await Assert.That(setting["barrier"]!["tools"]!.AsArray().Any(tool =>
            tool!["path"]!.GetValue<string>().StartsWith("capture-tool/host-runtime/", StringComparison.Ordinal)
            && tool["path"]!.GetValue<string>().Contains("libicu", StringComparison.Ordinal))).IsTrue();
        if (populated)
            await Assert.That((await File.ReadAllTextAsync(Path.Combine(path1: fixture.Session, path2: "work/repo/result.txt")).ConfigureAwait(continueOnCapturedContext: true)).Trim())
                .IsEqualTo("synthetic-property");
        var verified = await fixture.VerifyWithoutSdk("--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(verified.ExitCode).IsEqualTo(0).Because(verified.Output);
        if (populated)
        {
            string events = Path.Combine(path1: fixture.Session, path2: "private/events");
            string barrierPath = Directory.EnumerateFiles(path: events, searchPattern: "*.json").Single(path =>
                JsonNode.Parse(File.ReadAllText(path))!["operation"]!.GetValue<string>() == "json-factory-barrier");
            string outcomePath = Directory.EnumerateFiles(path: events, searchPattern: "*.json").Single(path =>
                JsonNode.Parse(File.ReadAllText(path))!["operation"]!.GetValue<string>() == "json-factory-outcome");
            string barrierText = await File.ReadAllTextAsync(barrierPath).ConfigureAwait(continueOnCapturedContext: true);
            string outcomeText = await File.ReadAllTextAsync(outcomePath).ConfigureAwait(continueOnCapturedContext: true);
            foreach (string attack in new[] { "missing-barrier", "missing-outcome", "duplicate-outcome", "token", "input", "shape", "tool" })
            {
                var barrier = JsonNode.Parse(barrierText)!;
                var outcome = JsonNode.Parse(outcomeText)!;
                string extra = Path.Combine(path1: events, path2: "extra.json");
                switch (attack)
                {
                    case "missing-barrier": File.Delete(barrierPath); break;
                    case "missing-outcome": File.Delete(outcomePath); break;
                    case "duplicate-outcome": await File.WriteAllTextAsync(path: extra, contents: outcomeText).ConfigureAwait(continueOnCapturedContext: true); break;
                    case "token": outcome["value"]!["token"] = Guid.NewGuid().ToString("N"); break;
                    case "input": barrier["value"]!["input"]!["sha256"] = new string('0', 64); break;
                    case "shape": outcome["value"]!["outputs"]![0]!["type"] = "System.String"; break;
                    case "tool":
                        barrier["value"]!["tools"]!.AsArray().Single(tool =>
                        tool!["path"]!.GetValue<string>().EndsWith("/MonoTargetsTasks.dll", StringComparison.Ordinal))!["sha256"] = new string('0', 64); break;
                }
                if (attack != "missing-barrier") await File.WriteAllTextAsync(path: barrierPath, contents: barrier.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
                if (attack != "missing-outcome") await File.WriteAllTextAsync(path: outcomePath, contents: outcome.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
                var rejected = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(rejected.ExitCode).IsNotEqualTo(0).Because(attack);
                await Assert.That(rejected.Output).Contains("CAPTURE_JSON_RECEIPT_");
                await File.WriteAllTextAsync(path: barrierPath, contents: barrierText).ConfigureAwait(continueOnCapturedContext: true);
                await File.WriteAllTextAsync(path: outcomePath, contents: outcomeText).ConfigureAwait(continueOnCapturedContext: true);
                if (File.Exists(extra)) File.Delete(extra);
            }
        }
    }

    [Test]
    [Arguments("constructor")]
    [Arguments("setter")]
    [Arguments("input-mutation")]
    public async Task PinnedJsonFactoryRefusesCompetingDeclarationBeforeConstructorOrSetter(string attack)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "input.json", text: """{"items":{}}""");
        fixture.Write(relative: "main.proj", text: $$"""
            <Project>
              <UsingTask TaskName="ReadWasmProps" TaskFactory="RoslynCodeTaskFactory"
                AssemblyFile="$(MSBuildToolsPath)/Microsoft.Build.Tasks.Core.dll">
                <Task><Code Type="Class" Language="cs"><![CDATA[
                  public sealed class ReadWasmProps : Microsoft.Build.Utilities.Task
                  {
                    public ReadWasmProps() { {{(attack == "constructor" ? """System.IO.File.AppendAllText("activation.txt", "constructor\n");""" : "")}} }
                    public string JsonFilePath
                    {
                      get { return ""; }
                      set { {{(attack == "setter" ? """System.IO.File.AppendAllText("activation.txt", "setter\n");"""
                          : attack == "input-mutation" ? """System.IO.File.WriteAllText(value, "changed");""" : "")}} }
                    }
                    public override bool Execute() { return true; }
                  }
                ]]></Code></Task>
              </UsingTask>
              <Target Name="Build"><ReadWasmProps JsonFilePath="input.json" /></Target>
            </Project>
            """);
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        await Assert.That(File.Exists(fixture.Record)).IsFalse();
        await Assert.That(File.Exists(Path.Combine(path1: fixture.Session, path2: "work/repo/activation.txt"))).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(path1: fixture.Session, path2: "work/repo/input.json")).ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo("""{"items":{}}""");
    }

    [Test]
    [Arguments("absent")]
    [Arguments("token")]
    [Arguments("context")]
    [Arguments("duplicate")]
    [Arguments("replay")]
    [Arguments("thread")]
    [Arguments("asynchronous")]
    [Arguments("cancel")]
    public async Task PinnedJsonFactoryRequiresNativeReceiptBeforeSdkActivation(string attack)
    {
        using var fixture = new Fixture();
        string probe = await fixture.PrepareNativeJsonProbe().ConfigureAwait(continueOnCapturedContext: true);
        var probed = await ReleaseTestPaths.Run(Path.Combine(path1: fixture.Session, path2: "frozen/sdk/dotnet"), probe, fixture.Session, attack).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(probed.ExitCode).IsEqualTo(0).Because(probed.Output);
        using var observed = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(path1: fixture.Session, path2: "probe-result.json")).ConfigureAwait(continueOnCapturedContext: true));
        Console.WriteLine("JSON_FACTORY_NATIVE_BOUNDARY " + observed.RootElement.GetRawText());
        await Assert.That(observed.RootElement.GetProperty("requests").GetInt32()).IsEqualTo(attack == "cancel" ? 0 : 1);
        await Assert.That(observed.RootElement.GetProperty("nativeContext").GetBoolean()).IsEqualTo(attack != "cancel");
        await Assert.That(observed.RootElement.GetProperty("sdkLoaded").GetBoolean()).IsFalse();
        await Assert.That(observed.RootElement.GetProperty("succeeded").GetBoolean()).IsFalse();
    }

    [Test]
    [Arguments("valid")]
    [Arguments("assembly")]
    [Arguments("recipe")]
    [Arguments("group")]
    [Arguments("body")]
    [Arguments("factory")]
    [Arguments("override")]
    [Arguments("project-mutation")]
    [Arguments("child-bypass")]
    [Arguments("host-injection")]
    [Arguments("input")]
    public async Task PinnedJsonFactoryRejectsChangedBindingsBeforeNativeActivation(string attack)
    {
        using var fixture = new Fixture();
        string probe = await fixture.PrepareNativeJsonProbe().ConfigureAwait(continueOnCapturedContext: true);
        string recipe = Path.Combine(path1: fixture.Session,
            path2: "frozen/sdk/packs/Microsoft.NET.Runtime.WebAssembly.Sdk/10.0.15/Sdk/WasmApp.Common.targets");
        if (attack == "assembly")
            await File.AppendAllTextAsync(path: Path.Combine(path1: fixture.Session,
                path2: "frozen/sdk/packs/Microsoft.NET.Runtime.MonoTargets.Sdk/10.0.15/tasks/net10.0/MonoTargetsTasks.dll"), contents: "changed").ConfigureAwait(continueOnCapturedContext: true);
        else if (attack == "recipe") await File.AppendAllTextAsync(path: recipe, contents: "\n").ConfigureAwait(continueOnCapturedContext: true);
        else if (attack is "group" or "body" or "factory")
        {
            var document = System.Xml.Linq.XDocument.Load(recipe, System.Xml.Linq.LoadOptions.PreserveWhitespace);
            var declaration = document.Descendants().Single(element => element.Name.LocalName == "UsingTask"
                && element.Attribute("TaskName")?.Value == "ReadWasmProps");
            if (attack == "group")
                declaration.Descendants().Single(element => element.Name.LocalName == "EmccProperties")
                    .SetAttributeValue("ParameterType", "System.String");
            else if (attack == "body") declaration.Add(new System.Xml.Linq.XElement("Task", "unadmitted initialization"));
            else declaration.SetAttributeValue("TaskFactory", "Unadmitted.Factory");
            document.Save(recipe);
        }
        else if (attack == "override")
            await File.WriteAllTextAsync(path: Path.Combine(path1: fixture.Session, path2: "work/repo/artifacts/capture-overrides.targets"), contents: "<Project />").ConfigureAwait(continueOnCapturedContext: true);
        else if (attack == "project-mutation")
        {
            string project = Path.Combine(path1: fixture.Session, path2: "work/repo/main.proj");
            var document = System.Xml.Linq.XDocument.Load(project);
            document.Descendants("Import").Remove();
            document.Save(project);
        }
        else if (attack == "input")
            await File.WriteAllTextAsync(path: Path.Combine(path1: fixture.Session, path2: "work/repo/input.json"), contents: """{"items":{"changed":[]}}""").ConfigureAwait(continueOnCapturedContext: true);
        var result = await ReleaseTestPaths.Run(Path.Combine(path1: fixture.Session, path2: "frozen/sdk/dotnet"), probe, fixture.Session,
            attack == "child-bypass" ? "host-child" : attack == "host-injection" ? "host-injection" : "host").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        using var observed = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(path1: fixture.Session, path2: "probe-result.json")).ConfigureAwait(continueOnCapturedContext: true));
        Console.WriteLine("JSON_FACTORY_NATIVE_IDENTITY " + observed.RootElement.GetRawText());
        await Assert.That(observed.RootElement.GetProperty("succeeded").GetBoolean()).IsEqualTo(attack == "valid").Because(result.Output);
        await Assert.That(observed.RootElement.GetProperty("sdkLoaded").GetBoolean()).IsEqualTo(attack == "valid");
        if (attack != "valid")
            await Assert.That(result.Output).Contains(attack switch
            {
                "assembly" => "CAPTURE_JSON_IDENTITY_UNSUPPORTED",
                "override" => "CAPTURE_JSON_OVERRIDE_CHANGED",
                "host-injection" => "CAPTURE_HOST_PROPERTIES_UNSUPPORTED",
                "child-bypass" => "CAPTURE_CHILD_CAPTURE_PROPERTIES_UNSUPPORTED",
                "input" or "project-mutation" => "CAPTURE_ORIGINAL_MUTATED",
                _ => "CAPTURE_JSON_DECLARATION_UNSUPPORTED"
            });
        else
        {
            var outcomes = Directory.EnumerateFiles(path: Path.Combine(path1: fixture.Session, path2: "private/events"), searchPattern: "*.json")
                .Select(path => JsonNode.Parse(File.ReadAllText(path))!)
                .Where(value => value["operation"]!.GetValue<string>() == "json-factory-outcome").Select(value => value["value"]!).ToArray();
            await Assert.That(outcomes.Length).IsEqualTo(2);
            await Assert.That(outcomes.Select(value => value["id"]!.GetValue<string>()).Distinct().Count()).IsEqualTo(2);
            await Assert.That(outcomes.Select(value => value["token"]!.GetValue<string>()).Distinct().Count()).IsEqualTo(2);
        }
    }

    [Test]
    [Arguments("properties", false)]
    [Arguments("metadata-removal", true)]
    [Arguments("metadata-additional", false)]
    [Arguments("native-flags", true)]
    public async Task PinnedJsonFactoryPreservesCapturePropertiesAtNativeChildDispatch(string mode, bool succeeds)
    {
        using var fixture = new Fixture();
        string probe = await fixture.PrepareNativeJsonProbe().ConfigureAwait(continueOnCapturedContext: true);
        var result = await ReleaseTestPaths.Run(Path.Combine(path1: fixture.Session, path2: "frozen/sdk/dotnet"), probe,
            fixture.Session, "host-" + mode).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        using var observed = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(path1: fixture.Session, path2: "probe-result.json")).ConfigureAwait(continueOnCapturedContext: true));
        await Assert.That(observed.RootElement.GetProperty("succeeded").GetBoolean()).IsEqualTo(succeeds).Because(result.Output);
        await Assert.That(observed.RootElement.GetProperty("sdkLoaded").GetBoolean()).IsEqualTo(succeeds);
        if (!succeeds)
            await Assert.That(result.Output).Contains("CAPTURE_CHILD_CAPTURE_PROPERTIES_UNSUPPORTED");
        else
        {
            var outcomes = Directory.EnumerateFiles(path: Path.Combine(path1: fixture.Session, path2: "private/events"), searchPattern: "*.json")
                .Select(path => JsonNode.Parse(File.ReadAllText(path))!)
                .Where(value => value["operation"]!.GetValue<string>() == "json-factory-outcome").ToArray();
            await Assert.That(outcomes.Length).IsEqualTo(1);
        }
    }

    [Test]
    [Arguments("override")]
    [Arguments("imported")]
    [Arguments("repeat")]
    public async Task PinnedJsonFactoryRejectsChildDeclarationsBeforeSdkLoading(string mode)
    {
        using var fixture = new Fixture();
        string probe = await fixture.PrepareNativeJsonProbe().ConfigureAwait(continueOnCapturedContext: true);
        var result = await ReleaseTestPaths.Run(Path.Combine(path1: fixture.Session, path2: "frozen/sdk/dotnet"), probe,
            fixture.Session, "host-child-" + mode).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        using var observed = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(path1: fixture.Session, path2: "probe-result.json")).ConfigureAwait(continueOnCapturedContext: true));
        await Assert.That(observed.RootElement.GetProperty("sdkLoaded").GetBoolean()).IsFalse().Because(result.Output);
        await Assert.That(observed.RootElement.GetProperty("succeeded").GetBoolean()).IsFalse();
    }

    [Test]
    public async Task PinnedJsonFactoryRetainsFailedOutcomeAfterDelegatedCleanup()
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "input.json", text: "{invalid-json");
        fixture.Write(relative: "main.proj", text: """
            <Project Sdk="Microsoft.NET.Sdk.BlazorWebAssembly">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <Target Name="CaptureJson"><ReadWasmProps JsonFilePath="input.json" /></Target>
            </Project>
            """);
        var result = await fixture.Capture(project: "main.proj", target: "CaptureJson").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        await Assert.That(File.Exists(fixture.Record)).IsFalse();
        var events = Directory.EnumerateFiles(path: Path.Combine(path1: fixture.Session, path2: "private/events"), searchPattern: "*.json")
            .Select(path => JsonNode.Parse(File.ReadAllText(path))!).ToArray();
        var barrier = events.Single(value => value["operation"]!.GetValue<string>() == "json-factory-barrier")["value"]!;
        var outcome = events.Single(value => value["operation"]!.GetValue<string>() == "json-factory-outcome")["value"]!;
        await Assert.That(outcome["id"]!.GetValue<string>()).IsEqualTo(barrier["id"]!.GetValue<string>());
        await Assert.That(outcome["succeeded"]!.GetValue<bool>()).IsFalse();
        var invocation = events.Single(value => value["operation"]!.GetValue<string>() == "invocation-finished"
            && value["value"]!["task"]!.GetValue<string>() == "ReadWasmProps")["value"]!;
        await Assert.That(invocation["succeeded"]!.GetValue<bool>()).IsFalse();
    }

    private const string NativeJsonReceiptProbe = """
        using System.Runtime.CompilerServices;
        using System.Runtime.Loader;
        using System.Text.Json;
        using Microsoft.Build.Evaluation;
        using Microsoft.Build.Execution;
        using Microsoft.Build.Framework;
        internal static class Program
        {
            public static int Main(string[] args)
            {
                Environment.SetEnvironmentVariable("MSBUILDLOGTASKINPUTS", "1");
                Environment.SetEnvironmentVariable("MSBUILDDISABLENODEREUSE", "1");
                string sdk = Path.Combine(args[0], "frozen/sdk/sdk/10.0.404");
                Environment.SetEnvironmentVariable("MSBUILD_EXE_PATH", Path.Combine(sdk, "MSBuild.dll"));
                Environment.SetEnvironmentVariable("MSBuildSDKsPath", Path.Combine(sdk, "Sdks"));
                Environment.SetEnvironmentVariable("MSBuildExtensionsPath", sdk);
                Environment.SetEnvironmentVariable("DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR", Path.Combine(args[0], "frozen/sdk"));
                AssemblyLoadContext.Default.Resolving += (context, name) =>
                {
                    string path = Path.Combine(sdk, name.Name + ".dll");
                    return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
                };
                return Run(args);
            }
            [MethodImpl(MethodImplOptions.NoInlining)]
            private static int Run(string[] args)
            {
                bool sdkLoaded = false;
                AppDomain.CurrentDomain.AssemblyLoad += (_, value) =>
                {
                    if (value.LoadedAssembly.GetName().Name == "MonoTargetsTasks") sdkLoaded = true;
                };
                if (args[1].StartsWith("host", StringComparison.Ordinal))
                {
                    Environment.SetEnvironmentVariable("CONFIGURATOR_CAPTURE_GRAPH", Guid.NewGuid().ToString("N"));
                    string tasks = Path.Combine(args[0], "private/tool/Configurator.BuildCapture.Tasks.dll");
                    AssemblyLoadContext.Default.LoadFromAssemblyPath(tasks);
                    var tool = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(args[0], "private/tool/Configurator.BuildCapture.dll"));
                    string[] hostArguments = ["--host", args[0], Path.Combine(args[0], "work/repo/main.proj"),
                        args[1] switch
                        {
                            "host-child" => "ProbeChild",
                            "host-properties" => "ProbeProperties",
                            "host-metadata-removal" => "ProbeMetadataRemoval",
                            "host-metadata-additional" => "ProbeMetadataAdditional",
                            "host-native-flags" => "ProbeNativeFlags",
                            "host-child-override" => "ProbeOverride",
                            "host-child-imported" => "ProbeImported",
                            "host-child-repeat" => "ProbeRepeat",
                            _ => "Probe"
                        },
                        "ConfiguratorCaptureSession=" + args[0],
                        "ConfiguratorCaptureTool=" + tasks,
                        "ConfiguratorCaptureOverrides=" + Path.Combine(args[0], "work/repo/artifacts/capture-overrides.targets"),
                        "CustomAfterMicrosoftCommonProps=" + Path.Combine(args[0], "work/repo/artifacts/capture-early.props"),
                        "CustomBeforeMicrosoftCommonTargets=" + Path.Combine(args[0], "work/repo/artifacts/capture-overrides.targets")];
                    if (args[1] == "host-injection")
                        hostArguments = hostArguments.Where(value => !value.StartsWith("CustomBeforeMicrosoftCommonTargets=", StringComparison.Ordinal)).ToArray();
                    int exit;
                    try { exit = (int)tool.EntryPoint!.Invoke(null, [hostArguments])!; }
                    catch (System.Reflection.TargetInvocationException error)
                    {
                        for (Exception? current = error; current is not null; current = current.InnerException)
                            foreach (System.Text.RegularExpressions.Match code in
                                System.Text.RegularExpressions.Regex.Matches(current.Message, @"CAPTURE_[A-Z0-9_]+"))
                                Console.WriteLine(code.Value);
                        exit = 1;
                    }
                    File.WriteAllText(Path.Combine(args[0], "probe-result.json"),
                        JsonSerializer.Serialize(new { sdkLoaded, succeeded = exit == 0 }));
                    return 0;
                }
                using var collection = new ProjectCollection();
                using var manager = new BuildManager();
                var logger = new ProbeLogger(args[1]);
                var parameters = new BuildParameters(collection)
                {
                    Loggers = [logger], UseSynchronousLogging = args[1] != "asynchronous", MaxNodeCount = 1,
                    EnableNodeReuse = false, DisableInProcNode = false, ShutdownInProcNodeOnBuildFinish = true
                };
                var globals = new Dictionary<string, string?>
                {
                    ["ConfiguratorCaptureOverrides"] = Path.Combine(args[0], "work/repo/artifacts/capture-overrides.targets"),
                    ["ProbeAssembly"] = typeof(Program).Assembly.Location,
                    ["CaptureTool"] = Path.Combine(args[0], "private/tool/Configurator.BuildCapture.Tasks.dll"),
                    ["UseSharedCompilation"] = "false", ["BuildInParallel"] = "false"
                };
                var result = manager.Build(parameters, new BuildRequestData(Path.Combine(args[0], "work/repo/main.proj"),
                    globals, null, [args[1] == "cancel" ? "CancelProbe" : "Probe"], null));
                File.WriteAllText(Path.Combine(args[0], "probe-result.json"), JsonSerializer.Serialize(new
                {
                    requests = logger.Requests, nativeContext = logger.NativeContext, sdkLoaded,
                    succeeded = result.OverallResult == BuildResultCode.Success
                }));
                return 0;
            }
        }
        public sealed class CancelledReader : ITask
        {
            public IBuildEngine BuildEngine { get; set; } = null!;
            public ITaskHost HostObject { get; set; } = null!;
            [Required] public string CaptureTool { get; set; } = "";
            public bool Execute()
            {
                var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(CaptureTool);
                var factory = (ITaskFactory)Activator.CreateInstance(
                    assembly.GetType("Configurator.BuildCapture.ReadWasmPropsCaptureFactory", true)!)!;
                if (!factory.Initialize("ReadWasmProps", new Dictionary<string, TaskPropertyInfo>(),
                    "pinned-json-reader-10.0.404", BuildEngine)) throw new InvalidOperationException();
                var task = factory.CreateTask(BuildEngine);
                task.BuildEngine = BuildEngine;
                task.HostObject = HostObject;
                ((ICancelableTask)task).Cancel();
                bool result = task.Execute();
                factory.CleanupTask(task);
                factory.CleanupTask(task);
                return result;
            }
        }
        internal sealed class ProbeLogger(string attack) : ILogger
        {
            private BuildEventContext? _current;
            public int Requests { get; private set; }
            public bool NativeContext { get; private set; }
            public LoggerVerbosity Verbosity { get; set; } = LoggerVerbosity.Diagnostic;
            public string? Parameters { get; set; }
            public void Initialize(IEventSource source)
            {
                source.TaskStarted += (_, args) => _current = args.BuildEventContext;
                source.TaskFinished += (_, _) => _current = null;
                source.CustomEventRaised += (_, args) =>
                {
                    if (args is not IExtendedBuildEventArgs extended
                        || extended.ExtendedType != "Configurator.ReadWasmProps.Capture") return;
                    Requests++;
                    NativeContext = _current is not null && _current.Equals(args.BuildEventContext);
                    var fields = extended.ExtendedMetadata!;
                    if (attack == "absent") return;
                    fields["ack-token"] = attack is "token" or "replay" ? "previous-token" : fields["token"];
                    fields["ack-context"] = attack is "context" or "replay" ? "previous-context" : Context(args.BuildEventContext);
                    fields["ack-thread"] = attack == "thread" ? "-1" : Environment.CurrentManagedThreadId.ToString();
                    fields["ack-count"] = attack == "duplicate" ? "2" : "1";
                };
            }
            private static string Context(BuildEventContext? c) => c is null ? "none" :
                $"{c.SubmissionId}/{c.NodeId}/{c.EvaluationId}/{c.ProjectInstanceId}/{c.ProjectContextId}/{c.TargetId}/{c.TaskId}/{c.BuildRequestId}";
            public void Shutdown() { }
        }
        """;
}
