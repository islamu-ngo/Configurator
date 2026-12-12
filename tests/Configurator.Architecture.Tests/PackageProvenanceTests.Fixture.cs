using System.Text.Json;
using System.Text.Json.Nodes;

namespace Configurator.Architecture.Tests;

internal sealed partial class PackageProvenanceTests
{
    private sealed class Fixture : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        private static readonly JsonSerializerOptions ReportJson = new() { WriteIndented = true };
        internal string Root { get; } = Path.Combine(path1: Path.GetTempPath(), path2: "provenance-" + Guid.NewGuid().ToString("N"));
        internal string Package => Path.Combine(path1: Root, path2: "payload");
        internal string Session => Path.Combine(path1: Root, path2: "capture");
        internal string Evidence { get; set; }
        internal string Manifest { get; set; }
        private string Checks => Path.Combine(path1: Root, path2: "checks.json");
        private string Required = "none";
        private readonly string Source;
        private readonly string Build;
        private string Payload;
        internal string Rid { get; set; } = "linux-x64";

        internal Fixture()
        {
            Evidence = Path.Combine(path1: Root, path2: "evidence");
            Manifest = Path.Combine(path1: Root, path2: "provenance.json");
            Directory.CreateDirectory(Package);
            Directory.CreateDirectory(Evidence);
            File.WriteAllText(path: Path.Combine(path1: Package, path2: "app.txt"), contents: "payload");
            Payload = HashJson(new[] { new { path = "app.txt", length = 7L, sha256 = HashText("payload") } });
            Directory.CreateDirectory(Path.Combine(path1: Session, path2: "private/events"));
            foreach (string tree in new[] { "frozen/repo", "work/repo" })
            {
                Directory.CreateDirectory(Path.Combine(path1: Session, path2: tree));
                File.WriteAllText(path: Path.Combine(path1: Session, path2: tree, path3: "source.cs"), contents: "source");
                File.WriteAllText(path: Path.Combine(path1: Session, path2: tree, path3: "build.props"), contents: "recipe");
            }
            foreach (string tree in new[] { "frozen/generated/repo", "work/repo" })
            {
                Directory.CreateDirectory(Path.Combine(path1: Session, path2: tree, path3: "artifacts/payload/linux-x64"));
                File.WriteAllText(path: Path.Combine(path1: Session, path2: tree, path3: "artifacts/payload/linux-x64/app.txt"), contents: "payload");
            }
            // Synthetic sealed observations exercise the consumer contract. They do not
            // certify BuildCapture's actual task-boundary consumption or real qualification.
            var inputs = new[]
            {
                new { path = "repo/build.props", length = 6L, sha256 = HashText("recipe"), kind = "recipe" },
                new { path = "repo/source.cs", length = 6L, sha256 = HashText("source"), kind = "compiler" }
            };
            Source = HashJson(inputs.Where(item => item.kind != "recipe").ToArray());
            var settings = new[] { new { project = "repo/synthetic.proj", name = "RuntimeIdentifier", value = "linux-x64" } };
            string[] repositoryNamespace = ["repo/build.props", "repo/source.cs"];
            Build = HashJson(new
            {
                sdkVersion = "10.0.404",
                workloadVersion = "10.0.404",
                inputs = inputs.Where(item => item.kind == "recipe").ToArray(),
                settings,
                invocations = Array.Empty<object>(),
                targets = Array.Empty<object>(),
                movedInputs = Array.Empty<object>(),
                retiredInputs = Array.Empty<object>()
            });
            var capture = new
            {
                schemaVersion = "0.0.1",
                sdkVersion = "10.0.404",
                workloadVersion = "10.0.404",
                project = "repo/synthetic.proj",
                target = "Build",
                inputs,
                settings,
                outputs = new[] { new { path = "generated/repo/artifacts/payload/linux-x64/app.txt", length = 7L,
                    sha256 = HashText("payload"), kind = "output" } },
                productSourceProjection = inputs,
                productSourceInputsDigest = Source,
                buildRecipeDigest = Build,
                invocations = Array.Empty<object>(),
                targets = Array.Empty<object>(),
                repositoryNamespace,
                movedInputs = Array.Empty<object>(),
                retiredInputs = Array.Empty<object>()
            };
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(capture, Json);
            File.WriteAllBytes(Path.Combine(path1: Session, path2: "capture.json"), bytes);
            File.WriteAllText(path: Path.Combine(path1: Session, path2: "capture.sha256"), contents: ReleaseTestPaths.Hash(bytes));
            File.WriteAllText(path: Path.Combine(path1: Session, path2: "private/session.json"), contents: JsonSerializer.Serialize(new
            {
                root = Path.Combine(path1: Root, path2: "unused"),
                project = "synthetic.proj",
                target = "Build",
                sdk = "unused",
                properties = Array.Empty<string>(),
                hasPackages = false,
                repositoryNamespace
            }, Json));
            foreach (var input in inputs)
                File.WriteAllText(path: Path.Combine(path1: Session, path2: "private/events", path3: input.kind + ".json"),
                    contents: JsonSerializer.Serialize(new
                    {
                        operation = "input",
                        input.path,
                        input.kind,
                        hash = input.sha256,
                        input.length,
                        project = (string?)null,
                        name = (string?)null,
                        value = (object?)null
                    }, Json));
            File.WriteAllText(path: Path.Combine(path1: Session, path2: "private/events/setting.json"), contents: JsonSerializer.Serialize(new
            {
                operation = "setting",
                path = "",
                kind = "property",
                hash = (string?)null,
                length = 0,
                project = "repo/synthetic.proj",
                name = "RuntimeIdentifier",
                value = "linux-x64"
            }, Json));
            foreach (string operation in new[] { "expected", "started", "finished" })
                File.WriteAllText(path: Path.Combine(path1: Session, path2: "private/events", path3: operation + ".json"),
                    contents: JsonSerializer.Serialize(new
                    {
                        operation,
                        path = "repo/synthetic.proj",
                        kind = "graph",
                        hash = (string?)null,
                        length = 0,
                        project = (string?)null,
                        name = (string?)null,
                        value = (object?)null
                    }, Json));
            File.WriteAllText(path: Checks, contents: "[]");
            File.WriteAllText(path: Path.Combine(path1: Evidence, path2: "receipt.json"), contents: JsonSerializer.Serialize(new
            {
                format = "configurator-support-qualification-0.0.1",
                productSourceInputsDigest = Source,
                buildRecipeDigest = Build,
                payloadDigest = Payload,
                commit = new string('1', 40),
                dirtyInputsDigest = (string?)null,
                toolVersion = "0.0.1",
                records = new[] { new { client = "cli", packageRid = "linux-x64", testRunnerRid = (string?)null,
                    hostOs = (string?)null, hostDigest = (string?)null, capability = "prepare", locale = "en",
                    scenario = "prepare-output", recordedAt = "2026-11-04T12:00:00Z", status = "unexecuted",
                    exitCode = (int?)null, passedCount = 0, failedCount = 0, artifactCreated = false } }
            }, Json));
        }

        internal void WrongReceiptPayload()
        {
            string path = Path.Combine(path1: Evidence, path2: "receipt.json");
            var receipt = JsonNode.Parse(File.ReadAllText(path))!;
            receipt["payloadDigest"] = new string('0', 64);
            File.WriteAllText(path: path, contents: receipt.ToJsonString());
        }

        internal void RehashPackage()
        {
            File.WriteAllText(path: Path.Combine(path1: Package, path2: "app.txt"), contents: "replacement");
            Payload = HashJson(new[] { new { path = "app.txt", length = 11L, sha256 = HashText("replacement") } });
            string path = Path.Combine(path1: Evidence, path2: "receipt.json");
            var receipt = JsonNode.Parse(File.ReadAllText(path))!;
            receipt["payloadDigest"] = Payload;
            File.WriteAllText(path: path, contents: receipt.ToJsonString());
        }

        internal void RequireMissingCheck() => Required = "Configurator.Core";

        internal void RetainFailedEvidence()
        {
            BindSyntheticCheck();
            Required = "none";
            File.WriteAllText(path: Checks, contents: "[]");
            File.Delete(Path.Combine(path1: Evidence, path2: "execution.json"));
            string path = Path.Combine(path1: Evidence, path2: "receipt.json");
            var receipt = JsonNode.Parse(File.ReadAllText(path))!;
            var row = receipt["records"]![0]!;
            row["status"] = "failed";
            row["testRunnerRid"] = "linux-x64";
            row["hostOs"] = "linux";
            row["hostDigest"] = HashText("synthetic host");
            row["exitCode"] = 1;
            row["failedCount"] = 1;
            File.WriteAllText(path: path, contents: receipt.ToJsonString(Json));
            path = Path.Combine(path1: Evidence, path2: "report.json");
            var report = JsonNode.Parse(File.ReadAllText(path))!;
            report["CommandExitCode"] = 1;
            report["TestStatus"] = "failed";
            report["Tests"]!["Passed"] = 0;
            report["Tests"]!["Failed"] = 1;
            report["Tests"]!["Cases"]![0]!["Outcome"] = "Failed";
            File.WriteAllText(path: path, contents: report.ToJsonString(ReportJson));
        }

        private string TestSession => Path.Combine(path1: Root, path2: "test-capture");
        private string TestBinary => "tests/Configurator.Architecture.Tests/bin/Release/net10.0/Configurator.Architecture.Tests.dll";

        internal void BindSyntheticCheck()
        {
            Required = "Configurator.Architecture";
            foreach (string file in Directory.GetFiles(path: Session, searchPattern: "*", SearchOption.AllDirectories))
            {
                string destination = Path.Combine(path1: TestSession, path2: Path.GetRelativePath(relativeTo: Session, path: file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(sourceFileName: file, destFileName: destination);
            }
            string project = "tests/Configurator.Architecture.Tests/Configurator.Architecture.Tests.csproj";
            var configuration = JsonNode.Parse(File.ReadAllText(Path.Combine(path1: TestSession, path2: "private/session.json")))!;
            configuration["project"] = project;
            File.WriteAllText(path: Path.Combine(path1: TestSession, path2: "private/session.json"), contents: configuration.ToJsonString(Json));
            var capture = JsonNode.Parse(File.ReadAllText(Path.Combine(path1: TestSession, path2: "capture.json")))!;
            capture["project"] = "repo/" + project;
            foreach (string tree in new[] { "work/repo", "frozen/generated/repo" })
            {
                string binary = Path.Combine(path1: TestSession, path2: tree, path3: TestBinary);
                Directory.CreateDirectory(Path.GetDirectoryName(binary)!);
                File.WriteAllText(path: binary, contents: "synthetic binary");
            }
            var executable = new
            {
                path = "generated/repo/" + TestBinary,
                length = 16L,
                sha256 = HashText("synthetic binary"),
                kind = "output"
            };
            capture["outputs"]!.AsArray().Add(JsonSerializer.SerializeToNode(executable, Json));
            byte[] captureBytes = System.Text.Encoding.UTF8.GetBytes(capture.ToJsonString(Json));
            File.WriteAllBytes(Path.Combine(path1: TestSession, path2: "capture.json"), captureBytes);
            File.WriteAllText(path: Path.Combine(path1: TestSession, path2: "capture.sha256"), contents: ReleaseTestPaths.Hash(captureBytes));
            File.WriteAllText(path: Checks, contents: JsonSerializer.Serialize(new[] { new { owner = Required, session = TestSession,
                execution = "execution.json", report = "report.json" } }, Json));
            // Synthetic native ledger fixtures test only P11C's consumer. The public
            // record and private binding are not presented as actual test execution.
            var report = new
            {
                SchemaVersion = 1,
                Owner = Required,
                TestRunnerRid = "linux-x64",
                PackageRid = (string?)null,
                Run = "synthetic",
                CommandExitCode = 0,
                EvidenceStatus = "validated",
                TestStatus = "passed",
                Tests = new
                {
                    Assembly = Required + ".Tests",
                    Passed = 1L,
                    Failed = 0L,
                    Skipped = 0L,
                    DurationMilliseconds = 1d,
                    Cases = new[] { new { IdentitySha256 = HashText("case"),
                        Outcome = "Passed", DurationMilliseconds = 1d } }
                },
                CoverageStatus = "unmeasured",
                Coverage = (object?)null,
                Diagnostics = Array.Empty<string>()
            };
            File.WriteAllBytes(Path.Combine(path1: Evidence, path2: "report.json"),
                JsonSerializer.SerializeToUtf8Bytes(report, ReportJson));
            File.WriteAllText(path: Path.Combine(path1: Evidence, path2: "execution.json"), contents: JsonSerializer.Serialize(new
            {
                schemaVersion = "0.0.1",
                safeReportHash = ReleaseTestPaths.Hash(File.ReadAllBytes(Path.Combine(path1: Evidence, path2: "report.json"))),
                profile = Required + ".full-owner.v1",
                owner = Required,
                scope = "full-owner",
                testCaptureDigest = ReleaseTestPaths.Hash(captureBytes),
                executable,
                dependencies = Array.Empty<object>(),
                commandExitCode = 0,
                passed = 1,
                failed = 0,
                skipped = 0,
                outcome = "passed",
                runnerRid = "linux-x64"
            }, Json));
            BindExecution();
        }

        private void BindExecution()
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(path1: Evidence, path2: "execution.json"));
            string bindings = Path.Combine(path1: TestSession, path2: "private/checks");
            Directory.CreateDirectory(bindings);
            File.WriteAllBytes(Path.Combine(path1: bindings, path2: ReleaseTestPaths.Hash(bytes) + ".json"), bytes);
        }

        internal void AlterCheck(string attack)
        {
            if (attack == "binary")
                File.WriteAllText(path: Path.Combine(path1: TestSession, path2: "frozen/generated/repo", path3: TestBinary), contents: "altered binary");
            if (attack == "scope")
            {
                string path = Path.Combine(path1: Evidence, path2: "execution.json");
                var execution = JsonNode.Parse(File.ReadAllText(path))!;
                execution["scope"] = "focused";
                File.WriteAllText(path: path, contents: execution.ToJsonString(Json));
                BindExecution();
            }
            if (attack == "report")
            {
                string path = Path.Combine(path1: Evidence, path2: "report.json");
                var report = JsonNode.Parse(File.ReadAllText(path))!;
                report["Tests"]!["Passed"] = 2;
                File.WriteAllText(path: path, contents: report.ToJsonString());
            }
            if (attack == "projection")
            {
                foreach (string tree in new[] { "frozen/repo", "work/repo" })
                    File.WriteAllText(path: Path.Combine(path1: TestSession, path2: tree, path3: "source.cs"), contents: "changed");
                string eventPath = Path.Combine(path1: TestSession, path2: "private/events/compiler.json");
                var observation = JsonNode.Parse(File.ReadAllText(eventPath))!;
                observation["hash"] = HashText("changed");
                observation["length"] = 7;
                File.WriteAllText(path: eventPath, contents: observation.ToJsonString(Json));
                string path = Path.Combine(path1: TestSession, path2: "capture.json");
                var capture = JsonNode.Parse(File.ReadAllText(path))!;
                foreach (string array in new[] { "inputs", "productSourceProjection" })
                {
                    var input = capture[array]!.AsArray().Single(item => item!["path"]!.GetValue<string>() == "repo/source.cs")!;
                    input["sha256"] = HashText("changed");
                    input["length"] = 7;
                }
                var sourceInputs = new JsonArray(capture["inputs"]!.AsArray()
                    .Where(item => item!["kind"]!.GetValue<string>() != "recipe").Select(item => item!.DeepClone()).ToArray());
                capture["productSourceInputsDigest"] = HashText(sourceInputs.ToJsonString(Json));
                byte[] bytes = System.Text.Encoding.UTF8.GetBytes(capture.ToJsonString(Json));
                File.WriteAllBytes(path, bytes);
                File.WriteAllText(path: Path.Combine(path1: TestSession, path2: "capture.sha256"), contents: ReleaseTestPaths.Hash(bytes));
                string executionPath = Path.Combine(path1: Evidence, path2: "execution.json");
                var execution = JsonNode.Parse(File.ReadAllText(executionPath))!;
                execution["testCaptureDigest"] = ReleaseTestPaths.Hash(bytes);
                File.WriteAllText(path: executionPath, contents: execution.ToJsonString(Json));
                BindExecution();
            }
        }

        internal Task<(int ExitCode, string Output)> Run(bool write, string? expected = null)
        {
            // Independent specification: evidence records use the sorted, typed index;
            // each record's hash covers its exact bytes, not a self aggregate.
            var index = Directory.GetFiles(Evidence).OrderBy(Path.GetFileName, StringComparer.Ordinal).Select(path => new
            {
                path = Path.GetFileName(path),
                length = new FileInfo(path).Length,
                sha256 = ReleaseTestPaths.Hash(File.ReadAllBytes(path)),
                kind = Path.GetFileName(path) == "receipt.json" ? "support" : Path.GetFileName(path) == "execution.json" ? "execution" : "report"
            }).ToArray();
            var args = new List<string> { Path.Combine(path1: ReleaseTestPaths.Root,
                path2: "artifacts/release-verifier/provenance/Configurator.PackageProvenance.dll"),
                write ? "--write" : "--verify", "--package", Package, "--manifest", Manifest, "--capture", Session,
                "--source", Source, "--build", Build, "--payload", Payload, "--evidence", Evidence,
                "--payload-prefix", "generated/repo/artifacts/payload/linux-x64/",
                "--evidence-digest", HashJson(index), "--checks", Checks, "--required-checks", Required,
                "--client", "cli", "--package-rid", Rid };
            if (!write) args.AddRange(["--expected-digest", expected!]);
            return ReleaseTestPaths.Run("dotnet", args.ToArray());
        }

        private static string HashText(string text) => ReleaseTestPaths.Hash(System.Text.Encoding.UTF8.GetBytes(text));
        private static string HashJson<T>(T value) => ReleaseTestPaths.Hash(JsonSerializer.SerializeToUtf8Bytes(value, Json));
        public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true); }
    }
}
