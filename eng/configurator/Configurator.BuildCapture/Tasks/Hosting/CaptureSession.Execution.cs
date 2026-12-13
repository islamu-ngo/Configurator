using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Configurator.BuildCapture;

public sealed partial class CaptureSession
{
    private string _lastBuildOutputBase = "";

    internal int Build(string project, string target, IEnumerable<string>? properties = null, bool restore = true)
    {
        string intermediate = "obj/capture/" + Guid.NewGuid().ToString("N") + "/";
        _lastBuildOutputBase = "bin/capture/" + Guid.NewGuid().ToString("N") + "/";
        string overrides = Path.Combine(path1: Work, path2: "artifacts/capture-overrides.targets");
        string entry = Path.GetFullPath(path: project, basePath: Work);
        if (Path.GetExtension(entry) == ".proj")
        {
            string wrapper = Path.Combine(Path.GetDirectoryName(entry)!, ".capture-entry-" + Guid.NewGuid().ToString("N") + ".proj");
            File.WriteAllText(path: wrapper, contents: new XElement("Project",
                new XElement("Import", new XAttribute("Project", overrides)),
                new XElement("Import", new XAttribute("Project", entry))).ToString());
            entry = wrapper;
        }
        var arguments = new List<string>
        {
            "Configuration=Release", "UseSharedCompilation=false",
            "EmitCompilerGeneratedFiles=true",
            "PathMap=" + Work + "=repo",
            "BaseIntermediateOutputPath=" + intermediate,
            "BaseOutputPath=" + _lastBuildOutputBase,
            "CustomAfterMicrosoftCommonProps=" + Path.Combine(path1: Work, path2: "artifacts/capture-early.props"),
            "ConfiguratorCaptureSession=" + _session,
            "ConfiguratorCaptureTool=" + Tool,
            "ConfiguratorCaptureOverrides=" + overrides,
            "CustomBeforeMicrosoftCommonTargets=" + overrides,
            "RestorePackagesPath=" + Path.Combine(path1: _session, path2: "work/package")
        };
        if (Directory.Exists(Path.Combine(path1: Frozen, path2: "external-store")))
            arguments.Add("DefinitionStoreSourceRoot=" + Path.Combine(path1: _session, path2: "work/external-store"));
        if (properties is not null) arguments.AddRange(properties);
        if (restore && Path.GetExtension(project) == ".csproj")
        {
            int restored = Execute(Dotnet, new[] { Launcher, "--host", _session, entry, "Restore" }.Concat(arguments), workingDirectory: Work, operation: "build");
            if (restored != 0) return restored;
        }
        return Execute(Dotnet, new[] { Launcher, "--host", _session, entry, target }.Concat(arguments), workingDirectory: Work, operation: "build");
    }

    private void CreateTaskBindings()
    {
        string sdk = Path.Combine(path1: Frozen, path2: "sdk/sdk", path3: SdkVersion);
        string[] assemblies =
        [
            Tool,
            Path.Combine(path1: sdk, path2: "Microsoft.Build.dll"),
            Path.Combine(path1: sdk, path2: "Microsoft.Build.Tasks.Core.dll"),
            Path.Combine(path1: sdk, path2: "NuGet.Build.Tasks.dll"),
            Path.Combine(path1: sdk, path2: "Roslyn/Microsoft.Build.Tasks.CodeAnalysis.dll"),
            Path.Combine(path1: sdk, path2: "Sdks/Microsoft.NET.Sdk/tools/net10.0/Microsoft.NET.Build.Tasks.dll"),
            Path.Combine(path1: sdk, path2: "Sdks/Microsoft.NET.Sdk.StaticWebAssets/tasks/net10.0/Microsoft.NET.Sdk.StaticWebAssets.Tasks.dll"),
            Path.Combine(path1: sdk, path2: "Sdks/Microsoft.NET.Sdk.Razor/tasks/net10.0/Microsoft.NET.Sdk.Razor.Tasks.dll"),
            Path.Combine(path1: sdk, path2: "Sdks/Microsoft.NET.Sdk.BlazorWebAssembly/tools/net10.0/Microsoft.NET.Sdk.BlazorWebAssembly.Tasks.dll"),
            Path.Combine(path1: sdk, path2: "Sdks/Microsoft.SourceLink.Common/tools/net/Microsoft.SourceLink.Common.dll"),
            Path.Combine(path1: sdk, path2: "Sdks/Microsoft.Build.Tasks.Git/tools/net/Microsoft.Build.Tasks.Git.dll"),
            Path.Combine(path1: sdk, path2: "Sdks/Microsoft.SourceLink.GitHub/tools/net/Microsoft.SourceLink.GitHub.dll"),
            Path.Combine(path1: sdk, path2: "Sdks/Microsoft.SourceLink.GitLab/tools/net/Microsoft.SourceLink.GitLab.dll"),
            Path.Combine(path1: sdk, path2: "Sdks/Microsoft.SourceLink.Bitbucket.Git/tools/net/Microsoft.SourceLink.Bitbucket.Git.dll"),
            Path.Combine(path1: sdk, path2: "Sdks/Microsoft.SourceLink.AzureRepos.Git/tools/net/Microsoft.SourceLink.AzureRepos.Git.dll")
        ];
        string testingTasks = Path.Combine(path1: Frozen,
            path2: "package/microsoft.testing.platform.msbuild/2.5.2/_MSBuildTasks/netstandard2.0/Microsoft.Testing.Platform.MSBuild.dll");
        if (File.Exists(testingTasks)) assemblies = [.. assemblies, testingTasks];
        foreach (string path in new[]
        {
            Path.Combine(path1: Frozen, path2: "package/avalonia/12.1.3/tools/netstandard2.0/Avalonia.Build.Tasks.dll"),
            Path.Combine(path1: Frozen, path2: "package/microsoft.net.illink.tasks/10.0.10/tools/net/ILLink.Tasks.dll"),
            Path.Combine(path1: Frozen, path2: "sdk/packs/Microsoft.NET.Runtime.MonoAOTCompiler.Task/10.0.15/tasks/net10.0/MonoAOTCompiler.dll"),
            Path.Combine(path1: Frozen, path2: "sdk/packs/Microsoft.NET.Runtime.WebAssembly.Sdk/10.0.15/tasks/WasmBuildTasks.dll")
        })
            if (File.Exists(path)) assemblies = [.. assemblies, path];
        var directories = assemblies.Select(Path.GetDirectoryName).OfType<string>().Prepend(sdk).ToArray();
        System.Reflection.Assembly? Resolve(System.Runtime.Loader.AssemblyLoadContext context, System.Reflection.AssemblyName name)
        {
            string? path = directories.Select(directory => Path.Combine(path1: directory, path2: name.Name + ".dll")).FirstOrDefault(File.Exists);
            if (path is null) return null;
            Observer.Observe(path: path, kind: "tool");
            return context.LoadFromAssemblyPath(path);
        }
        System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += Resolve;
        try
        {
            var framework = System.Reflection.Assembly.LoadFrom(Path.Combine(path1: sdk, path2: "Microsoft.Build.Framework.dll"));
            Type taskInterface = framework.GetType("Microsoft.Build.Framework.ITask")!;
            var root = PinnedJsonProfile.OverrideProject(Tool);
            var boundaries = PinnedJsonProfile.Readers.Select(reader => reader.Name).ToHashSet(StringComparer.Ordinal);
            var contracts = PinnedJsonProfile.Readers.Select(reader => reader.Contract(Tool)).ToList();
            foreach (string path in assemblies)
            {
                Observer.Observe(path: path, kind: "tool");
                var assembly = System.Reflection.Assembly.LoadFrom(path);
                var taskTypes = path.EndsWith("/MonoTargetsTasks.dll", StringComparison.Ordinal)
                    || path.EndsWith("/WasmBuildTasks.dll", StringComparison.Ordinal)
                    ? assembly.GetTypes() : assembly.GetExportedTypes();
                if (path == Tool)
                    taskTypes = [.. taskTypes, assembly.GetType(CaptureGraphTaskFactory.TaskName, throwOnError: true)!];
                foreach (Type type in taskTypes.Where(type => !type.IsAbstract
                    && taskInterface.IsAssignableFrom(type)))
                {
                    contracts.Add(new(type.Name, type.FullName!, path,
                        type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                            .Where(property => property.Name is not ("BuildEngine" or "HostObject")
                                && (property.SetMethod?.IsPublic == true
                                    || property.GetMethod?.IsPublic == true
                                        && property.GetCustomAttributesData().Any(attribute => attribute.AttributeType.FullName == "Microsoft.Build.Framework.OutputAttribute"))
                                && property.PropertyType.FullName != "Microsoft.Build.Framework.TaskEnvironment")
                            .Select(property => new TaskParameterContract(property.Name, property.PropertyType.FullName!,
                                property.GetCustomAttributesData().Any(attribute => attribute.AttributeType.FullName == "Microsoft.Build.Framework.OutputAttribute")))
                            .OrderBy(property => property.Name, StringComparer.Ordinal).ToArray()));
                    if (!BuildCaptureLogger.KnownTasks.Contains(type.Name)) continue;
                    if (type.Name == "MapSourceRoots")
                    {
                        Require(type.FullName == "Microsoft.CodeAnalysis.BuildTasks.MapSourceRoots"
                            && path == Path.Combine(path1: sdk, path2: "Roslyn/Microsoft.Build.Tasks.CodeAnalysis.dll"),
                            "CAPTURE_MAP_IDENTITY_UNSUPPORTED");
                        var shape = type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance
                            | System.Reflection.BindingFlags.DeclaredOnly);
                        Require(shape.Length == 3 && shape.All(property => property.Name switch
                        {
                            "SourceRoots" => property.PropertyType.FullName == "Microsoft.Build.Framework.ITaskItem[]"
                                && property.GetCustomAttributesData().Any(attribute => attribute.AttributeType.FullName == "Microsoft.Build.Framework.RequiredAttribute"),
                            "Deterministic" => property.PropertyType == typeof(bool),
                            "MappedSourceRoots" => property.PropertyType.FullName == "Microsoft.Build.Framework.ITaskItem[]"
                                && property.GetCustomAttributesData().Any(attribute => attribute.AttributeType.FullName == "Microsoft.Build.Framework.OutputAttribute"),
                            _ => false
                        }), "CAPTURE_MAP_SHAPE_UNSUPPORTED");
                        continue;
                    }
                    // MSBuild and CallTarget route graphs; their native engine integration
                    // remains intact. Their child projects are independently instrumented.
                    if (type.Name is "MSBuild" or "CallTarget" or "BuildCaptureTask") continue;
                    boundaries.Add(type.Name);
                    // Keep the SDK's native task binding. The calibrated host
                    // freezes declared inputs inline and reconciles every
                    // invocation; replacing task instances breaks tasks that
                    // depend on native engine binding services.
                }
            }
            string enginePath = Path.Combine(path1: sdk, path2: "Microsoft.Build.dll");
            Observer.Observe(path: enginePath, kind: "tool");
            var engine = System.Reflection.Assembly.LoadFrom(enginePath);
            var intrinsic = engine.GetTypes().Single(type => type.Name == "MSBuild" && taskInterface.IsAssignableFrom(type));
            var skipTargets = intrinsic.GetProperty("SkipNonexistentTargets",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                ?? throw new CaptureException("CAPTURE_INTRINSIC_SHAPE_UNSUPPORTED");
            Require(skipTargets.PropertyType == typeof(bool) && skipTargets.SetMethod?.IsPublic == true,
                "CAPTURE_INTRINSIC_SHAPE_UNSUPPORTED");
            int msbuild = contracts.FindIndex(contract => contract.Name == "MSBuild");
            Require(msbuild >= 0 && contracts[msbuild].Parameters.All(parameter => parameter.Name != skipTargets.Name),
                "CAPTURE_INTRINSIC_SHAPE_UNSUPPORTED");
            contracts[msbuild] = contracts[msbuild] with
            {
                Parameters = [.. contracts[msbuild].Parameters,
                    new(skipTargets.Name, skipTargets.PropertyType.FullName!, Output: false)]
            };
            string destination = Path.Combine(path1: Work, path2: "artifacts/capture-overrides.targets");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.WriteAllText(path: destination, contents: root.ToString());
            string toolsetRecipe = Path.Combine(path1: Work, path2: PinnedJsonProfile.ToolsetRecipe);
            Directory.CreateDirectory(Path.GetDirectoryName(toolsetRecipe)!);
            File.WriteAllText(path: toolsetRecipe, contents: PinnedJsonProfile.ToolsetOverrideProject(Tool).ToString());
            File.WriteAllText(path: Path.Combine(path1: Work, path2: "artifacts/capture-early.props"),
                contents: new XElement("Project", new XElement("PropertyGroup",
                    new XElement("DefaultItemExcludes", "$(DefaultItemExcludes);**/obj/**;**/bin/**"))).ToString());
            File.WriteAllBytes(Path.Combine(path1: _session, path2: "private/boundary-tasks.json"), Canonical(boundaries.Order(StringComparer.Ordinal).ToArray()));
            File.WriteAllBytes(Path.Combine(path1: _session, path2: "private/task-parameters.json"), Canonical(contracts));
        }
        finally { System.Runtime.Loader.AssemblyLoadContext.Default.Resolving -= Resolve; }
    }

    internal int Generator(string operation, string[] arguments)
    {
        (string source, string assembly) = operation switch
        {
            "ratchets" => ("eng/configurator/GenerateConfiguratorRatchets.cs", "Configurator.RatchetGenerator"),
            "store" => ("eng/configurator/BuildDefinitionStore.cs", "Configurator.DefinitionStoreBuilder"),
            "editor" or "profile-worker" or "browser-discovery" => ("eng/configurator/BuildBrowser.cs", "Configurator.BrowserBuilder"),
            "notices" => (".ci/scripts/write-dependency-notices.cs", "Configurator.DependencyNotices"),
            "evidence" => (EvidenceSource, EvidenceAssembly),
            _ => throw new CaptureException("CAPTURE_GENERATOR_UNSUPPORTED")
        };
        Require(operation != "editor" || arguments is ["editor", "--check", var editorRoot]
            && Path.GetFullPath(editorRoot) == Work, "CAPTURE_EDITOR_OPERATION_UNSUPPORTED");
        Require(operation != "profile-worker" || arguments is ["profile-worker", "--check", var profileRoot]
            && Path.GetFullPath(profileRoot) == Work, "CAPTURE_PROFILE_WORKER_OPERATION_UNSUPPORTED");
        Require(operation != "ratchets" || arguments is ["--check"], "CAPTURE_RATCHET_OPERATION_UNSUPPORTED");
        if (operation == "browser-discovery")
        {
            Require(arguments is ["discovery", _, _] && Path.GetFullPath(arguments[1]) == Work
                && Inside(path: Path.GetFullPath(arguments[2]), root: Work), "CAPTURE_DISCOVERY_ARGUMENTS_UNADMITTED");
            string manifestPath = Path.Combine(path1: Work, path2: BrowserDiscoveryManifest);
            Observer.Observe(path: manifestPath, kind: "asset");
            using var manifest = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
            foreach (string input in BrowserDiscoveryDocuments(manifest))
                Observer.Observe(path: Path.Combine(path1: Work, path2: input), kind: "asset");
            foreach (JsonElement skill in manifest.RootElement.GetProperty("skills").EnumerateArray())
                foreach (JsonElement file in skill.GetProperty("files").EnumerateArray())
                {
                    string path = $"skills/{skill.GetProperty("name").GetString()}/{file.GetString()}";
                    Require(Relative(path), "CAPTURE_DISCOVERY_INPUT_UNADMITTED");
                    Observer.Observe(path: Path.Combine(path1: Work, path2: path), kind: "asset");
                }
        }
        var (build, executable) = CompileTool(operation: operation, source: source, assembly: assembly);
        if (build != 0) return build;
        if (operation != "ratchets")
            return Execute(Dotnet, new[] { executable }.Concat(arguments), workingDirectory: Work, operation: "generator");
        string original = Path.Combine(path1: Work, path2: source);
        string invocation = Environment.GetEnvironmentVariable("CONFIGURATOR_CAPTURE_PARENT_INVOCATION")
            ?? throw new CaptureException("CAPTURE_GENERATOR_UNBOUND");
        string id = Guid.NewGuid().ToString("N");
        var receipt = new GeneratorReceipt
        {
            Id = id,
            Invocation = invocation,
            Recipe = Observer.Observe(path: original, kind: "recipe"),
            Executable = Observer.Observe(path: executable, kind: "generator")
        };
        WriteLifecycle(@group: "generators", id: id, receipt);
        int exit = Execute(Dotnet, new[] { executable }.Concat(arguments), workingDirectory: Work, operation: "generator", generatorId: id);
        WriteLifecycle(@group: "generators", id: id, receipt with { Succeeded = exit == 0 });
        return exit;
    }

    private (int ExitCode, string Executable) CompileTool(string operation, string source, string assembly)
    {
        string directory = Path.Combine(path1: Work, path2: "artifacts/capture-tools", path3: operation);
        Directory.CreateDirectory(directory);
        string original = Path.Combine(path1: Work, path2: source);
        Observer.Observe(path: original, kind: "recipe");
        var properties = new XElement("PropertyGroup",
            new XElement("OutputType", "Exe"), new XElement("TargetFramework", "net10.0"),
            new XElement("ImplicitUsings", "enable"), new XElement("Nullable", "enable"),
            new XElement("EnableDefaultCompileItems", "false"), new XElement("IsPackable", "false"));
        var items = new XElement("ItemGroup", new XElement("Compile", new XAttribute("Include", "Program.cs")));
        var body = new List<string>();
        // Materialize their native project explicitly so no hidden CLI build escapes logging.
        foreach (string line in File.ReadAllLines(original))
        {
            if (line.StartsWith("#:property ", StringComparison.Ordinal))
            {
                string setting = line["#:property ".Length..];
                int equals = setting.IndexOf('=', StringComparison.Ordinal);
                Require(equals > 0, "CAPTURE_GENERATOR_DIRECTIVE_INVALID");
                properties.Add(new XElement(setting[..equals], setting[(equals + 1)..]));
                body.Add("");
            }
            else if (line.StartsWith("#:project ", StringComparison.Ordinal))
            {
                string reference = Path.GetFullPath(line["#:project ".Length..], Path.GetDirectoryName(original)!);
                Require(Inside(path: reference, root: Work), "CAPTURE_GENERATOR_REFERENCE_UNADMITTED");
                if (reference == Path.Combine(path1: Work, path2: "eng/configurator/Configurator.BuildCapture/Tasks/Configurator.BuildCapture.Tasks.csproj"))
                    items.Add(new XElement("Reference", new XAttribute("Include", TaskAssemblyName),
                        new XElement("HintPath", Tool), new XElement("Private", "true")));
                else items.Add(new XElement("ProjectReference", new XAttribute("Include", reference)));
                body.Add("");
            }
            else if (source == "eng/configurator/BuildBrowser.cs" &&
                line is "#:include BrowserEditorAssets.cs" or "#:include BrowserProfileAssets.cs")
            {
                string included = Path.GetFullPath(line["#:include ".Length..], Path.GetDirectoryName(original)!);
                Observer.Observe(path: included, kind: "recipe");
                items.Add(new XElement("Compile", new XAttribute("Include", included)));
                body.Add("");
            }
            else
            {
                Require(!line.StartsWith("#:", StringComparison.Ordinal) && !line.StartsWith("#!", StringComparison.Ordinal),
                    "CAPTURE_GENERATOR_DIRECTIVE_UNSUPPORTED");
                body.Add(line);
            }
        }
        string project = Path.Combine(path1: directory, path2: assembly + ".csproj");
        File.WriteAllText(path: project, contents: new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"), properties, items).ToString());
        File.WriteAllLines(Path.Combine(path1: directory, path2: "Program.cs"), body);
        int build = Build(project: project, target: "Build");
        if (build != 0) return (build, "");
        string executable = Path.Combine(path1: directory, path2: _lastBuildOutputBase, path3: "Release/net10.0", path4: assembly + ".dll");
        Observer.Observe(path: executable, kind: "generator");
        return (0, executable);
    }

    internal int Execute(string executable, IEnumerable<string> arguments, string workingDirectory, string operation,
        string? generatorId = null, string? pipeDirectory = null)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        start.Environment.Clear();
        start.Environment["PATH"] = Path.GetDirectoryName(Dotnet) + Path.PathSeparator
            + (OperatingSystem.IsWindows()
                ? Path.Combine(path1: Environment.GetFolderPath(Environment.SpecialFolder.Windows), path2: "System32")
                : "/usr/bin:/bin");
        if (OperatingSystem.IsWindows())
            start.Environment["SystemRoot"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        start.Environment["LANG"] = "C.UTF-8";
        start.Environment["LC_ALL"] = "C.UTF-8";
        if (operation == "check")
            foreach (string name in new[]
            {
                "CONFIGURATOR_HOST_URL", "CONFIGURATOR_PACKAGE_ROOT",
                "DISPLAY", "WAYLAND_DISPLAY", "XDG_RUNTIME_DIR", "DBUS_SESSION_BUS_ADDRESS"
            })
                if (Environment.GetEnvironmentVariable(name) is { } value) start.Environment[name] = value;
        start.Environment["DOTNET_ROOT"] = Path.Combine(path1: Frozen, path2: "sdk");
        start.Environment["DOTNET_HOST_PATH"] = Dotnet;
        start.Environment["NUGET_PACKAGES"] = Path.Combine(path1: _session, path2: "work/package");
        start.Environment["DOTNET_CLI_HOME"] = Path.Combine(path1: _session, path2: "private/home");
        start.Environment["HOME"] = Path.Combine(path1: _session, path2: "private/home");
        start.Environment["USERPROFILE"] = Path.Combine(path1: _session, path2: "private/home");
        start.Environment["XDG_CONFIG_HOME"] = Path.Combine(path1: _session, path2: "private/home/.config");
        start.Environment["TMPDIR"] = Path.Combine(path1: _session, path2: "private/tmp");
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["TESTINGPLATFORM_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
        start.Environment["DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE"] = "true";
        start.Environment["MSBUILDLOGTASKINPUTS"] = "1";
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        start.Environment["DOTNET_PROCESSOR_COUNT"] = "2";
        if (pipeDirectory is not null)
        {
            Require(operation == "check", "CAPTURE_PIPE_SCOPE_INVALID");
            start.Environment["TESTINGPLATFORM_PIPE_DIRECTORY"] = pipeDirectory;
        }
        if (operation is "build" or "generator-build" or "generator")
            start.Environment["CONFIGURATOR_CAPTURE_SESSION"] = _session;
        if (generatorId is not null)
        {
            start.Environment["CONFIGURATOR_CAPTURE_GENERATOR_ID"] = generatorId;
            start.Environment["CONFIGURATOR_CAPTURE_GRAPH"] = CurrentGraph;
            start.Environment["CONFIGURATOR_CAPTURE_PARENT_INVOCATION"] =
                Environment.GetEnvironmentVariable("CONFIGURATOR_CAPTURE_PARENT_INVOCATION")
                    ?? throw new CaptureException("CAPTURE_GENERATOR_UNBOUND");
        }
        if (operation is "build" or "generator-build") Observer.ExpectGraph(start);
        // Host-specific MSBuild overrides must not route evaluation outside the admitted SDK.
        foreach (string name in new[] { "MSBuildSDKsPath", "MSBUILD_EXE_PATH", "MSBuildExtensionsPath", "MSBuildToolsPath" })
            start.Environment.Remove(name);
        using Process process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(1_200_000))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            throw new CaptureException("CAPTURE_PROCESS_TIMEOUT");
        }
        string log = Path.Combine(path1: _session, path2: "private", path3: operation + "-" + Guid.NewGuid().ToString("N") + ".log");
        string text = output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult();
        File.WriteAllText(path: log, contents: text);
        if (process.ExitCode != 0)
        {
            foreach (string code in Regex.Matches(input: text, pattern: @"\b(?:CAPTURE_[A-Za-z0-9_]+|MSB\d{4}|NETSDK\d{4}|CS\d{4}|CA\d{4}|NU\d{4}|TUnit[A-Za-z0-9]+)\b")
                .Select(match => match.Value).Distinct(StringComparer.Ordinal))
                Console.Error.WriteLine(code);
        }
        return process.ExitCode;
    }
    /// <summary>Attaches an admitted generator's native MSBuild query to its parent graph.</summary>
    public static void Instrument(ProcessStartInfo start)
    {
        string? root = Environment.GetEnvironmentVariable("CONFIGURATOR_CAPTURE_SESSION");
        if (root is null) return;
        ArgumentNullException.ThrowIfNull(start);
        Require(start.ArgumentList is ["msbuild", "eng/configurator/Configurator.Release.proj", "-nologo", "-verbosity:quiet",
            "-target:WriteConfiguratorReleaseContract", var surface, var output]
            && surface.StartsWith("-property:ConfiguratorSurface=", StringComparison.Ordinal)
            && surface["-property:ConfiguratorSurface=".Length..] is "cli" or "terminal" or "desktop"
            && output.StartsWith("-property:ConfiguratorContractOutput=", StringComparison.Ordinal),
            "CAPTURE_SUBPROCESS_UNADMITTED");
        var session = Open(root);
        string contractOutput = Path.GetFullPath(start.ArgumentList[6]["-property:ConfiguratorContractOutput=".Length..]);
        Require(Inside(path: contractOutput, root: Path.Combine(path1: root, path2: "private/tmp")), "CAPTURE_OUTPUT_ROOT_UNADMITTED");
        string surfaceProperty = start.ArgumentList[5]["-property:".Length..];
        start.ArgumentList.Clear();
        start.FileName = session.Dotnet;
        foreach (string argument in new[]
        {
            session.Launcher, "--host", root, Path.Combine(path1: session.Work, path2: "eng/configurator/Configurator.Release.proj"),
            "WriteConfiguratorReleaseContract", surfaceProperty, "ConfiguratorContractOutput=" + contractOutput,
            "UseSharedCompilation=false", "ConfiguratorCaptureSession=" + root, "ConfiguratorCaptureTool=" + session.Tool,
            "ConfiguratorCaptureOverrides=" + Path.Combine(path1: session.Work, path2: "artifacts/capture-overrides.targets"),
            "CustomAfterMicrosoftCommonProps=" + Path.Combine(path1: session.Work, path2: "artifacts/capture-early.props"),
            "CustomBeforeMicrosoftCommonTargets=" + Path.Combine(path1: session.Work, path2: "artifacts/capture-overrides.targets"),
            "BaseIntermediateOutputPath=obj/capture/" + Guid.NewGuid().ToString("N") + "/",
            "BaseOutputPath=bin/capture/" + Guid.NewGuid().ToString("N") + "/"
        }) start.ArgumentList.Add(argument);
        session.Observer.ExpectGraph(start);
        session.BeginContractQuery(start, surface: surfaceProperty["ConfiguratorSurface=".Length..], output: contractOutput);
    }

    /// <summary>Queries runtime-pack metadata through an instrumented native target rather than the CLI query shortcut.</summary>
    public static string? FrameworkInventory(string project, string runtime)
    {
        string? root = Environment.GetEnvironmentVariable("CONFIGURATOR_CAPTURE_SESSION");
        if (root is null) return null;
        var session = Open(root);
        string output = Path.Combine(path1: root, path2: "private/tmp/frameworks-" + Guid.NewGuid().ToString("N") + ".json");
        int exit = session.Build(project: project, target: "WriteConfiguratorCapturedFrameworks",
            ["RuntimeIdentifier=" + runtime, "SelfContained=true", "ConfiguratorFrameworkInventory=" + output], restore: false);
        Require(exit == 0, "CAPTURE_FRAMEWORK_QUERY_FAILED");
        session.Observer.Observe(path: output, kind: "generator");
        return File.ReadAllText(output);
    }
}
