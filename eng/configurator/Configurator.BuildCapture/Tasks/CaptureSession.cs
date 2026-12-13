using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using static Configurator.BuildCapture.CaptureArchive;

namespace Configurator.BuildCapture;

/// <summary>Reports a capture refusal using its diagnostic code without including input values in the message.</summary>
public sealed class CaptureException : Exception
{
    public CaptureException() : this("CAPTURE_INPUT_INVALID") { }

    public CaptureException(string code) : this(code, null) { }

    public CaptureException(string code, Exception? innerException)
        : base("Build capture failed.", innerException) => Code = code;

    public string Code { get; }
}

/// <summary>
/// Owns frozen admitted roots and the detached observations of actual consumers.
/// The known tools are trusted to declare their file semantics; this is not a filesystem sandbox.
/// </summary>
public sealed partial class CaptureSession
{
    internal const string SdkVersion = "10.0.404";
    internal const string WorkloadVersion = "10.0.404";
    internal const int MaximumRepositoryNames = 100_000;
    internal const int MaximumRepositoryNameLength = 4096;
    internal const int MaximumRepositoryNamesBytes = 16 * 1024 * 1024;
    internal static readonly System.Text.UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    internal static readonly string[] DefaultTaskRecipes = ["Microsoft.Common.tasks", "Microsoft.Common.overridetasks"];
    private static readonly string[] ExcludedDirectories =
        [".git", ".worktrees", ".agents", ".omo", ".claude", "dev", "artifacts", "bin", "obj", "node_modules", ".vs", "TestResults"];
    private static readonly string[] Owners =
        ["Core", "Presentation", "Catalog.Embedded", "Artifacts", "Cli", "Terminal", "Desktop", "Browser", "Architecture", "AgentWorkflow", "ReleaseEngineering"];
    private static readonly string[] RepositoryPrefixes =
        ["src/", "tests/", "eng/", ".ci/", "schemas/", "examples/", "store/", "skills/", "docs/internal/legal/"];
    private readonly string _session;
    private readonly SessionConfiguration _configuration;
    private readonly CaptureArchive _archive;
    private readonly CapturedGraphVerifier _verifier;
    internal CaptureObserver Observer { get; }

    private CaptureSession(string session, SessionConfiguration configuration)
    {
        _archive = new CaptureArchive(session);
        _session = _archive.Root;
        _configuration = configuration;
        Observer = new CaptureObserver(_archive);
        _verifier = new CapturedGraphVerifier(_archive, configuration);
    }

    internal string Work => _archive.Work;
    internal string Frozen => _archive.Frozen;
    internal string Dotnet => Path.Combine(path1: Frozen, path2: "sdk", path3: OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
    private const string TaskAssemblyName = "Configurator.BuildCapture.Tasks";
    internal const string TaskFile = TaskAssemblyName + ".dll";
    private string Launcher => Path.Combine(path1: _session, path2: "private/tool/Configurator.BuildCapture.dll");
    internal string Tool => _archive.Tool;

    internal BuildInputs Verify(string? repositoryNames = null) => _verifier.Verify(repositoryNames);

    internal static void Require(bool condition, string code)
    {
        if (!condition) throw new CaptureException(code);
    }

    internal static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static string FileHash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
    internal static byte[] Canonical<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, CaptureJson.Options);

    internal static CaptureSession Open(string path)
    {
        string full = Path.GetFullPath(path);
        Unlinked(full);
        Unlinked(Path.Combine(path1: full, path2: "private/session.json"));
        var configuration = JsonSerializer.Deserialize<SessionConfiguration>(
            File.ReadAllBytes(Path.Combine(path1: full, path2: "private/session.json")), CaptureJson.Options)
            ?? throw new CaptureException("CAPTURE_RECORD_INVALID");
        ValidateRepositoryNamespace(configuration.RepositoryNamespace);
        return new(full, configuration);
    }

    internal static int Capture(string root, string project, string target, string destination, string[] options)
    {
        root = Path.GetFullPath(root);
        destination = Path.GetFullPath(destination);
        Require(!Directory.Exists(destination) && !File.Exists(destination), "CAPTURE_SESSION_EXISTS");
        Require(!Inside(path: destination, root: root) && !Inside(path: root, root: destination), "CAPTURE_ROOT_OVERLAP");
        Require(Relative(project) && target.Length > 0 && target.All(character => char.IsAsciiLetterOrDigit(character) || character == '_'),
            "CAPTURE_ENTRY_INVALID");
        var properties = new List<string>();
        var additions = new HashSet<string>(StringComparer.Ordinal);
        string? store = null;
        string? fixtureAdmission = null;
        for (int i = 0; i < options.Length; i += 2)
        {
            Require(i + 1 < options.Length, "CAPTURE_ARGUMENTS_INVALID");
            if (options[i] == "--admit-new")
            {
                Require(Relative(options[i + 1]) && additions.Add(options[i + 1]), "CAPTURE_SOURCE_ADMISSION_INVALID");
            }
            else if (options[i] == "--fixture-admission")
            {
                Require(fixtureAdmission is null, "CAPTURE_SOURCE_ADMISSION_INVALID");
                fixtureAdmission = Path.GetFullPath(options[i + 1]);
            }
            else if (options[i] == "--store")
            {
                Require(store is null, "CAPTURE_ARGUMENTS_INVALID");
                store = Path.GetFullPath(options[i + 1]);
            }
            else
            {
                Require(options[i] == "--property", "CAPTURE_ARGUMENTS_INVALID");
                string value = options[i + 1];
                int equals = value.IndexOf('=', StringComparison.Ordinal);
                Require(equals > 0 && value[..equals] is "Configuration" or "RuntimeIdentifier" or "ConfiguratorRid"
                    or "ConfiguratorSurface" or "SelfContained" or "PublishSingleFile" or "PublishTrimmed"
                    or "RunAOTCompilation" or "UseAppHost" or "ConfiguratorCaptureCalibration", "CAPTURE_PROPERTY_UNSUPPORTED");
                Require(value[(equals + 1)..].All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '.'),
                    "CAPTURE_PROPERTY_INVALID");
                Require(properties.All(existing => !existing.StartsWith(value[..(equals + 1)], StringComparison.OrdinalIgnoreCase)),
                    "CAPTURE_PROPERTY_DUPLICATE");
                properties.Add(value);
            }
        }
        Require(fixtureAdmission is not null || !properties.Any(value => value.StartsWith("ConfiguratorCaptureCalibration=", StringComparison.Ordinal)),
            "CAPTURE_CALIBRATION_TEST_ONLY");
        string sdk = Path.GetDirectoryName(Environment.ProcessPath)!;
        Require(File.Exists(Path.Combine(path1: sdk, path2: "sdk", path3: SdkVersion, path4: "MSBuild.dll")), "CAPTURE_SDK_UNSUPPORTED");
        Directory.CreateDirectory(Path.Combine(path1: destination, path2: "private"));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(destination, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string frozen = Path.Combine(path1: destination, path2: "frozen");
        FreezeRepository(source: root, destination: Path.Combine(path1: frozen, path2: "repo"), additions, fixtureAdmission);
        string[] repositoryNamespace = SnapshotRepositoryNamespace(Path.Combine(path1: frozen, path2: "repo"));
        Require(File.Exists(Path.Combine(path1: frozen, path2: "repo", path3: project)), "CAPTURE_ENTRY_MISSING");
        bool hasPackages = Directory.EnumerateFiles(path: Path.Combine(path1: frozen, path2: "repo"), searchPattern: "packages.lock.json", SearchOption.AllDirectories).Any();
        var session = new CaptureSession(destination, new SessionConfiguration
        {
            Root = root,
            Project = project,
            Target = target,
            Sdk = sdk,
            Properties = properties.ToArray(),
            HasPackages = hasPackages,
            RepositoryNamespace = repositoryNamespace
        });
        File.WriteAllBytes(Path.Combine(path1: destination, path2: "private/session.json"), Canonical(session._configuration));
        Clone(source: Path.Combine(path1: frozen, path2: "repo"), destination: session.Work);
        string globalPath = Path.Combine(path1: session.Work, path2: "global.json");
        if (!File.Exists(globalPath))
            File.WriteAllBytes(globalPath, Canonical(new
            {
                sdk = new { version = SdkVersion, workloadVersion = WorkloadVersion, rollForward = "disable" }
            }));
        using (var global = JsonDocument.Parse(File.ReadAllBytes(globalPath)))
        {
            var selected = global.RootElement.GetProperty("sdk");
            Require(selected.GetProperty("version").GetString() == SdkVersion
                && selected.GetProperty("workloadVersion").GetString() == WorkloadVersion
                && selected.GetProperty("rollForward").GetString() == "disable", "CAPTURE_SDK_UNSUPPORTED");
        }
        // The SDK, workload packs and package cache are frozen before any evaluation or restore.
        // Reflinks are an optimization only; copy semantics remain independent file identities.
        Clone(source: sdk, destination: Path.Combine(path1: frozen, path2: "sdk"));
        session.FreezePackages();
        Clone(source: Path.Combine(path1: frozen, path2: "package"), destination: Path.Combine(path1: destination, path2: "work/package"));
        if (store is not null)
        {
            FreezeStore(source: store, destination: Path.Combine(path1: frozen, path2: "external-store"));
            Clone(source: Path.Combine(path1: frozen, path2: "external-store"), destination: Path.Combine(path1: destination, path2: "work/external-store"));
        }
        Directory.CreateDirectory(Path.Combine(path1: destination, path2: "private/tool"));
        foreach (string name in new[] { "Configurator.BuildCapture.dll", "Configurator.BuildCapture.deps.json",
            "Configurator.BuildCapture.runtimeconfig.json", TaskFile })
            File.Copy(sourceFileName: Path.Combine(path1: AppContext.BaseDirectory, path2: name), destFileName: Path.Combine(path1: destination, path2: "private/tool", path3: name));
        Directory.CreateDirectory(Path.Combine(path1: destination, path2: "private/events"));
        Directory.CreateDirectory(Path.Combine(path1: destination, path2: "private/tmp"));
        string framework = Path.Combine(path1: frozen, path2: "sdk/sdk", path3: SdkVersion, path4: "Microsoft.Build.Framework.dll");
        session.Observer.Observe(path: framework, kind: "tool");
        _ = System.Reflection.Assembly.LoadFrom(framework);
        session.CreateTaskBindings();
        foreach (string file in Directory.EnumerateFiles(Path.Combine(path1: destination, path2: "private/tool")))
            session.Observer.Observe(path: file, kind: "tool");
        session.Observer.Observe(path: Path.Combine(path1: session.Work, path2: project), kind: "recipe");
        session.Observer.Observe(path: Path.Combine(path1: frozen, path2: "sdk", path3: "dotnet"), kind: "tool");
        // Host/resolver inputs are part of the tool recipe. Installer bookkeeping
        // under metadata/workloads is writable SDK state, not a selected pack input.
        foreach (string directory in new[] { "host", "shared", "sdk-manifests", "sdk/" + SdkVersion + "/Roslyn/bincore" })
        {
            string path = Path.Combine(path1: frozen, path2: "sdk", path3: directory);
            if (Directory.Exists(path))
                foreach (string file in Directory.EnumerateFiles(path: path, searchPattern: "*", SearchOption.AllDirectories))
                    session.Observer.Observe(path: file, kind: "tool");
        }
        foreach (string name in new[] { "dotnet.deps.json", "dotnet.runtimeconfig.json", "MSBuild.deps.json", "MSBuild.runtimeconfig.json" })
            session.Observer.Observe(path: Path.Combine(path1: frozen, path2: "sdk/sdk", path3: SdkVersion, path4: name), kind: "tool");
        foreach (string name in DefaultTaskRecipes)
            session.Observer.Observe(path: Path.Combine(path1: frozen, path2: "sdk/sdk", path3: SdkVersion, path4: name), kind: "recipe");
        session.Observer.Observe(path: Path.Combine(path1: frozen, path2: "sdk/sdk", path3: SdkVersion, path4: "Roslyn/Microsoft.Build.Tasks.CodeAnalysis.dll"), kind: "tool");
        session.Observer.Observe(path: Path.Combine(path1: frozen, path2: "sdk/sdk", path3: SdkVersion, path4: "Roslyn/Microsoft.Managed.Core.targets"), kind: "recipe");
        if (File.Exists(Path.Combine(path1: session.Work, path2: "global.json"))) session.Observer.Observe(path: Path.Combine(path1: session.Work, path2: "global.json"), kind: "recipe");
        int exit = session.Build(project: project, target: target, properties);
        if (exit == 0 && target == "Build" && project.EndsWith(".Tests.csproj", StringComparison.Ordinal))
            exit = session.PrepareTestTools(project);
        if (exit != 0)
        {
            Console.Error.WriteLine("CAPTURE_BUILD_FAILED");
            return exit;
        }
        return session.Seal();
    }

    private int Seal()
    {
        var capture = _verifier.Assemble();
        foreach (var output in capture.Outputs)
        {
            string target = Path.Combine(path1: Frozen, path2: output.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (!File.Exists(target)) File.Copy(sourceFileName: _archive.Resolve(output.Path), destFileName: target);
            CheckFile(target, output);
        }
        byte[] bytes = Canonical(capture);
        File.WriteAllBytes(Path.Combine(path1: _session, path2: "capture.json"), bytes);
        File.WriteAllText(path: Path.Combine(path1: _session, path2: "capture.sha256"), contents: Hash(bytes));
        Console.Out.WriteLine("CAPTURE_SEALED");
        return 0;
    }

    private static string GraphId() => Environment.GetEnvironmentVariable("CONFIGURATOR_CAPTURE_GRAPH")
        ?? throw new CaptureException("CAPTURE_GRAPH_UNBOUND");
    internal static string CurrentGraph => GraphId();

    internal static bool Inside(string path, string root) =>
        path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    internal static bool Relative(string path) => !Path.IsPathRooted(path) && path.Length > 0
        && !path.Any(char.IsControl)
        && path.Split('/', '\\').All(part => part.Length > 0 && part is not ("." or ".."))
        && !path.Contains(':', StringComparison.Ordinal);

    internal static void Unlinked(string path)
    {
        for (string? current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
            Require((File.GetAttributes(current) & FileAttributes.ReparsePoint) == 0, "CAPTURE_UNSAFE_ALIAS");
    }

    private static void FreezeRepository(string source, string destination, HashSet<string> additions, string? fixtureAdmission)
    {
        Unlinked(source);
        string[] files;
        if (File.Exists(Path.Combine(path1: source, path2: "Configurator.slnx")))
        {
            Require(fixtureAdmission is null, "CAPTURE_SOURCE_ADMISSION_INVALID");
            HashSet<string> discoveryDocuments = new(StringComparer.Ordinal);
            string manifestPath = Path.Combine(path1: source, path2: BrowserDiscoveryManifest);
            if (File.Exists(manifestPath))
            {
                Unlinked(manifestPath);
                using var manifest = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
                discoveryDocuments.UnionWith(BrowserDiscoveryDocuments(manifest));
            }
            bool Admitted(string path) => RepositoryInput(path) || discoveryDocuments.Contains(path);
            string[] tracked = GitFiles(source, others: false)
                .Except(GitFiles(source, others: false, deleted: true), StringComparer.Ordinal).Where(Admitted).ToArray();
            string[] untracked = GitFiles(source, others: true).Where(Admitted).ToArray();
            Require(untracked.All(additions.Contains) && additions.All(path => untracked.Contains(path, StringComparer.Ordinal)
                || tracked.Contains(path, StringComparer.Ordinal)),
                "CAPTURE_UNTRACKED_SOURCE_UNADMITTED");
            files = tracked.Concat(untracked).ToArray();
        }
        else
        {
            // Standalone repros are explicitly declared synthetic input pools.
            // The supplied pool cannot omit an existing file: the live closure
            // is still discovered independently by the actual consuming graph.
            Require(fixtureAdmission is not null && additions.Count == 0, "CAPTURE_SOURCE_ADMISSION_MISSING");
            Unlinked(fixtureAdmission!);
            using var fixture = JsonDocument.Parse(File.ReadAllBytes(fixtureAdmission!));
            Require(fixture.RootElement.GetProperty("kind").GetString() == "synthetic-build", "CAPTURE_SOURCE_ADMISSION_INVALID");
            files = fixture.RootElement.GetProperty("files").EnumerateArray().Select(item => item.GetString()!).ToArray();
            Require(files.All(Relative) && files.Distinct(StringComparer.Ordinal).Count() == files.Length,
                "CAPTURE_SOURCE_ADMISSION_INVALID");
            string[] existing = EnumerateNames(source).Order(StringComparer.Ordinal).ToArray();
            Require(existing.SequenceEqual(files.Order(StringComparer.Ordinal)), "CAPTURE_SOURCE_ADMISSION_INCOMPLETE");
        }
        Directory.CreateDirectory(destination);
        foreach (string relative in files.Order(StringComparer.Ordinal))
        {
            Require(Relative(relative), "CAPTURE_SOURCE_ADMISSION_INVALID");
            Require(!relative.Split('/').Any(part => part is ".tmp" or "private" or ".private"
                || part.StartsWith(".env", StringComparison.Ordinal)), "CAPTURE_PRIVATE_SOURCE_UNADMITTED");
            if (relative.Split('/').Any(part => ExcludedDirectories.Contains(part, StringComparer.Ordinal))) continue;
            string path = Path.Combine(path1: source, path2: relative);
            Unlinked(path);
            string target = Path.Combine(path1: destination, path2: relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(sourceFileName: path, destFileName: target);
            Require(FileHash(path) == FileHash(target), "CAPTURE_FREEZE_CHANGED");
        }
    }

    private const string BrowserDiscoveryManifest = "eng/configurator/browser-discovery.json";

    private static IEnumerable<string> BrowserDiscoveryDocuments(JsonDocument manifest)
    {
        foreach (JsonElement item in manifest.RootElement.GetProperty("documents").EnumerateArray())
        {
            string path = item.GetProperty("path").GetString()!;
            Require(Relative(path) && path.StartsWith("docs/public/", StringComparison.Ordinal)
                && path.EndsWith(".md", StringComparison.Ordinal)
                && !path.Split('/').Any(part => part.StartsWith('.') || part is "private"),
                "CAPTURE_DISCOVERY_INPUT_UNADMITTED");
            yield return path;
        }
    }

    internal static bool RepositoryInput(string path) => !path.Split('/').Any(part => part is ".tmp" or "private" or ".private"
        || part.StartsWith(".env", StringComparison.Ordinal))
        && !path.Split('/').Any(part => ExcludedDirectories.Contains(part, StringComparer.Ordinal))
        && (path is "global.json" or "Directory.Build.props" or "Directory.Build.targets"
            or "Directory.Packages.props" or "NuGet.Config" or "Configurator.slnx" or ".editorconfig"
            or "LICENSE" or "THIRD-PARTY-NOTICES.md"
            || RepositoryPrefixes.Any(prefix => path.StartsWith(prefix, StringComparison.Ordinal)));

    private static string[] GitFiles(string root, bool others, bool deleted = false)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in new[] { "--no-pager", "ls-files", "-z", "--full-name" }) start.ArgumentList.Add(argument);
        if (others)
        {
            start.ArgumentList.Add("--others");
            start.ArgumentList.Add("--exclude-standard");
        }
        if (deleted) start.ArgumentList.Add("--deleted");
        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000))
        {
            process.Kill(entireProcessTree: true);
            throw new CaptureException("CAPTURE_SOURCE_ADMISSION_TIMEOUT");
        }
        _ = error.GetAwaiter().GetResult();
        Require(process.ExitCode == 0, "CAPTURE_SOURCE_ADMISSION_FAILED");
        return output.GetAwaiter().GetResult().Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static IEnumerable<string> EnumerateNames(string root)
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(root))
        {
            Unlinked(entry);
            if (!Directory.Exists(entry)) yield return Path.GetFileName(entry);
            else
                foreach (string child in EnumerateNames(entry)) yield return Path.GetFileName(entry) + "/" + child;
        }
    }

    internal static string[] SnapshotRepositoryNamespace(string root)
    {
        Unlinked(root);
        var names = EnumerateNames(root).Take(MaximumRepositoryNames + 1)
            .Select(name => "repo/" + name).Order(StringComparer.Ordinal).ToArray();
        ValidateRepositoryNamespace(names);
        return names;
    }

    internal static void ValidateRepositoryNamespace(string[]? names)
    {
        if (names is null) throw new CaptureException("CAPTURE_NAMESPACE_MISSING");
        Require(names.Length <= MaximumRepositoryNames, "CAPTURE_NAMESPACE_LIMIT");
        string? previous = null;
        foreach (string? name in names)
        {
            if (name is null || !name.StartsWith("repo/", StringComparison.Ordinal)
                || name.Length > MaximumRepositoryNameLength || name.Contains('\\', StringComparison.Ordinal)
                || !Relative(name["repo/".Length..]))
                throw new CaptureException("CAPTURE_NAMESPACE_INVALID");
            _ = StrictUtf8.GetByteCount(name);
            Require(previous is null || StringComparer.Ordinal.Compare(x: previous, y: name) < 0, "CAPTURE_NAMESPACE_INVALID");
            previous = name;
        }
    }

    private void FreezePackages()
    {
        string source = Environment.GetEnvironmentVariable("NUGET_PACKAGES")
            ?? Path.Combine(path1: Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path2: ".nuget/packages");
        string destination = Path.Combine(path1: Frozen, path2: "package");
        Directory.CreateDirectory(destination);
        var selected = new HashSet<string>(StringComparer.Ordinal);
        // These are lowercase global-package directory names, not comparison keys.
        TextInfo packagePathCase = CultureInfo.InvariantCulture.TextInfo;
        foreach (string path in Directory.EnumerateFiles(path: Path.Combine(path1: Frozen, path2: "repo"), searchPattern: "packages.lock.json", SearchOption.AllDirectories))
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            foreach (var framework in document.RootElement.GetProperty("dependencies").EnumerateObject())
                foreach (var package in framework.Value.EnumerateObject())
                    if (package.Value.TryGetProperty("resolved", out var version))
                        selected.Add(packagePathCase.ToLower(package.Name) + "/" + packagePathCase.ToLower(version.GetString()!));
        }
        // RID publish may consume runtime packages absent from framework-only locks.
        // Admit the locally available 10.0.10 packages selected by this development baseline.
        if (_configuration.HasPackages)
        {
            foreach (string directory in Directory.EnumerateDirectories(source))
            {
                string name = Path.GetFileName(directory);
                if (name.StartsWith("microsoft.netcore.app.runtime.", StringComparison.Ordinal)
                    || name.StartsWith("microsoft.netcore.app.host.", StringComparison.Ordinal)
                    || name.StartsWith("microsoft.aspnetcore.app.runtime.", StringComparison.Ordinal))
                    if (Directory.Exists(Path.Combine(path1: directory, path2: "10.0.10"))) selected.Add(name + "/10.0.10");
            }
        }
        foreach (string package in selected.Order(StringComparer.Ordinal))
        {
            Require(Relative(package), "CAPTURE_PACKAGE_ALIAS_INVALID");
            string directory = Path.Combine(path1: source, path2: package);
            Unlinked(directory);
            Clone(source: directory, destination: Path.Combine(path1: destination, path2: package));
        }
    }

    private static void FreezeStore(string source, string destination)
    {
        Unlinked(source);
        var files = new List<string>();
        string[] projects = Directory.EnumerateFileSystemEntries(source).Take(1026).ToArray();
        Require(projects.Length <= 1025, "CAPTURE_STORE_LAYOUT_INVALID");
        foreach (string project in projects)
        {
            Unlinked(project);
            if (Path.GetFileName(project) == "README.md" && File.Exists(project)) continue;
            Require(Directory.Exists(project), "CAPTURE_STORE_LAYOUT_INVALID");
            string projectName = Path.GetFileName(project);
            Require(projectName.Length is > 0 and <= 64
                && projectName.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '-'),
                "CAPTURE_STORE_LAYOUT_INVALID");
            string[] entries = Directory.EnumerateFileSystemEntries(project).Take(6).ToArray();
            Require(entries.Length <= 4 && entries.Count(path => Path.GetFileName(path)
                is "configurator.json" or "configurator.yaml" or "configurator.yml") == 1, "CAPTURE_STORE_LAYOUT_INVALID");
            foreach (string entry in entries)
            {
                Unlinked(entry);
                string name = Path.GetFileName(entry);
                if (name == "releases" && Directory.Exists(entry))
                {
                    string[] releases = Directory.EnumerateFileSystemEntries(entry).Take(65).ToArray();
                    Require(releases.Length <= 64, "CAPTURE_STORE_LAYOUT_INVALID");
                    foreach (string release in releases)
                    {
                        Unlinked(release);
                        Require(File.Exists(release) && Path.GetExtension(release) == ".json"
                            && long.TryParse(Path.GetFileNameWithoutExtension(release), out long revision) && revision > 0
                            && Path.GetFileName(release) == revision.ToString(CultureInfo.InvariantCulture) + ".json",
                            "CAPTURE_STORE_LAYOUT_INVALID");
                        files.Add(release);
                    }
                }
                else
                {
                    Require(File.Exists(entry) && name is "configurator.json" or "configurator.yaml" or "configurator.yml" or "curation.json",
                        "CAPTURE_STORE_LAYOUT_INVALID");
                    files.Add(entry);
                }
            }
        }
        Directory.CreateDirectory(destination);
        foreach (string file in files)
        {
            Require(new FileInfo(file).Length <= (Path.GetFileName(file) == "curation.json" ? 16 * 1024 : 4 * 1024 * 1024),
                "CAPTURE_STORE_LIMIT");
            string path = Path.Combine(path1: destination, path2: Path.GetRelativePath(relativeTo: source, path: file));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(sourceFileName: file, destFileName: path);
            Require(FileHash(file) == FileHash(path), "CAPTURE_FREEZE_CHANGED");
        }
    }

    private static void Clone(string source, string destination)
    {
        Require(Directory.Exists(source), "CAPTURE_ROOT_MISSING");
        Directory.CreateDirectory(destination);
        if (OperatingSystem.IsLinux())
        {
            var start = new ProcessStartInfo("/usr/bin/cp") { UseShellExecute = false };
            foreach (string argument in new[] { "--recursive", "--preserve=mode,timestamps", "--reflink=auto", source + "/.", destination })
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            process.WaitForExit();
            Require(process.ExitCode == 0, "CAPTURE_FREEZE_FAILED");
        }
        else
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(source))
            {
                Unlinked(entry);
                string target = Path.Combine(path1: destination, path2: Path.GetFileName(entry));
                if (Directory.Exists(entry)) Clone(source: entry, destination: target);
                else File.Copy(sourceFileName: entry, destFileName: target);
            }
        }
    }

    internal static bool LifecycleAbsent(string path) =>
        !File.Exists(path) && !Directory.Exists(path) && new FileInfo(path).LinkTarget is null;

    private void WriteLifecycle<T>(string group, string id, T value)
    {
        string path = _archive.LifecyclePath(@group: group, id: id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Canonical(value));
    }

    private ContractQueryReceipt QueryForOutput(string path)
    {
        string generatorId = Environment.GetEnvironmentVariable("CONFIGURATOR_CAPTURE_GENERATOR_ID")
            ?? throw new CaptureException("CAPTURE_QUERY_UNBOUND");
        string directory = Path.Combine(path1: _session, path2: "private/lifecycles/queries");
        Require(Directory.Exists(directory), "CAPTURE_QUERY_UNBOUND");
        var queries = Directory.EnumerateFiles(path: directory, searchPattern: "*.json").Take(MaximumRepositoryNames + 1)
            .Select(file => _archive.ReadLifecycle<ContractQueryReceipt>(@group: "queries", id: Path.GetFileNameWithoutExtension(file)))
            .Where(query => query.GeneratorId == generatorId && query.PhysicalOutput == Path.GetFullPath(path)).ToArray();
        Require(queries.Length == 1, "CAPTURE_QUERY_UNBOUND");
        return queries[0];
    }

    internal void BeginContractQuery(ProcessStartInfo start, string surface, string output)
    {
        string generatorId = Environment.GetEnvironmentVariable("CONFIGURATOR_CAPTURE_GENERATOR_ID")
            ?? throw new CaptureException("CAPTURE_GENERATOR_UNBOUND");
        var generator = _archive.ReadLifecycle<GeneratorReceipt>(@group: "generators", id: generatorId);
        Require(generator.Succeeded is null
            && generator.Invocation == Environment.GetEnvironmentVariable("CONFIGURATOR_CAPTURE_PARENT_INVOCATION")
            && generator.Recipe == _archive.OriginalRecipe("eng/configurator/GenerateConfiguratorRatchets.cs"),
            "CAPTURE_GENERATOR_UNBOUND");
        string name = Path.GetFileName(output);
        Require(name.StartsWith("configurator-contract-", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal)
            && Guid.TryParseExact(input: name["configurator-contract-".Length..^5], format: "N", out _),
            "CAPTURE_QUERY_OUTPUT_INVALID");
        string graph = start.Environment["CONFIGURATOR_CAPTURE_GRAPH"]!;
        string alias = Observer.Logical(output);
        Require(alias.StartsWith("generated/tmp/", StringComparison.Ordinal) && LifecycleAbsent(output),
            "CAPTURE_QUERY_OUTPUT_INVALID");
        WriteLifecycle(@group: "queries", id: graph, new ContractQueryReceipt
        {
            QueryGraph = graph,
            GeneratorId = generatorId,
            GeneratorInvocation = generator.Invocation,
            Surface = surface,
            OutputPath = alias,
            PhysicalOutput = output,
            Recipe = generator.Recipe,
            Succeeded = false,
            CaptureRoot = _session
        });
    }

    internal void ContractQueryOutcome(string project, string target, IReadOnlyDictionary<string, string?> properties, bool? succeeded)
    {
        string path = _archive.LifecyclePath(@group: "queries", id: CurrentGraph);
        if (!File.Exists(path)) return;
        var query = _archive.ReadLifecycle<ContractQueryReceipt>(@group: "queries", id: CurrentGraph);
        Require(project == Path.Combine(path1: Work, path2: "eng/configurator/Configurator.Release.proj")
            && target == "WriteConfiguratorReleaseContract"
            && properties.GetValueOrDefault("ConfiguratorSurface") == query.Surface
            && properties.GetValueOrDefault("ConfiguratorContractOutput") == query.PhysicalOutput,
            "CAPTURE_QUERY_INVALID");
        if (succeeded is not null)
            WriteLifecycle(@group: "queries", id: CurrentGraph, query with { Succeeded = succeeded.Value });
    }

    /// <summary>Checks and performs retirement only for the admitted successful ratchet query.</summary>
    public static void RetireContractOutput(string path)
    {
        string root = Environment.GetEnvironmentVariable("CONFIGURATOR_CAPTURE_SESSION")
            ?? throw new CaptureException("CAPTURE_QUERY_UNBOUND");
        var session = Open(root);
        path = Path.GetFullPath(path);
        var query = session.QueryForOutput(path);
        var generator = session._archive.ReadLifecycle<GeneratorReceipt>(@group: "generators", id: query.GeneratorId);
        Require(query.Succeeded && query.Source is not null && query.CaptureRoot == session._session
            && query.Recipe == session._archive.OriginalRecipe("eng/configurator/GenerateConfiguratorRatchets.cs")
            && query.GeneratorInvocation == generator.Invocation && query.Recipe == generator.Recipe
            && generator.Succeeded is null
            && query.GeneratorInvocation == Environment.GetEnvironmentVariable("CONFIGURATOR_CAPTURE_PARENT_INVOCATION")
            && query.OutputPath == session.Observer.Logical(path)
            && query.OutputPath.StartsWith("generated/tmp/", StringComparison.Ordinal)
            && query.Surface is "cli" or "terminal" or "desktop", "CAPTURE_RETIREMENT_INVALID");
        FileIdentity source = query.Source!;
        Require(source.Path == "generated/versions/" + source.Sha256 + "/" + query.OutputPath["generated/".Length..],
            "CAPTURE_RETIREMENT_INVALID");
        CheckFile(path, source);
        CheckFile(Path.Combine(path1: session.Frozen, path2: source.Path), source);
        string receiptPath = session._archive.LifecyclePath(@group: "retired", id: query.QueryGraph);
        Directory.CreateDirectory(Path.GetDirectoryName(receiptPath)!);
        using (new FileStream(receiptPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        File.Delete(path);
        Require(LifecycleAbsent(path), "CAPTURE_RETIREMENT_FAILED");
        var retirement = new CapturedRetirement
        {
            Id = query.QueryGraph,
            QueryGraph = query.QueryGraph,
            GeneratorInvocation = query.GeneratorInvocation,
            Surface = query.Surface,
            OutputPath = query.OutputPath,
            Source = source,
            Recipe = query.Recipe
        };
        session.WriteLifecycle(@group: "retired", id: query.QueryGraph, retirement);
        session.Observer.InvocationEvent(operation: "retired", id: retirement.Id, JsonSerializer.SerializeToElement(retirement, CaptureJson.Options));
    }

    /// <summary>Called by the admitted first-party generators immediately before using a file.</summary>
    public static void Consume(string path, string kind = "generator")
    {
        string? session = Environment.GetEnvironmentVariable("CONFIGURATOR_CAPTURE_SESSION");
        if (session is not null)
        {
            var capture = Open(session);
            var source = capture.Observer.Observe(path: path, kind: kind);
            if (Environment.GetEnvironmentVariable("CONFIGURATOR_CAPTURE_GENERATOR_ID") is not null
                && Path.GetFileName(path).StartsWith("configurator-contract-", StringComparison.Ordinal)
                && Inside(path: Path.GetFullPath(path), root: Path.Combine(path1: session, path2: "private/tmp")))
            {
                var query = capture.QueryForOutput(path);
                Require(query.Succeeded && query.Source is null, "CAPTURE_QUERY_CONSUMPTION_INVALID");
                capture.WriteLifecycle(@group: "queries", id: query.QueryGraph, query with { Source = source });
            }
        }
    }

    internal int RunCheck(string owner, string output, string[] options)
    {
        BuildInputs capture = Verify();
        Require(owner.StartsWith("Configurator.", StringComparison.Ordinal)
            && Owners.Contains(owner["Configurator.".Length..], StringComparer.Ordinal), "CAPTURE_CHECK_OWNER_INVALID");
        string suffix = "/" + owner + ".Tests.dll";
        var executables = capture.Outputs.Where(file => file.Path.EndsWith(suffix, StringComparison.Ordinal)
            && file.Path.Contains("/bin/", StringComparison.Ordinal) && !file.Path.Contains("/obj/", StringComparison.Ordinal)).ToArray();
        Require(executables.Length == 1, "CAPTURE_CHECK_EXECUTABLE_MISSING");
        string project = owner switch
        {
            "Configurator.AgentWorkflow" => "eng/agent-workflow/tests/" + owner + ".Tests/" + owner + ".Tests.csproj",
            "Configurator.ReleaseEngineering" => "eng/release/tests/" + owner + ".Tests/" + owner + ".Tests.csproj",
            _ => "tests/" + owner + ".Tests/" + owner + ".Tests.csproj"
        };
        Require(capture.Project == "repo/" + project && capture.Target == "Build", "CAPTURE_CHECK_PROFILE_MISMATCH");
        Require(options.Length == 0 || options is ["--filter", _], "CAPTURE_CHECK_ARGUMENTS_INVALID");
        string scope = options.Length == 0 ? "full-owner" : "focused";
        output = Path.GetFullPath(output);
        Require(!Directory.Exists(output), "CAPTURE_CHECK_OUTPUT_EXISTS");
        Directory.CreateDirectory(output);
        string raw = Path.Combine(path1: _session, path2: "private/check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(raw);
        string executionRoot = Path.Combine(path1: raw, path2: "repo");
        Clone(source: Path.Combine(path1: Frozen, path2: "repo"), destination: executionRoot);
        var staged = new Dictionary<string, FileIdentity>(StringComparer.Ordinal);
        foreach (var file in capture.Outputs.Where(file => file.Path.Contains("/bin/", StringComparison.Ordinal)
            && !file.Path.Contains("/obj/", StringComparison.Ordinal)))
        {
            string relative = ExecutionPath(file.Path);
            if (staged.TryGetValue(relative, out var previous))
                Require(previous.Sha256 == file.Sha256, "CAPTURE_CHECK_OUTPUT_AMBIGUOUS");
            else
            {
                string target = Path.Combine(path1: executionRoot, path2: relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(sourceFileName: Path.Combine(path1: Frozen, path2: file.Path), destFileName: target);
                CheckFile(target, file);
                staged.Add(relative, file);
            }
        }
        foreach (var file in capture.Inputs.Where(file => file.Path.StartsWith("capture-tool/", StringComparison.Ordinal)))
        {
            string relative = "eng/configurator/Configurator.BuildCapture/bin/Release/net10.0/" + Path.GetFileName(file.Path);
            string target = Path.Combine(path1: executionRoot, path2: relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(sourceFileName: _archive.Resolve(file.Path), destFileName: target);
            CheckFile(target, file);
            staged.Add(relative, file);
        }
        var executable = executables[0];
        string directory = executable.Path[..(executable.Path.LastIndexOf('/') + 1)];
        var dependencies = capture.Outputs.Where(file => file.Path.StartsWith(directory, StringComparison.Ordinal)
            && file.Path != executable.Path)
            .Concat(capture.Inputs.Where(file => file.Path.StartsWith("sdk/shared/", StringComparison.Ordinal)
                || file.Path.StartsWith("sdk/host/", StringComparison.Ordinal) || file.Path.StartsWith("capture-tool/", StringComparison.Ordinal)
                || file.Path == "sdk/dotnet"))
            .OrderBy(file => file.Path, StringComparer.Ordinal).ToArray();
        var arguments = new List<string> { Path.Combine(path1: executionRoot, path2: ExecutionPath(executable.Path)), "--minimum-expected-tests", "1",
            "--report-trx", "--report-trx-filename", "results.trx", "--results-directory", raw };
        arguments.AddRange(options.Length == 0 ? [] : new[] { "--treenode-filter", options[1] });
        string? pipeDirectory = null;
        if (!OperatingSystem.IsWindows())
        {
            pipeDirectory = Path.Combine(path1: "/tmp", path2: "configurator-pipe-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(pipeDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        int exit;
        try { exit = Execute(Dotnet, arguments, workingDirectory: executionRoot, operation: "check", pipeDirectory: pipeDirectory); }
        finally { if (pipeDirectory is not null) Directory.Delete(pipeDirectory, recursive: true); }
        string preparer = Path.Combine(path1: executionRoot, path2: "artifacts/capture-tools/evidence/bin/Release/net10.0/Configurator.TestEvidence.dll");
        Require(staged.ContainsKey("artifacts/capture-tools/evidence/bin/Release/net10.0/Configurator.TestEvidence.dll"),
            "CAPTURE_CHECK_PREPARER_MISSING");
        int prepared = Execute(Dotnet, [preparer,
            "--owner", owner, "--test-runner-rid", RuntimeInformation.RuntimeIdentifier,
            "--run", "captured", "--input", raw, "--output", output,
            "--exit-code", exit.ToString(CultureInfo.InvariantCulture), "--coverage", "none"], workingDirectory: executionRoot, operation: "safe-report");
        string report = Path.Combine(path1: output, path2: owner + "-" + RuntimeInformation.RuntimeIdentifier + "-captured.json");
        Require(File.Exists(report), "CAPTURE_CHECK_REPORT_MISSING");
        using var document = JsonDocument.Parse(File.ReadAllBytes(report));
        var tests = document.RootElement.GetProperty("Tests");
        long passed = tests.ValueKind == JsonValueKind.Null ? 0 : tests.GetProperty("Passed").GetInt64();
        long failed = tests.ValueKind == JsonValueKind.Null ? 0 : tests.GetProperty("Failed").GetInt64();
        long skipped = tests.ValueKind == JsonValueKind.Null ? 0 : tests.GetProperty("Skipped").GetInt64();
        foreach ((string relative, FileIdentity identity) in staged)
            CheckFile(Path.Combine(path1: executionRoot, path2: relative), identity);
        _ = Verify();
        var execution = new CheckExecution
        {
            SchemaVersion = "0.0.1",
            SafeReportHash = FileHash(report),
            Profile = owner + ".full-owner.v1",
            Owner = owner,
            Scope = scope,
            TestCaptureDigest = Hash(Canonical(capture)),
            Executable = executable,
            Dependencies = dependencies,
            CommandExitCode = exit,
            Passed = passed,
            Failed = failed,
            Skipped = skipped,
            Outcome = exit == 0 && prepared == 0 && passed > 0 && failed == 0 && skipped == 0 ? "passed" : "failed",
            RunnerRid = RuntimeInformation.RuntimeIdentifier
        };
        File.WriteAllBytes(Path.Combine(path1: output, path2: "execution.json"), Canonical(execution));
        string binding = Path.Combine(path1: _session, path2: "private/checks");
        Directory.CreateDirectory(binding);
        File.WriteAllBytes(Path.Combine(path1: binding, path2: Hash(Canonical(execution)) + ".json"), Canonical(execution));
        return execution.Outcome == "passed" ? 0 : exit == 0 ? 1 : exit;
    }

    internal void VerifyCheck(string executionPath, string reportPath)
    {
        var capture = Verify();
        byte[] bytes = File.ReadAllBytes(executionPath);
        var execution = JsonSerializer.Deserialize<CheckExecution>(bytes, CaptureJson.Options)
            ?? throw new CaptureException("CAPTURE_RECORD_INVALID");
        string binding = Path.Combine(path1: _session, path2: "private/checks", path3: Hash(bytes) + ".json");
        Require(File.Exists(binding) && File.ReadAllBytes(binding).AsSpan().SequenceEqual(bytes), "CAPTURE_CHECK_UNBOUND");
        Require(Canonical(execution).AsSpan().SequenceEqual(bytes) && execution.SchemaVersion == "0.0.1"
            && execution.TestCaptureDigest == Hash(Canonical(capture))
            && execution.SafeReportHash == FileHash(reportPath), "CAPTURE_CHECK_BINDING_INVALID");
        Require(execution.Scope == "full-owner" && execution.Profile == execution.Owner + ".full-owner.v1"
            && execution.Outcome == "passed" && execution.CommandExitCode == 0
            && execution.Passed > 0 && execution.Failed == 0 && execution.Skipped == 0, "CAPTURE_CHECK_INCOMPLETE");
        Require(capture.Outputs.Contains(execution.Executable), "CAPTURE_CHECK_EXECUTABLE_INVALID");
        string directory = execution.Executable.Path[..(execution.Executable.Path.LastIndexOf('/') + 1)];
        var dependencies = capture.Outputs.Where(file => file.Path.StartsWith(directory, StringComparison.Ordinal)
            && file.Path != execution.Executable.Path)
            .Concat(capture.Inputs.Where(file => file.Path.StartsWith("sdk/shared/", StringComparison.Ordinal)
                || file.Path.StartsWith("sdk/host/", StringComparison.Ordinal) || file.Path.StartsWith("capture-tool/", StringComparison.Ordinal)
                || file.Path == "sdk/dotnet"))
            .OrderBy(file => file.Path, StringComparer.Ordinal).ToArray();
        Require(Canonical(dependencies).AsSpan().SequenceEqual(Canonical(execution.Dependencies)), "CAPTURE_CHECK_DEPENDENCIES_INVALID");
        using var report = JsonDocument.Parse(File.ReadAllBytes(reportPath));
        var record = report.RootElement;
        var tests = record.GetProperty("Tests");
        Require(record.GetProperty("Owner").GetString() == execution.Owner
            && record.GetProperty("TestRunnerRid").GetString() == execution.RunnerRid
            && record.GetProperty("CommandExitCode").GetInt32() == execution.CommandExitCode
            && record.GetProperty("EvidenceStatus").GetString() == "validated"
            && record.GetProperty("TestStatus").GetString() == "passed"
            && tests.GetProperty("Passed").GetInt64() == execution.Passed
            && tests.GetProperty("Failed").GetInt64() == 0 && tests.GetProperty("Skipped").GetInt64() == 0,
            "CAPTURE_CHECK_REPORT_INVALID");
    }

    private static string ExecutionPath(string logical)
    {
        Require(logical.StartsWith("generated/repo/", StringComparison.Ordinal), "CAPTURE_CHECK_OUTPUT_INVALID");
        string relative = logical["generated/repo/".Length..];
        int marker = relative.IndexOf("/bin/capture/", StringComparison.Ordinal);
        if (marker < 0) return relative;
        int end = relative.IndexOf('/', marker + "/bin/capture/".Length);
        Require(end >= 0, "CAPTURE_CHECK_OUTPUT_INVALID");
        return relative[..marker] + "/bin" + relative[end..];
    }
}
