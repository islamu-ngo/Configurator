using System.Text.Json.Nodes;

namespace Configurator.Architecture.Tests;

[NotInParallel]
internal sealed partial class BuildInputCaptureTests
{
    private static string Tool => Environment.GetEnvironmentVariable("CONFIGURATOR_BUILD_CAPTURE_TEST_TOOL") ?? Path.Combine(path1: ReleaseTestPaths.Root,
        path2: "eng/configurator/Configurator.BuildCapture/bin/Release/net10.0/Configurator.BuildCapture.dll");
    private static readonly string[] NamespaceNames =
        ["repo/src/probe/input.txt", "repo/src/probe/main.proj", "repo/src/probe/unused.txt"];

    [Test]
    [Arguments("freeze")]
    [Arguments("outcome")]
    [Arguments("identity")]
    public async Task EachInvocationRequiresItsOwnFrozenInputsIdentityAndOutcome(string attack)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "first.txt", text: "first synthetic input");
        fixture.Write(relative: "second.txt", text: "second synthetic input");
        fixture.Write(relative: "main.proj", text: """
            <Project><Target Name="Build">
              <Copy SourceFiles="first.txt" DestinationFiles="out/first.txt" />
              <Copy SourceFiles="second.txt" DestinationFiles="out/second.txt" />
            </Target></Project>
            """);
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        var capture = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))!;
        var copies = capture["invocations"]!.AsArray()
            .Where(invocation => invocation!["task"]!.GetValue<string>() == "Copy").ToArray();
        await Assert.That(copies.Length).IsEqualTo(2);
        await Assert.That(copies.Select(invocation => invocation!["id"]!.GetValue<string>()).Distinct().Count()).IsEqualTo(2);
        var sourceParameters = copies.Select(invocation => invocation!["parameters"]!.AsArray()
            .Single(parameter => parameter!["name"]!.GetValue<string>() == "SourceFiles")!).ToArray();
        await Assert.That(sourceParameters.All(parameter => parameter["type"]!.GetValue<string>()
            == "Microsoft.Build.Framework.ITaskItem[]")).IsTrue();
        await Assert.That(sourceParameters.SelectMany(parameter => parameter["inputs"]!.AsArray())
            .Select(input => input!["path"]!.GetValue<string>()).Order(StringComparer.Ordinal).ToArray())
            .IsEquivalentTo(["repo/first.txt", "repo/second.txt"]);

        string id = copies[0]!["id"]!.GetValue<string>();
        foreach (string path in Directory.EnumerateFiles(path: Path.Combine(path1: fixture.Session, path2: "private/events"), searchPattern: "*.json"))
        {
            var entry = JsonNode.Parse(await File.ReadAllTextAsync(path).ConfigureAwait(continueOnCapturedContext: true))!;
            if (entry["path"]!.GetValue<string>() != id) continue;
            string operation = entry["operation"]!.GetValue<string>();
            if (attack == "freeze" && operation == "invocation-freeze")
            {
                File.Delete(path);
                break;
            }
            if (attack != "freeze" && operation == "invocation-finished")
            {
                if (attack == "outcome") entry["value"]!["succeeded"] = false;
                else entry["value"]!["project"] = "repo/substituted.proj";
                await File.WriteAllTextAsync(path: path, contents: entry.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
                break;
            }
        }
        var rejected = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(rejected.ExitCode).IsNotEqualTo(0);
        await Assert.That(rejected.Output).Contains("CAPTURE_INVOCATION_RECEIPT_INVALID");
    }

    [Test]
    public async Task EvaluatedGraphIncludesLateSourcesImportsResourcesAndTransitiveProjects()
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "main.csproj", text: """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup>
              <Import Project="late.targets" />
              <ItemGroup><ProjectReference Include="child/child.csproj" /><EmbeddedResource Include="resource.txt" /></ItemGroup>
            </Project>
            """);
        fixture.Write(relative: "late.targets", text: """
            <Project><Target Name="LateSource" BeforeTargets="CoreCompile">
              <ItemGroup><Compile Include="late.cs" /></ItemGroup>
            </Target></Project>
            """);
        fixture.Write(relative: "late.cs", text: "public sealed class Parent { public Child Value { get; } = new(); }");
        fixture.Write(relative: "resource.txt", text: "synthetic resource");
        fixture.Write(relative: "child/child.csproj", text: """
            <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>
            """);
        fixture.Write(relative: "child/Child.cs", text: "public sealed class Child;");
        var result = await fixture.Capture(project: "main.csproj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        await Assert.That(File.Exists(fixture.Record)).IsTrue()
            .Because("A successful build without an evaluated closure cannot qualify its inputs.");
        var capture = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))!;
        var inputs = capture["inputs"]!.AsArray().Select(item => item!["path"]!.GetValue<string>()).ToArray();
        foreach (string path in new[] { "repo/main.csproj", "repo/late.targets", "repo/late.cs",
            "repo/resource.txt", "repo/child/child.csproj", "repo/child/Child.cs" })
            await Assert.That(inputs).Contains(path);
        await Assert.That(inputs.Any(path => path.Contains("Microsoft.CodeAnalysis.NetAnalyzers.dll", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    [Arguments("subprocess")]
    [Arguments("mutation")]
    [Arguments("unsafe-alias")]
    public async Task UnadmittedExecutionCannotProduceASealedCapture(string attack)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "input.txt", text: "original");
        string operation = attack switch
        {
            "subprocess" => """<Exec Command="dotnet --version" />""",
            "mutation" => """<WriteLinesToFile File="input.txt" Lines="changed" Overwrite="true" />""",
            "unsafe-alias" => """<Copy SourceFiles="escape.txt" DestinationFiles="out/result.txt" />""",
            _ => throw new InvalidOperationException()
        };
        fixture.Write(relative: "main.proj", text: $"""
            <Project><Target Name="Build">{operation}</Target></Project>
            """);
        if (attack == "unsafe-alias")
            File.CreateSymbolicLink(path: Path.Combine(path1: fixture.Root, path2: "escape.txt"), pathToTarget: Path.Combine(path1: fixture.Root, path2: "input.txt"));
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsNotEqualTo(0)
            .Because("Capture admission must reject the executed attack, rather than endorse its successful build.");
        await Assert.That(File.Exists(fixture.Record)).IsFalse();
    }

    [Test]
    [Arguments("omission")]
    [Arguments("substitution")]
    [Arguments("package-byte")]
    public async Task SealedCaptureRejectsOmittedSubstitutedAndChangedDependencyBytes(string attack)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "main.proj", text: """
            <Project><Target Name="Build"><Copy SourceFiles="input.txt" DestinationFiles="out/result.txt" /></Target></Project>
            """);
        fixture.Write(relative: "input.txt", text: "first input");
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        await Assert.That(File.Exists(fixture.Record)).IsTrue();
        var valid = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(valid.ExitCode).IsEqualTo(0).Because(valid.Output);
        var capture = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))!;
        if (attack == "omission") capture["inputs"]!.AsArray().RemoveAt(0);
        if (attack == "substitution") capture["inputs"]![0]!["sha256"] = new string('0', 64);
        if (attack == "package-byte")
            await File.WriteAllTextAsync(path: Path.Combine(path1: fixture.Session, path2: "frozen/repo/input.txt"), contents: "changed dependency").ConfigureAwait(continueOnCapturedContext: true);
        await File.WriteAllTextAsync(path: fixture.Record, contents: capture.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
        await File.WriteAllTextAsync(path: Path.Combine(path1: fixture.Session, path2: "capture.sha256"),
            contents: ReleaseTestPaths.Hash(await File.ReadAllBytesAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))).ConfigureAwait(continueOnCapturedContext: true);
        var check = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(check.ExitCode).IsNotEqualTo(0).Because(attack);
    }

    [Test]
    public async Task ControlledCheckRequiresCapturedExecutableInsteadOfAcceptingASuppliedReport()
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "main.proj", text: """<Project><Target Name="Build" /></Project>""");
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        await Assert.That(File.Exists(fixture.Record)).IsTrue()
            .Because("A controlled check must bind to an actual evaluated capture before selecting an executable.");
        var check = await ReleaseTestPaths.Run("dotnet", Tool, "--run-check", fixture.Session,
            "Configurator.Core", Path.Combine(path1: fixture.Session, path2: "checks")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(check.ExitCode).IsNotEqualTo(0);
        await Assert.That(check.Output).Contains("CAPTURE_CHECK_EXECUTABLE_MISSING");
    }

    [Test]
    public async Task StaleIntermediatesCannotEnterANewCapture()
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "main.proj", text: """
            <Project><Target Name="Build"><Copy SourceFiles="obj/stale.txt" DestinationFiles="out/result.txt" /></Target></Project>
            """);
        fixture.Write(relative: "obj/stale.txt", text: "stale previous build");
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        await Assert.That(File.Exists(fixture.Record)).IsFalse();
    }

    [Test]
    public async Task GeneratedInputMutationRejectsTheEarlierConsumedGeneration()
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "main.proj", text: """
            <Project><Target Name="Build">
              <MakeDir Directories="obj" />
              <WriteLinesToFile File="obj/consumed.txt" Lines="first" Overwrite="true" />
              <Copy SourceFiles="obj/consumed.txt" DestinationFiles="out/consumed.txt" />
              <WriteLinesToFile File="obj/consumed.txt" Lines="second" Overwrite="true" />
            </Target></Project>
            """);
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(path1: fixture.Session, path2: "work/repo/out/consumed.txt")).ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo("first" + Environment.NewLine);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(path1: fixture.Session, path2: "work/repo/obj/consumed.txt")).ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo("second" + Environment.NewLine);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        await Assert.That(File.Exists(fixture.Record)).IsFalse();
    }

    [Test]
    public async Task ChangedConsumedPackageBytesInvalidateTheSealedGraph()
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "main.csproj", text: """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <ItemGroup><PackageReference Include="YamlDotNet" /></ItemGroup>
            </Project>
            """);
        fixture.Write(relative: "Example.cs", text: "namespace Configurator.CaptureFixture; public sealed class Example;");
        await fixture.RestorePackages("main.csproj").ConfigureAwait(continueOnCapturedContext: true);
        var result = await fixture.Capture(project: "main.csproj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        var valid = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(valid.ExitCode).IsEqualTo(0).Because(valid.Output);
        var record = JsonNode.Parse(await File.ReadAllTextAsync(fixture.Record).ConfigureAwait(continueOnCapturedContext: true))!;
        string package = record["inputs"]!.AsArray().Select(input => input!["path"]!.GetValue<string>())
            .Single(path => path.StartsWith("package/yamldotnet/", StringComparison.Ordinal)
                && path.EndsWith("/YamlDotNet.dll", StringComparison.Ordinal));
        string frozen = Path.Combine(path1: fixture.Session, path2: "frozen", path3: package);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(frozen, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        await File.AppendAllTextAsync(path: frozen, contents: "synthetic package mutation").ConfigureAwait(continueOnCapturedContext: true);
        var changed = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(changed.ExitCode).IsNotEqualTo(0);
        await Assert.That(changed.Output).Contains("CAPTURE_BYTES_CHANGED");
    }

    [Test]
    [Arguments("focused")]
    [Arguments("missing")]
    [Arguments("failed")]
    [Arguments("skipped")]
    [Arguments("unbound")]
    [Arguments("report-substitution")]
    public async Task ControlledExecutionCannotPromoteIncompleteOrSubstitutedEvidence(string scenario)
    {
        using var fixture = new Fixture();
        const string project = "tests/Configurator.Core.Tests/Configurator.Core.Tests.csproj";
        fixture.Write(relative: project, text: """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>
                <IsTestProject>true</IsTestProject><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>
                <EnableMicrosoftTestingPlatformExtensions>true</EnableMicrosoftTestingPlatformExtensions>
              </PropertyGroup>
              <ItemGroup><PackageReference Include="TUnit" /></ItemGroup>
            </Project>
            """);
        fixture.Write(relative: ".ci/scripts/prepare-test-evidence.cs",
            text: await File.ReadAllTextAsync(Path.Combine(path1: ReleaseTestPaths.Root, path2: ".ci/scripts/prepare-test-evidence.cs")).ConfigureAwait(continueOnCapturedContext: true));
        string attribute = scenario == "skipped" ? """[Skip("Synthetic skipped-execution counterexample")]""" : "";
        string body = scenario == "failed"
            ? """await Task.Yield(); throw new InvalidOperationException("Synthetic failed-execution counterexample");"""
            : """await Assert.That(typeof(SyntheticChecks).Assembly.GetName().Name).IsEqualTo("Configurator.Core.Tests");""";
        fixture.Write(relative: "tests/Configurator.Core.Tests/SyntheticChecks.cs", text: $$"""
            namespace Configurator.Core.Tests;
            public sealed class SyntheticChecks
            {
                [Test] public async Task Control()
                {
                    await Assert.That(typeof(SyntheticChecks).Assembly.GetName().Name).IsEqualTo("Configurator.Core.Tests");
                }
                [Test] {{attribute}}
                public async Task Scenario() { {{body}} }
            }
            """);
        await fixture.RestorePackages(project).ConfigureAwait(continueOnCapturedContext: true);
        var captured = await fixture.Capture(project: project, target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(captured.ExitCode).IsEqualTo(0).Because(captured.Output);
        string output = Path.Combine(path1: fixture.Session, path2: "checks");
        var arguments = new List<string> { Tool, "--run-check", fixture.Session, "Configurator.Core", output };
        if (scenario is "focused" or "missing")
            arguments.AddRange(["--filter", scenario == "focused" ? "/*/*/SyntheticChecks/Control" : "/*/*/AbsentChecks/*"]);
        var ran = await ReleaseTestPaths.Run("dotnet", arguments.ToArray()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(ran.ExitCode == 0).IsEqualTo(scenario is "focused" or "unbound" or "report-substitution").Because(ran.Output);
        string executionPath = Path.Combine(path1: output, path2: "execution.json");
        string reportPath = Directory.EnumerateFiles(path: output, searchPattern: "Configurator.Core-*-captured.json").Single();
        var execution = JsonNode.Parse(await File.ReadAllTextAsync(executionPath).ConfigureAwait(continueOnCapturedContext: true))!;
        if (scenario == "focused") await Assert.That(execution["scope"]!.GetValue<string>()).IsEqualTo("focused");
        if (scenario is "failed" or "missing" or "skipped")
            await Assert.That(execution["outcome"]!.GetValue<string>()).IsEqualTo("failed");
        if (scenario == "skipped") await Assert.That(execution["skipped"]!.GetValue<long>()).IsEqualTo(1);
        if (scenario is "unbound" or "report-substitution")
        {
            var valid = await ReleaseTestPaths.Run("dotnet", Tool, "--verify-check", fixture.Session, executionPath, reportPath).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(valid.ExitCode).IsEqualTo(0).Because(valid.Output);
            var staged = await fixture.VerifyWithoutSdk("--verify-check", fixture.Session, executionPath, reportPath).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(staged.ExitCode).IsEqualTo(0).Because(staged.Output);
            if (scenario == "unbound")
            {
                execution["safeReportHash"] = new string('0', 64);
                await File.WriteAllTextAsync(path: executionPath, contents: execution.ToJsonString()).ConfigureAwait(continueOnCapturedContext: true);
            }
            else await File.AppendAllTextAsync(path: reportPath, contents: " ").ConfigureAwait(continueOnCapturedContext: true);
        }
        var rejected = await ReleaseTestPaths.Run("dotnet", Tool, "--verify-check", fixture.Session, executionPath, reportPath).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(rejected.ExitCode).IsNotEqualTo(0);
    }

    [Test]
    public async Task CapturedEngineeringCheckBindsItsPrivateVerifierProfile()
    {
        using var fixture = new Fixture();
        const string directory = "eng/release/tests/Configurator.ReleaseEngineering.Tests/";
        const string project = directory + "Configurator.ReleaseEngineering.Tests.csproj";
        fixture.Write(relative: project, text: """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>
                <IsTestProject>true</IsTestProject><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>
                <EnableMicrosoftTestingPlatformExtensions>true</EnableMicrosoftTestingPlatformExtensions>
              </PropertyGroup>
              <ItemGroup><PackageReference Include="TUnit" /></ItemGroup>
              <Import Project="../../TestVerifierProfile.targets" />
            </Project>
            """);
        foreach (string input in new[]
        {
            "eng/release/TestVerifierProfile.targets", ".ci/scripts/prepare-test-evidence.cs",
            "eng/configurator/VerifyPackageProvenance.cs", "eng/configurator/ValidateSupportQualification.cs",
            "eng/configurator/generated/browser-release-capabilities.json", "eng/configurator/generated/native-release-capabilities.json",
            "LICENSE"
        })
            fixture.Write(relative: input, text: await File.ReadAllTextAsync(Path.Combine(path1: ReleaseTestPaths.Root, path2: input))
                .ConfigureAwait(continueOnCapturedContext: true));
        fixture.Write(relative: directory + "ProfileChecks.cs", text: """
            public sealed class ProfileChecks
            {
                [Test] public async Task PrivateProfile()
                {
                    string root = Path.Combine(AppContext.BaseDirectory, "release-verifier");
                    string[] entries = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                        .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/')).ToArray();
                    await Assert.That(entries).IsEquivalentTo([
                        "admission/browser-release-capabilities.json", "admission/native-release-capabilities.json",
                        "licenses/Configurator.LICENSE", "capture/Configurator.BuildCapture.Tasks.dll",
                        "capture/Configurator.BuildCapture.dll", "capture/Configurator.BuildCapture.deps.json",
                        "capture/Configurator.BuildCapture.runtimeconfig.json", "evidence/Configurator.TestEvidence.dll",
                        "evidence/Configurator.TestEvidence.deps.json", "evidence/Configurator.TestEvidence.runtimeconfig.json",
                        "support/Configurator.SupportQualification.dll", "support/Configurator.SupportQualification.deps.json",
                        "support/Configurator.SupportQualification.runtimeconfig.json", "provenance/Configurator.PackageProvenance.dll",
                        "provenance/Configurator.PackageProvenance.deps.json", "provenance/Configurator.PackageProvenance.runtimeconfig.json"]);
                }
            }
            """);
        await fixture.RestorePackages(project).ConfigureAwait(continueOnCapturedContext: true);
        var captured = await fixture.Capture(project: project, target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(captured.ExitCode).IsEqualTo(0).Because(captured.Output);
        string output = Path.Combine(path1: fixture.Session, path2: "checks");
        var result = await ReleaseTestPaths.Run("dotnet", Tool, "--run-check", fixture.Session,
            "Configurator.ReleaseEngineering", output).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        var execution = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(path1: output, path2: "execution.json"))
            .ConfigureAwait(continueOnCapturedContext: true))!;
        var profile = execution["dependencies"]!.AsArray().Select(file => file!["path"]!.GetValue<string>())
            .Where(path => path.Contains("/release-verifier/", StringComparison.Ordinal)).ToArray();
        await Assert.That(profile.Length).IsEqualTo(16);
        string support = profile.Single(path => path.EndsWith("/support/Configurator.SupportQualification.dll", StringComparison.Ordinal));
        await File.AppendAllTextAsync(path: Path.Combine(path1: fixture.Session, path2: "frozen", path3: support), contents: "substitution").ConfigureAwait(continueOnCapturedContext: true);
        var rejected = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(rejected.ExitCode).IsNotEqualTo(0);
        await Assert.That(rejected.Output).Contains("CAPTURE_BYTES_CHANGED");
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _directory = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-capture-test-" + Guid.NewGuid().ToString("N"));
        internal string Root => Path.Combine(path1: _directory, path2: "source");
        internal string Session => Path.Combine(path1: _directory, path2: "session");
        internal string Record => Path.Combine(path1: Session, path2: "capture.json");

        internal async Task RestorePackages(string project)
        {
            // Share the SDK and package pins. Each isolated project needs a lock for its own
            // references, independent of the repository's path-specific analyzer projects.
            foreach (string name in new[] { "Directory.Packages.props", "NuGet.Config", "global.json" })
                Write(relative: name, text: await File.ReadAllTextAsync(Path.Combine(path1: ReleaseTestPaths.Root, path2: name)).ConfigureAwait(continueOnCapturedContext: true));
            var restored = await ReleaseTestPaths.RunInDirectory(workingDirectory: Root, executable: "dotnet",
                "restore", project, "--use-lock-file", "--verbosity", "quiet").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(restored.ExitCode).IsEqualTo(0).Because(restored.Output + restored.StandardError);
        }

        internal async Task<string> PrepareNativeJsonProbe()
        {
            Write(relative: "input.json", text: """{"items":{}}""");
            Write(relative: "main.proj", text: """
                <Project Sdk="Microsoft.NET.Sdk.BlazorWebAssembly">
                  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
                  <Import Project="$(ConfiguratorCaptureOverrides)" />
                  <UsingTask TaskName="CancelledReader" AssemblyFile="$(ProbeAssembly)" Condition="'$(ProbeAssembly)' != ''" />
                  <Target Name="Prepare" />
                  <Target Name="Probe"><ReadWasmProps JsonFilePath="input.json" /><ReadWasmProps JsonFilePath="input.json" /></Target>
                  <Target Name="ProbeChild"><MSBuild Projects="child.proj" Targets="Probe"
                    RemoveProperties="CustomBeforeMicrosoftCommonTargets;CustomAfterMicrosoftCommonProps" /></Target>
                  <Target Name="ProbeProperties"><MSBuild Projects="child.proj" Targets="Probe"
                    Properties="CustomBeforeMicrosoftCommonTargets=;CustomAfterMicrosoftCommonProps=" /></Target>
                  <Target Name="ProbeMetadataRemoval">
                    <ItemGroup><RemovalProject Include="child.proj">
                      <GlobalPropertiesToRemove>CustomBeforeMicrosoftCommonTargets;CustomAfterMicrosoftCommonProps</GlobalPropertiesToRemove>
                    </RemovalProject></ItemGroup>
                    <MSBuild Projects="@(RemovalProject)" Targets="Probe" />
                  </Target>
                  <Target Name="ProbeMetadataAdditional">
                    <ItemGroup><AdditionalProject Include="child.proj">
                      <AdditionalProperties>CustomBeforeMicrosoftCommonTargets=;CustomAfterMicrosoftCommonProps=</AdditionalProperties>
                    </AdditionalProject></ItemGroup>
                    <MSBuild Projects="@(AdditionalProject)" Targets="Probe" />
                  </Target>
                  <Target Name="ProbeNativeFlags"><MSBuild Projects="child.proj" Targets="Probe"
                    RemoveProperties="RuntimeIdentifier;SelfContained;PublishAot" /></Target>
                  <Target Name="ProbeOverride"><MSBuild Projects="child-override.proj" Targets="Probe" /></Target>
                  <Target Name="ProbeImported"><MSBuild Projects="child-import.proj" Targets="Probe" /></Target>
                  <Target Name="ProbeRepeat">
                    <MSBuild Projects="child-override.proj" Targets="Probe" Properties="Attempt=first"
                      ContinueOnError="WarnAndContinue" />
                    <MSBuild Projects="child-override.proj" Targets="Probe" Properties="Attempt=second" />
                  </Target>
                  <Target Name="CancelProbe"><CancelledReader CaptureTool="$(CaptureTool)" /></Target>
                </Project>
                """);
            Write(relative: "child.proj", text: """
                <Project Sdk="Microsoft.NET.Sdk.BlazorWebAssembly">
                  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
                  <Target Name="Probe"><ReadWasmProps JsonFilePath="input.json" /></Target>
                </Project>
                """);
            const string readerDeclaration = """
                <Project>
                  <UsingTask TaskName="ReadWasmProps" TaskFactory="JsonToItemsTaskFactory.JsonToItemsTaskFactory"
                    AssemblyFile="$(MSBuildToolsPath)/../../packs/Microsoft.NET.Runtime.MonoTargets.Sdk/10.0.15/tasks/net10.0/MonoTargetsTasks.dll"
                    Override="true">
                    <ParameterGroup>
                      <EmccProperties ParameterType="Microsoft.Build.Framework.ITaskItem[]" Output="true" />
                      <WasmOptConfigurationFlags ParameterType="Microsoft.Build.Framework.ITaskItem[]" Output="true" />
                      <EmccDefaultExportedFunctions ParameterType="Microsoft.Build.Framework.ITaskItem[]" Output="true" />
                      <EmccDefaultExportedRuntimeMethods ParameterType="Microsoft.Build.Framework.ITaskItem[]" Output="true" />
                      <PropertiesThatTriggerRelinking ParameterType="Microsoft.Build.Framework.ITaskItem[]" Output="true" />
                    </ParameterGroup>
                  </UsingTask>
                  <Target Name="Probe"><ReadWasmProps JsonFilePath="input.json" /></Target>
                </Project>
                """;
            Write(relative: "child-override.proj", text: readerDeclaration);
            Write(relative: "reader-override.targets", text: readerDeclaration);
            Write(relative: "child-import.proj", text: """<Project><Import Project="reader-override.targets" /></Project>""");
            var prepared = await Capture(project: "main.proj", target: "Prepare").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(prepared.ExitCode).IsEqualTo(0).Because(prepared.Output);
            // The probe references MSBuildBinPath directly, so it must use the captured SDK.
            Write(relative: "probe/global.json", text: await File.ReadAllTextAsync(
                Path.Combine(path1: ReleaseTestPaths.Root, path2: "global.json")).ConfigureAwait(continueOnCapturedContext: true));
            Write(relative: "probe/NuGet.Config", text: """<configuration><packageSources><clear /></packageSources></configuration>""");
            Write(relative: "probe/Probe.csproj", text: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>
                    <ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>
                    <TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup>
                  <ItemGroup>
                    <Reference Include="Microsoft.Build" HintPath="$(MSBuildBinPath)/Microsoft.Build.dll" Private="false" />
                    <Reference Include="Microsoft.Build.Framework" HintPath="$(MSBuildBinPath)/Microsoft.Build.Framework.dll" Private="false" />
                  </ItemGroup>
                </Project>
                """);
            Write(relative: "probe/Program.cs", text: NativeJsonReceiptProbe);
            var built = await ReleaseTestPaths.RunInDirectory(workingDirectory: Path.Combine(path1: Root, path2: "probe"), executable: "dotnet",
                "build", "Probe.csproj", "-c", "Release", "-v", "quiet", "-p:UseSharedCompilation=false").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(built.ExitCode).IsEqualTo(0).Because(built.Output + built.StandardError);
            string staged = Path.Combine(path1: Session, path2: "private/tool/probe");
            Directory.CreateDirectory(staged);
            foreach (string name in new[] { "Probe.dll", "Probe.deps.json", "Probe.runtimeconfig.json" })
                File.Copy(sourceFileName: Path.Combine(path1: Root, path2: "probe/bin/Release/net10.0", path3: name), destFileName: Path.Combine(path1: staged, path2: name));
            return Path.Combine(path1: staged, path2: "Probe.dll");
        }

        internal void WriteNamespaceProject(bool generatedWork = false)
        {
            Write(relative: "src/probe/input.txt", text: "original synthetic input");
            Write(relative: "src/probe/unused.txt", text: "unconsumed original source");
            Write(relative: "src/probe/main.proj", text: generatedWork
                ? """
                  <Project><Target Name="Build">
                    <WriteLinesToFile File="generated.cs" Lines="generated input" Overwrite="true" />
                    <Copy SourceFiles="generated.cs" DestinationFiles="bin/generated.txt" />
                    <Copy SourceFiles="input.txt" DestinationFiles="bin/output.txt" />
                  </Target></Project>
                  """
                : """
                  <Project><Target Name="Build"><Copy SourceFiles="input.txt" DestinationFiles="bin/output.txt" /></Target></Project>
                  """);
        }

        internal async Task<(int ExitCode, string Output)> VerifyWithoutSdk(params string[] arguments)
        {
            string runtime = Path.Combine(path1: _directory, path2: "runtime-only");
            string stage = Path.Combine(path1: runtime, path2: "capture");
            Directory.CreateDirectory(stage);
            string sdk = Path.Combine(path1: Session, path2: "frozen/sdk");
            string muxer = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
            File.Copy(sourceFileName: Path.Combine(path1: sdk, path2: muxer), destFileName: Path.Combine(path1: runtime, path2: muxer));
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(Path.Combine(path1: runtime, path2: muxer), File.GetUnixFileMode(Path.Combine(path1: sdk, path2: muxer)));
            foreach (string directory in new[] { "host", "shared" })
                foreach (string source in Directory.EnumerateFiles(path: Path.Combine(path1: sdk, path2: directory), searchPattern: "*", SearchOption.AllDirectories))
                {
                    string destination = Path.Combine(path1: runtime, path2: Path.GetRelativePath(relativeTo: sdk, path: source));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(sourceFileName: source, destFileName: destination);
                    if (!OperatingSystem.IsWindows())
                        File.SetUnixFileMode(destination, File.GetUnixFileMode(source));
                }
            foreach (string name in new[] { "Configurator.BuildCapture.dll", "Configurator.BuildCapture.deps.json",
                "Configurator.BuildCapture.runtimeconfig.json", "Configurator.BuildCapture.Tasks.dll" })
                File.Copy(sourceFileName: Path.Combine(Path.GetDirectoryName(Tool)!, name), destFileName: Path.Combine(path1: stage, path2: name));
            await Assert.That(Directory.Exists(Path.Combine(path1: runtime, path2: "sdk"))).IsFalse();
            return await ReleaseTestPaths.Run(Path.Combine(path1: runtime, path2: muxer),
                [Path.Combine(path1: stage, path2: "Configurator.BuildCapture.dll"), .. arguments]).ConfigureAwait(continueOnCapturedContext: true);
        }

        internal void Write(string relative, string text)
        {
            string path = Path.Combine(path1: Root, path2: relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path: path, contents: text);
        }

        internal async Task<(int ExitCode, string Output)> Capture(string project, string target, params string[] options)
        {
            // The pre-owner baseline executes the real former build path. It cannot
            // manufacture a capture; every positive completeness assertion stays Red.
            if (!File.Exists(Tool))
            {
                var old = await ReleaseTestPaths.RunInDirectory(workingDirectory: Root, executable: "dotnet", "msbuild", project,
                    "-restore", "-target:" + target, "-nologo", "-verbosity:quiet").ConfigureAwait(continueOnCapturedContext: true);
                return (old.ExitCode, old.Output + old.StandardError);
            }
            string admission = Path.Combine(path1: _directory, path2: "admission.json");
            await File.WriteAllTextAsync(path: admission, contents: System.Text.Json.JsonSerializer.Serialize(new
            {
                kind = "synthetic-build",
                files = Directory.EnumerateFiles(path: Root, searchPattern: "*", SearchOption.AllDirectories)
                    .Select(path => Path.GetRelativePath(relativeTo: Root, path: path).Replace(oldChar: '\\', newChar: '/')).Order(StringComparer.Ordinal).ToArray()
            })).ConfigureAwait(continueOnCapturedContext: true);
            return await ReleaseTestPaths.Run("dotnet",
                [Tool, "--capture", Root, project, target, Session, "--fixture-admission", admission, .. options]).ConfigureAwait(continueOnCapturedContext: true);
        }

        public void Dispose()
        {
            if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
        }
    }
}
