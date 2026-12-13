namespace Configurator.BuildCapture;

public sealed partial class CaptureSession
{
    private const string EvidenceSource = ".ci/scripts/prepare-test-evidence.cs";
    private const string EvidenceAssembly = "Configurator.TestEvidence";

    /// <summary>
    /// Build the check reporter for every owner. Only the two engineering fixtures need a private
    /// verifier profile. Compile its tools as observed child graphs without exposing new operations.
    /// </summary>
    private int PrepareTestTools(string project)
    {
        string outputRoot = Path.Combine(Work, Path.GetDirectoryName(project)!, _lastBuildOutputBase);
        var evidence = CompileTool(operation: "evidence", source: EvidenceSource, assembly: EvidenceAssembly);
        if (evidence.ExitCode != 0 || project is not ("tests/Configurator.Architecture.Tests/Configurator.Architecture.Tests.csproj"
            or "eng/release/tests/Configurator.ReleaseEngineering.Tests/Configurator.ReleaseEngineering.Tests.csproj"))
            return evidence.ExitCode;

        string[] tests = Directory.GetFiles(path: outputRoot, searchPattern: Path.ChangeExtension(path: Path.GetFileName(project), extension: ".dll"),
            SearchOption.AllDirectories);
        Require(tests.Length == 1, "CAPTURE_CHECK_EXECUTABLE_MISSING");
        string profile = Path.Combine(Path.GetDirectoryName(tests[0])!, "release-verifier");
        Require(LifecycleAbsent(profile), "CAPTURE_CHECK_OUTPUT_AMBIGUOUS");

        var provenance = CompileTool(operation: "provenance", source: "eng/configurator/VerifyPackageProvenance.cs",
            assembly: "Configurator.PackageProvenance");
        if (provenance.ExitCode != 0) return provenance.ExitCode;
        var support = CompileTool(operation: "support", source: "eng/configurator/ValidateSupportQualification.cs",
            assembly: "Configurator.SupportQualification");
        if (support.ExitCode != 0) return support.ExitCode;

        StageTool(role: "provenance", executable: provenance.Executable);
        StageTool(role: "support", executable: support.Executable);
        StageTool(role: "evidence", executable: evidence.Executable);
        StageTool(role: "capture", executable: Launcher);
        Stage(source: Tool, destination: "capture/" + TaskFile, kind: "tool");
        foreach (string name in new[] { "native-release-capabilities.json", "browser-release-capabilities.json" })
            Stage(source: Path.Combine(path1: Work, path2: "eng/configurator/generated", path3: name),
                destination: "admission/" + name, kind: "asset");
        Stage(source: Path.Combine(path1: Work, path2: "LICENSE"), destination: "licenses/Configurator.LICENSE", kind: "legal");
        return 0;

        void StageTool(string role, string executable)
        {
            foreach (string extension in new[] { ".dll", ".deps.json", ".runtimeconfig.json" })
            {
                string path = Path.ChangeExtension(path: executable, extension: extension);
                Stage(source: path, destination: role + "/" + Path.GetFileName(path), kind: "tool");
            }
        }

        void Stage(string source, string destination, string kind)
        {
            var input = Observer.Observe(path: source, kind: kind);
            string path = Path.Combine(path1: profile, path2: destination);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(sourceFileName: source, destFileName: path);
            var staged = Observer.Observe(path: path, kind: "generated");
            Require(input.Sha256 == staged.Sha256 && input.Length == staged.Length, "CAPTURE_CHECK_OUTPUT_AMBIGUOUS");
        }
    }
}
