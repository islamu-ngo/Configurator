using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;

namespace Configurator.BuildCapture;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            if (args is ["--host", var hostSession, var hostProject, var hostTarget, ..])
            {
                var capturedHost = CaptureSession.Open(hostSession);
                string sdkDirectory = Path.Combine(path1: capturedHost.Frozen, path2: "sdk/sdk", path3: CaptureSession.SdkVersion);
                Environment.SetEnvironmentVariable(variable: "MSBUILD_EXE_PATH", value: Path.Combine(path1: sdkDirectory, path2: "MSBuild.dll"));
                Environment.SetEnvironmentVariable(variable: "MSBuildSDKsPath", value: Path.Combine(path1: sdkDirectory, path2: "Sdks"));
                Environment.SetEnvironmentVariable(variable: "MSBuildExtensionsPath", value: sdkDirectory);
                Environment.SetEnvironmentVariable(variable: "DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR", value: Path.Combine(path1: capturedHost.Frozen, path2: "sdk"));
                System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (context, name) =>
                {
                    string path = Path.Combine(path1: sdkDirectory, path2: name.Name + ".dll");
                    return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
                };
                return BuildCaptureHost.Run(sessionPath: hostSession, project: hostProject, target: hostTarget, args[4..]);
            }
            if (args is ["--schema-write" or "--schema-check", var root])
            {
                foreach ((string name, Type type) in new[]
                {
                    ("configurator-build-inputs", typeof(BuildInputs)),
                    ("configurator-check-execution", typeof(CheckExecution))
                })
                {
                    JsonNode schema = CaptureJson.Options.GetJsonSchemaAsNode(type);
                    Constrain(schema);
                    schema["$schema"] = "https://json-schema.org/draft/2020-12/schema";
                    schema["title"] = name;
                    string text = schema.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
                    string path = Path.Combine(path1: root, path2: "schemas", path3: name + ".schema.json");
                    if (args[0] == "--schema-write") File.WriteAllText(path: path, contents: text);
                    else CaptureSession.Require(File.ReadAllText(path) == text, "CAPTURE_SCHEMA_STALE");
                }
                // CAPTURE_* tokens are machine output, not localized console messages.
                Console.Out.WriteLine("CAPTURE_SCHEMAS_VALID");
                return 0;
            }
            if (args is ["--verify", var session, .. var verificationOptions]
                && (verificationOptions.Length == 0 || verificationOptions is ["--repository-names", _]))
            {
                CaptureSession.Open(session).Verify(verificationOptions.Length == 0 ? null : verificationOptions[1]);
                Console.Out.WriteLine("CAPTURE_VALID");
                return 0;
            }
            if (args is ["--capture", var rootPath, var project, var target, var destination, ..])
            {
                return CaptureSession.Capture(root: rootPath, project: project, target: target, destination: destination, args[5..]);
            }
            if (args is ["--run-check", var captured, var owner, var output, ..])
                return CaptureSession.Open(captured).RunCheck(owner: owner, output: output, args[4..]);
            if (args is ["--verify-check", var capturedSession, var execution, var report])
            {
                CaptureSession.Open(capturedSession).VerifyCheck(executionPath: execution, reportPath: report);
                Console.Out.WriteLine("CAPTURE_CHECK_VALID");
                return 0;
            }
            Console.Error.WriteLine("CAPTURE_ARGUMENTS_INVALID");
            return 64;
        }
        catch (CaptureException error)
        {
            Console.Error.WriteLine(error.Code);
            return 1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception
            or System.Reflection.ReflectionTypeLoadException or TypeLoadException or BadImageFormatException)
        {
            Console.Error.WriteLine("CAPTURE_INPUT_INVALID");
            return 1;
        }
    }

    private static void Constrain(JsonNode node)
    {
        if (node is JsonObject value)
        {
            if (value["type"] is JsonArray types && types.Any(type => type?.GetValue<string>() == "object"))
                value["type"] = "object";
            if (value["properties"] is JsonObject properties)
                foreach ((string name, JsonNode? property) in properties)
                {
                    if (property is not JsonObject field) continue;
                    if (name == "schemaVersion") field["const"] = "0.0.1";
                    if (name == "sdkVersion") field["const"] = CaptureSession.SdkVersion;
                    if (name == "workloadVersion") field["const"] = CaptureSession.WorkloadVersion;
                    if (name is "sha256" or "safeReportHash" or "testCaptureDigest" or "productSourceInputsDigest" or "buildRecipeDigest" or "receipt")
                        field["pattern"] = "^[0-9a-f]{64}$";
                    if (name is "length" or "passed" or "failed" or "skipped" or "commandExitCode") field["minimum"] = 0;
                    if (name == "scope") field["enum"] = new JsonArray("full-owner", "focused");
                    if (name == "outcome") field["enum"] = properties.ContainsKey("target") && properties.ContainsKey("reason")
                        ? new JsonArray("started", "succeeded", "failed", "skipped")
                        : new JsonArray("passed", "failed");
                    if (name == "repositoryNamespace")
                    {
                        field["type"] = "array";
                        field["maxItems"] = CaptureSession.MaximumRepositoryNames;
                        field["uniqueItems"] = true;
                        field["items"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["pattern"] = "^repo/",
                            ["minLength"] = 6,
                            ["maxLength"] = CaptureSession.MaximumRepositoryNameLength
                        };
                    }
                    if (name is "movedInputs" or "retiredInputs")
                    {
                        field["type"] = "array";
                        field["maxItems"] = CaptureSession.MaximumRepositoryNames;
                    }
                    if (name is "sourcePath" or "destinationPath" or "outputPath")
                        field["maxLength"] = CaptureSession.MaximumRepositoryNameLength;
                    if (name is "invocation" or "generatorInvocation" or "queryGraph")
                        field["maxLength"] = 512;
                    if (name == "queryGraph") field["pattern"] = "^[0-9a-f]{32}$";
                    if (name == "surface") field["enum"] = new JsonArray("cli", "terminal", "desktop");
                }
            foreach (var child in value.Select(pair => pair.Value).OfType<JsonNode>().ToArray()) Constrain(child);
        }
        else if (node is JsonArray array)
            foreach (var child in array.OfType<JsonNode>()) Constrain(child);
    }
}
