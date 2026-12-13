using System.Text.Json.Nodes;

namespace Configurator.Architecture.Tests;

internal sealed partial class BuildInputCaptureTests
{
    [Test]
    [Arguments(true, 0, false)]
    [Arguments(false, 0, false)]
    [Arguments(true, 16384, false)]
    [Arguments(true, 16385, false)]
    [Arguments(true, 0, true)]
    public async Task RejectedFirstPartyFactoryRetainsCorrelatedObservedEvidence(bool succeeds, int payloadLength, bool abort)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "main.proj", text: $$"""
            <Project>
              <UsingTask TaskName="SyntheticEvidenceTask" AssemblyFile="inactive.dll"
                TaskFactory="InactiveFactory" Condition="'false' == 'true'" />
              <UsingTask TaskName="SyntheticEvidenceTask" TaskFactory="RoslynCodeTaskFactory"
                AssemblyFile="$(MSBuildToolsPath)/Microsoft.Build.Tasks.Core.dll">
                <ParameterGroup>
                  <Label ParameterType="System.String" Required="true" />
                  <Count ParameterType="System.Int32" Required="true" />
                  <Enabled ParameterType="System.Boolean" Required="true" />
                  <Effect ParameterType="System.String" Required="true" />
                  <Optional ParameterType="System.String" />
                  <Payload ParameterType="System.String" />
                  <Result ParameterType="System.String" Output="true" />
                  <Succeeds ParameterType="System.Boolean" />
                  <Abort ParameterType="System.Boolean" />
                </ParameterGroup>
                <Task><Code Type="Fragment" Language="cs"><![CDATA[
                  System.IO.File.WriteAllText(Effect, Label + ":" + Count + ":" + Enabled);
                  Result = Label + "-result";
                  if (Abort) System.Environment.Exit(23);
                  return Succeeds;
                ]]></Code></Task>
              </UsingTask>
              <Target Name="First">
                <SyntheticEvidenceTask Label="alpha" Count="7" Enabled="true" Effect="first.txt" Succeeds="true">
                  <Output TaskParameter="Result" PropertyName="FirstResult" />
                </SyntheticEvidenceTask>
              </Target>
              <Target Name="Build" DependsOnTargets="First">
                <SyntheticEvidenceTask Label="beta" Count="9" Enabled="false" Effect="second.txt" Succeeds="{{succeeds}}" Abort="{{abort}}" Payload="{{new string('x', payloadLength)}}">
                  <Output TaskParameter="Result" PropertyName="SecondResult" />
                </SyntheticEvidenceTask>
              </Target>
            </Project>
            """);
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        await Assert.That(result.Output).Contains(abort ? "CAPTURE_BUILD_FAILED" : "CAPTURE_TASK_HOST_UNSUPPORTED");
        await Assert.That(File.Exists(fixture.Record)).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(path1: fixture.Session, path2: "work/repo/first.txt")).ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo("alpha:7:True");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(path1: fixture.Session, path2: "work/repo/second.txt")).ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo("beta:9:False");
        string directory = Path.Combine(path1: fixture.Session, path2: "private/rejections");
        await Assert.That(Directory.Exists(directory)).IsTrue();
        var events = Directory.EnumerateFiles(path: directory, searchPattern: "*.json")
            .Select(path => JsonNode.Parse(File.ReadAllText(path))!).ToArray();
        var starts = events.Where(entry => entry["kind"]!.GetValue<string>() == "started"
            && entry["task"]!.GetValue<string>() == "SyntheticEvidenceTask").ToArray();
        var targets = Directory.EnumerateFiles(path: Path.Combine(path1: fixture.Session, path2: "private/events"), searchPattern: "*.json")
            .Select(path => JsonNode.Parse(File.ReadAllText(path))!)
            .Where(entry => entry["operation"]!.GetValue<string>() == "target-event")
            .Select(entry => entry["value"]!).ToArray();
        await Assert.That(starts.Length).IsEqualTo(2);
        await Assert.That(starts.Select(entry => entry["id"]!.GetValue<string>()).Distinct().Count()).IsEqualTo(2);
        await Assert.That(starts.Select(entry => entry["target"]!.GetValue<string>())).IsEquivalentTo(["First", "Build"]);
        foreach (var start in starts)
        {
            string id = start["id"]!.GetValue<string>();
            string targetId = $"{start["graph"]!.GetValue<string>()}/{start["node"]!.GetValue<int>()}/{start["projectContext"]!.GetValue<int>()}/{start["targetContext"]!.GetValue<int>()}";
            var target = targets.First(entry => entry["id"]!.GetValue<string>() == targetId);
            await Assert.That(start["project"]!.GetValue<string>()).IsEqualTo(target["project"]!.GetValue<string>());
            await Assert.That(start["recipe"]!.GetValue<string>()).IsEqualTo("repo/main.proj");
            await Assert.That(start["selection"]!.GetValue<string>()).IsEqualTo("unavailable");
            await Assert.That(start["outcome"]!.GetValue<string>()).IsEqualTo("unavailable");
            var correlated = events.Where(entry => entry["id"]!.GetValue<string>() == id).ToArray();
            await Assert.That(correlated.Any(entry => entry["kind"]!.GetValue<string>() == "rejected")).IsTrue();
            var finished = correlated.SingleOrDefault(entry => entry["kind"]!.GetValue<string>() == "finished");
            if (abort && start["target"]!.GetValue<string>() == "Build")
                await Assert.That(finished is null).IsTrue();
            else
            {
                await Assert.That(finished is not null).IsTrue();
                await Assert.That(finished!["succeeded"]!.GetValue<bool>()).IsEqualTo(
                    start["target"]!.GetValue<string>() == "First" || succeeds);
                await Assert.That(finished["unobservedParameters"]!.GetValue<string>()).IsEqualTo("unavailable");
            }
            var parameters = correlated.Where(entry => entry["kind"]!.GetValue<string>() == "parameter").ToArray();
            await Assert.That(parameters.Any(entry => entry["name"]!.GetValue<string>() == "Label")).IsTrue();
            await Assert.That(parameters.Any(entry => entry["name"]!.GetValue<string>() == "Optional")).IsFalse();
            if (start["target"]!.GetValue<string>() == "Build" && payloadLength > 0)
            {
                var payload = parameters.Single(entry => entry["name"]!.GetValue<string>() == "Payload")["items"]![0]!;
                await Assert.That(payload["type"]!.GetValue<string>()).IsEqualTo("System.String");
                await Assert.That(payload["availability"]!.GetValue<string>()).IsEqualTo(payloadLength > 16384 ? "size-limit" : "observed");
                if (payloadLength > 16384)
                    await Assert.That(payload["value"] is null).IsTrue();
                else
                    await Assert.That(payload["value"]!.GetValue<string>().Length).IsEqualTo(16384);
            }
            var declarations = correlated.Single(entry => entry["kind"]!.GetValue<string>() == "declarations")["candidates"]!.AsArray();
            await Assert.That(declarations.Count).IsEqualTo(2);
            await Assert.That(declarations.Any(candidate => candidate!["condition"]!.GetValue<string>() == "inactive")).IsTrue();
            await Assert.That(declarations.Any(candidate => candidate!["factory"]?.GetValue<string>() == "RoslynCodeTaskFactory")).IsTrue();
        }
    }

    [Test]
    public async Task RejectedFactoryDistinguishesDeclarationBindingsWithoutExposingReferencesOrSource()
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "first.dll", text: "first synthetic assembly");
        fixture.Write(relative: "second.dll", text: "second synthetic assembly");
        const string parameters = """<ParameterGroup><Label ParameterType="System.String" /></ParameterGroup>""";
        const string body = """
            <Task><Code Type="Fragment" Language="cs"><![CDATA[
              System.IO.File.WriteAllText("effect.txt", "synthetic-body-one");
            ]]></Code></Task>
            """;
        static string Declaration(string name, string binding, string initialization, string group) => $$"""
            <UsingTask TaskName="{{name}}.SyntheticBindingTask" TaskFactory="RoslynCodeTaskFactory"
              {{binding}} Condition="'false' == 'true'">{{group}}{{initialization}}</UsingTask>
            """;
        fixture.Write(relative: "main.proj", text: $$"""
            <Project>
              <UsingTask TaskName="SyntheticBindingTask" TaskFactory="RoslynCodeTaskFactory"
                AssemblyFile="$(MSBuildToolsPath)/Microsoft.Build.Tasks.Core.dll">{{parameters}}{{body}}</UsingTask>
            """ + Declaration(name: "First", binding: """AssemblyFile="first.dll" """, initialization: body, @group: parameters)
                + Declaration(name: "Second", binding: """AssemblyFile="second.dll" """, initialization: body, @group: parameters)
                + Declaration(name: "Body", binding: """AssemblyFile="first.dll" """,
                    initialization: body.Replace(oldValue: "synthetic-body-one", newValue: "synthetic-body-two", StringComparison.Ordinal), @group: parameters)
                + Declaration(name: "Parameters", binding: """AssemblyFile="first.dll" """, initialization: body,
                    @group: """<ParameterGroup><Label ParameterType="System.Int32" /></ParameterGroup>""")
                + Declaration(name: "Name", binding: """AssemblyName="Synthetic.Private.Assembly, Version=1.0.0.0" """, initialization: body, @group: parameters)
                + """
                  <UsingTask TaskName="ExactFactory.SyntheticBindingTask"
                    TaskFactory="Microsoft.Build.Tasks.RoslynCodeTaskFactory"
                    AssemblyFile="$(MSBuildToolsPath)/Microsoft.Build.Tasks.Core.dll"
                    Condition="'false' == 'true'" />
                  """
                + Declaration(name: "Missing", binding: """AssemblyFile="/synthetic-private/missing.dll" """, initialization: body, @group: parameters)
                + Declaration(name: "Absent", binding: """AssemblyFile="first.dll" """, initialization: "", @group: "")
                + Declaration(name: "Large", binding: """AssemblyFile="first.dll" """,
                    initialization: "<Task>" + new string('x', 16385) + "</Task>", @group: parameters)
                + Declaration(name: "ManyParameters", binding: """AssemblyFile="first.dll" """, initialization: body,
                    @group: "<ParameterGroup>" + string.Concat(Enumerable.Range(start: 0, count: 129)
                        .Select(index => $"<P{index} ParameterType=\"System.String\" />")) + "</ParameterGroup>") + """
              <Target Name="Build"><SyntheticBindingTask Label="synthetic" /></Target>
            </Project>
            """);
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        await Assert.That(result.Output).Contains("CAPTURE_TASK_HOST_UNSUPPORTED");
        await Assert.That(File.Exists(fixture.Record)).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(path1: fixture.Session, path2: "work/repo/effect.txt")).ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo("synthetic-body-one");
        var records = Directory.EnumerateFiles(path: Path.Combine(path1: fixture.Session, path2: "private/rejections"), searchPattern: "*.json")
            .Select(path => JsonNode.Parse(File.ReadAllText(path))!).ToArray();
        var declarations = records.Single(record => record["kind"]!.GetValue<string>() == "declarations");
        await Assert.That(declarations["completeness"]!.GetValue<string>()).IsEqualTo("completed");
        await Assert.That(declarations["selection"]!.GetValue<string>()).IsEqualTo("unavailable");
        var candidates = declarations["candidates"]!.AsArray();
        await Assert.That(candidates.Count).IsEqualTo(11);
        foreach (var candidate in candidates)
        {
            await Assert.That(candidate!["selection"]!.GetValue<string>()).IsEqualTo("unavailable");
            await Assert.That(candidate["declarationMetadata"] is JsonObject)
                .IsTrue().Because("Rejected declarations must retain assembly, initialization and parameter identities.");
        }
        JsonNode Metadata(string name) => candidates.Single(candidate =>
            candidate!["task"]!.GetValue<string>() == name + ".SyntheticBindingTask")!["declarationMetadata"]!;
        var first = Metadata("First");
        await Assert.That(first["assemblyKind"]!.GetValue<string>()).IsEqualTo("AssemblyFile");
        await Assert.That(first["assembly"]!["availability"]!.GetValue<string>()).IsEqualTo("observed");
        await Assert.That(first["assembly"]!["path"]!.GetValue<string>()).IsEqualTo("repo/first.dll");
        await Assert.That(first["assembly"]!["sha256"]!.GetValue<string>())
            .IsNotEqualTo(Metadata("Second")["assembly"]!["sha256"]!.GetValue<string>());
        await Assert.That(first["factoryTypeDefinition"] is JsonObject).IsTrue()
            .Because("Assembly bytes alone do not establish the declared factory type definition.");
        await Assert.That(first["factoryTypeDefinition"]!["availability"]!.GetValue<string>()).IsEqualTo("unavailable");
        await Assert.That(Metadata("ExactFactory")["factoryTypeDefinition"]!["availability"]!.GetValue<string>()).IsEqualTo("observed");
        await Assert.That(first["parameterDeclarations"] is JsonObject).IsTrue()
            .Because("A parameter-group hash does not identify its declared parameter types.");
        await Assert.That(first["parameterDeclarations"]!["availability"]!.GetValue<string>()).IsEqualTo("observed");
        var declared = first["parameterDeclarations"]!["parameters"]!.AsArray().Single()!;
        await Assert.That(declared["name"]!.GetValue<string>()).IsEqualTo("Label");
        await Assert.That(declared["type"]!.GetValue<string>()).IsEqualTo("System.String");
        await Assert.That(declared["required"]!.GetValue<bool>()).IsFalse();
        await Assert.That(declared["output"]!.GetValue<bool>()).IsFalse();
        await Assert.That(Metadata("Parameters")["parameterDeclarations"]!["parameters"]![0]!["type"]!.GetValue<string>())
            .IsEqualTo("System.Int32");
        await Assert.That(Metadata("Absent")["parameterDeclarations"]!["availability"]!.GetValue<string>()).IsEqualTo("absent");
        await Assert.That(Metadata("ManyParameters")["parameterDeclarations"]!["availability"]!.GetValue<string>()).IsEqualTo("count-limit");
        await Assert.That(Metadata("ManyParameters")["parameterDeclarations"]!["parameters"]!.AsArray()).IsEmpty();
        await Assert.That(first["initialization"]!["availability"]!.GetValue<string>()).IsEqualTo("observed");
        await Assert.That(first["initialization"]!["sha256"]!.GetValue<string>())
            .IsNotEqualTo(Metadata("Body")["initialization"]!["sha256"]!.GetValue<string>());
        await Assert.That(first["parameterGroup"]!["sha256"]!.GetValue<string>())
            .IsNotEqualTo(Metadata("Parameters")["parameterGroup"]!["sha256"]!.GetValue<string>());
        await Assert.That(first["initialization"]!["sha256"]!.GetValue<string>())
            .IsEqualTo(Metadata("Second")["initialization"]!["sha256"]!.GetValue<string>());
        await Assert.That(first["parameterGroup"]!["sha256"]!.GetValue<string>())
            .IsEqualTo(Metadata("Body")["parameterGroup"]!["sha256"]!.GetValue<string>());
        await Assert.That(Metadata("Name")["assemblyKind"]!.GetValue<string>()).IsEqualTo("AssemblyName");
        await Assert.That(Metadata("Name")["assemblyReference"]!["availability"]!.GetValue<string>()).IsEqualTo("observed");
        foreach (string name in new[] { "Name", "Missing" })
        {
            await Assert.That(Metadata(name)["assembly"]!["availability"]!.GetValue<string>()).IsEqualTo("unavailable");
            await Assert.That(Metadata(name)["assembly"]!["sha256"] is null).IsTrue();
        }
        await Assert.That(Metadata("Absent")["initialization"]!["availability"]!.GetValue<string>()).IsEqualTo("absent");
        await Assert.That(Metadata("Absent")["parameterGroup"]!["availability"]!.GetValue<string>()).IsEqualTo("absent");
        await Assert.That(Metadata("Large")["initialization"]!["availability"]!.GetValue<string>()).IsEqualTo("size-limit");
        await Assert.That(Metadata("Large")["initialization"]!["sha256"] is null).IsTrue();
        string safe = declarations.ToJsonString();
        foreach (string excluded in new[] { fixture.Root, fixture.Session, "/synthetic-private",
            "Synthetic.Private.Assembly", "synthetic-body-one", "synthetic-body-two", "ParameterType", "MSBuildToolsPath" })
            await Assert.That(safe.Contains(excluded, StringComparison.Ordinal)).IsFalse();
        var verification = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(verification.ExitCode).IsNotEqualTo(0);
    }

    [Test]
    [Arguments("completed")]
    [Arguments("truncated")]
    [Arguments("failed")]
    public async Task RejectedFactoryRetainsLaterDeclarationEvidence(string scenario)
    {
        using var fixture = new Fixture();
        string later = """
            <UsingTask TaskName="Later.SyntheticEnumerationTask" TaskFactory="LaterFactory"
              AssemblyFile="never-selected.dll" Runtime="DifferentRuntime" Architecture="x86" />
            """;
        string unavailable = """
            <UsingTask TaskName="Unavailable.SyntheticEnumerationTask" TaskFactory="UnavailableFactory"
              AssemblyFile="never-selected.dll" Condition="'@(MissingItems)' == ''" />
            """;
        fixture.Write(relative: "main.proj", text: """
            <Project>
              <UsingTask TaskName="SyntheticEnumerationTask" TaskFactory="RoslynCodeTaskFactory"
                AssemblyFile="$(MSBuildToolsPath)/Microsoft.Build.Tasks.Core.dll">
                <Task><Code Type="Fragment" Language="cs"><![CDATA[
                  System.IO.File.WriteAllText("effect.txt", "first-party factory executed");
                ]]></Code></Task>
              </UsingTask>
            """ + (scenario == "failed" ? unavailable : "")
                + string.Concat(Enumerable.Repeat(later, scenario == "truncated" ? 129 : 1)) + """
              <Target Name="Build"><SyntheticEnumerationTask /></Target>
            </Project>
            """);
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        await Assert.That(File.Exists(fixture.Record)).IsFalse();
        var records = Directory.EnumerateFiles(path: Path.Combine(path1: fixture.Session, path2: "private/rejections"), searchPattern: "*.json")
            .Select(path => JsonNode.Parse(File.ReadAllText(path))!).ToArray();
        var declarations = records.Single(record => record["kind"]!.GetValue<string>() == "declarations");
        await Assert.That(declarations["completeness"]!.GetValue<string>()).IsEqualTo(scenario);
        await Assert.That(declarations["selection"]!.GetValue<string>()).IsEqualTo("unavailable");
        var candidates = declarations["candidates"]!.AsArray();
        await Assert.That(candidates.Count).IsEqualTo(scenario == "truncated" ? 128 : scenario == "failed" ? 3 : 2);
        await Assert.That(candidates.Any(candidate => candidate!["task"]!.GetValue<string>() == "Later.SyntheticEnumerationTask"
            && candidate["factory"]!.GetValue<string>() == "LaterFactory"
            && candidate["runtime"]!.GetValue<string>() == "DifferentRuntime"
            && candidate["architecture"]!.GetValue<string>() == "x86")).IsTrue();
        if (scenario == "failed")
            await Assert.That(candidates.Any(candidate => candidate!["task"]!.GetValue<string>() == "Unavailable.SyntheticEnumerationTask"
                && candidate["condition"]!.GetValue<string>() == "unavailable")).IsTrue();
        else
        {
            await Assert.That(result.Output).Contains("CAPTURE_TASK_HOST_UNSUPPORTED");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(path1: fixture.Session, path2: "work/repo/effect.txt")).ConfigureAwait(continueOnCapturedContext: true))
                .IsEqualTo("first-party factory executed");
        }
    }

    [Test]
    public async Task RejectionCandidateLimitDoesNotBypassLaterHostValidation()
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "input.txt", text: "synthetic bounded candidate input");
        string inactive = """
            <UsingTask TaskName="Copy" AssemblyFile="inactive.dll" Condition="'false' == 'true'" />
            """;
        fixture.Write(relative: "main.proj", text: "<Project>" + string.Concat(Enumerable.Repeat(inactive, 128)) + """
            <UsingTask TaskName="Copy" AssemblyFile="$(MSBuildToolsPath)/Microsoft.Build.Tasks.Core.dll"
              TaskFactory="TaskHostFactory" Runtime="NET" Architecture="CurrentArchitecture" Override="true" />
            <Target Name="Build"><Copy SourceFiles="input.txt" DestinationFiles="out/result.txt" /></Target>
            </Project>
            """);
        var result = await fixture.Capture(project: "main.proj", target: "Build").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        await Assert.That(result.Output).Contains("CAPTURE_TASK_HOST_UNSUPPORTED");
        await Assert.That(File.Exists(fixture.Record)).IsFalse();
        var records = Directory.EnumerateFiles(path: Path.Combine(path1: fixture.Session, path2: "private/rejections"), searchPattern: "*.json")
            .Select(path => JsonNode.Parse(File.ReadAllText(path))!).ToArray();
        var declarations = records.Single(record => record["kind"]!.GetValue<string>() == "declarations");
        await Assert.That(declarations["candidates"]!.AsArray().Count).IsEqualTo(128);
        await Assert.That(declarations["completeness"]!.GetValue<string>()).IsEqualTo("truncated");
    }
}
