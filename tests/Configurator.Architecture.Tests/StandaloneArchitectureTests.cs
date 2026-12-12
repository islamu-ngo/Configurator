using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Configurator.Artifacts;
using Configurator.Cli;
using Configurator.Core;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Presentation;
using RuntimeArchitecture = System.Runtime.InteropServices.Architecture;

namespace Configurator.Architecture.Tests;

internal sealed class StandaloneArchitectureTests
{
    [Test]
    [Arguments("Core")]
    [Arguments("Artifacts")]
    [Arguments("Presentation")]
    [Arguments("Cli")]
    [Arguments("Terminal")]
    [Arguments("Desktop")]
    [Arguments("Browser")]
    [Arguments("Browser.Workspace")]
    [Arguments("Browser.Host")]
    public async Task EvaluatedSourceAndProjectInputsRemainInsideConfigurator(string owner)
    {
        var result = await ReleaseTestPaths.Run("dotnet", "msbuild",
            $"{ReleaseTestPaths.ProductDirectory(owner)}/Configurator.{owner}.csproj", "-nologo",
            "-verbosity:quiet", "-getItem:Compile,ProjectReference,EmbeddedResource,PackageReference").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        using JsonDocument evaluation = JsonDocument.Parse(result.Output);
        string rootPrefix = Path.TrimEndingDirectorySeparator(ReleaseTestPaths.Root) + Path.DirectorySeparatorChar;
        JsonElement items = evaluation.RootElement.GetProperty("Items");
        foreach (JsonProperty group in items.EnumerateObject().Where(group => group.Name != "PackageReference"))
            foreach (JsonElement item in group.Value.EnumerateArray())
                await Assert.That(item.GetProperty("FullPath").GetString()!.StartsWith(rootPrefix, StringComparison.Ordinal))
                    .IsTrue().Because($"Evaluated {group.Name} for {owner} escaped Configurator.");

        string[] declaredProjects = items.GetProperty("ProjectReference").EnumerateArray()
            .Where(item => !IsCodeStyleCompilerInput(item))
            .Select(item => Path.GetFileNameWithoutExtension(item.GetProperty("FullPath").GetString())!)
            .ToArray();
        await Assert.That(declaredProjects.Except(AllowedFirstPartyDependencies(owner), StringComparer.Ordinal))
            .IsEmpty().Because($"Even unused project references must point inward for {owner}.");

        if (owner == "Core")
        {
            string[] declaredPackages = items.GetProperty("PackageReference").EnumerateArray()
                .Select(item => item.GetProperty("Identity").GetString()!)
                .ToArray();
            await Assert.That(declaredPackages.Where(IsUiFramework))
                .IsEmpty().Because("Core must remain independent of UI frameworks.");

            string capabilityPath = Path.Combine(rootPrefix, "src", "Configurator.Core", "Definitions", "Validation");
            string[] validationInputs = items.GetProperty("Compile").EnumerateArray()
                .Select(item => item.GetProperty("FullPath").GetString()!)
                .Where(path => ValidationImplementationFiles.Contains(Path.GetFileName(path), StringComparer.Ordinal))
                .ToArray();
            await Assert.That(validationInputs).IsEquivalentTo(
                ValidationImplementationFiles.Select(file => Path.Combine(path1: capabilityPath, path2: file)).ToArray()
            ).Because("Validation implementation inputs must exist exactly once in their owning capability folder.");
        }
    }

    private static readonly string[] ValidationImplementationFiles =
    [
        "DefinitionValidationConstraints.cs", "DefinitionValidationElementMapping.cs",
        "DefinitionValidationElementValues.cs", "DefinitionValidationMappingOverlay.cs",
        "DefinitionValidationObservedMapping.cs", "DefinitionValidationObservedValues.cs",
        "DefinitionValidationPredicates.cs", "DefinitionValidationRequirements.cs",
        "DefinitionValidationRootValues.cs", "DefinitionValidationState.cs"
    ];

    [Test]
    [Arguments("Core")]
    [Arguments("Artifacts")]
    [Arguments("Presentation")]
    [Arguments("Cli")]
    [Arguments("Terminal")]
    [Arguments("Desktop")]
    [Arguments("Browser")]
    [Arguments("Browser.Workspace")]
    [Arguments("Browser.Host")]
    public async Task CompiledProductClosureHasNoEventOrTestDependency(string owner)
    {
        string path = await ReleaseTestPaths.ProductAssemblyAsync(owner).ConfigureAwait(continueOnCapturedContext: true);
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        MetadataReader metadata = pe.GetMetadataReader();
        await Assert.That(metadata.GetString(metadata.GetAssemblyDefinition().Name)).IsEqualTo($"Configurator.{owner}");
        string[] references = metadata.AssemblyReferences.Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name)).ToArray();
        await Assert.That(FirstPartyDependencyViolations(owner, metadata)).IsEmpty();
        await Assert.That(metadata.TypeDefinitions.Select(metadata.GetTypeDefinition)
            .Where(type => metadata.GetString(type.Namespace) == "Configurator.Engineering"))
            .IsEmpty().Because("Ordinary product assemblies must exclude measurement observers and their retained state.");
        await Assert.That(metadata.MethodDefinitions.Select(metadata.GetMethodDefinition)
            .Where(method => metadata.GetString(method.Name) == "ReadImportOwnershipProbeState"))
            .IsEmpty().Because("Probe access to workspace ownership exists only in instrumented builds.");
        await Assert.That(references.Where(name => name.StartsWith("Event.", StringComparison.Ordinal)
            || name.StartsWith("Explore.", StringComparison.Ordinal)
            || name.Contains("Tests", StringComparison.Ordinal)
            || name.StartsWith("TUnit", StringComparison.Ordinal)
            || name is "Avalonia.Headless" or "Avalonia.Fonts.Inter")).IsEmpty();
        if (owner == "Core")
            await Assert.That(references.Where(name => !name.StartsWith("System.", StringComparison.Ordinal)
                && name is not ("System" or "netstandard" or "YamlDotNet" or "BouncyCastle.Cryptography"))).IsEmpty();
        if (owner is "Browser" or "Browser.Workspace" or "Browser.Worker")
        {
            await Assert.That(references.Any(name => name.StartsWith("Avalonia", StringComparison.Ordinal)
                || name is "Terminal.Gui" or "Spectre.Console")).IsFalse();
        }
        if (owner is "Browser" or "Browser.Workspace" or "Browser.Worker" or "Browser.Host")
        {
            await Assert.That(references.Where(name =>
                name.Contains("SecretKit", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Azure.Identity", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Azure.Security.", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Microsoft.Playwright", StringComparison.OrdinalIgnoreCase)))
                .IsEmpty().Because("Static Browser assemblies permanently exclude SecretKit, vault SDKs, and Playwright.");
        }
    }

    [Test]
    public async Task DockerfileDockerignoreAdmitsEveryBrowserBuildGraphSourceFile()
    {
        string dockerignorePath = Path.Combine(path1: ReleaseTestPaths.Root, path2: "src/Configurator.Browser/Dockerfile.dockerignore");
        (bool IsNegation, Regex Pattern)[] rules = ParseDockerignoreRules(await File.ReadAllLinesAsync(dockerignorePath).ConfigureAwait(continueOnCapturedContext: true));

        string[] projectRoots =
        [
            "src/Configurator.Core",
            "src/Configurator.Presentation",
            "src/Configurator.Browser",
            "src/Configurator.Browser.Worker",
            "src/Configurator.Browser.Host"
        ];
        HashSet<string> requiredExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".cs",
            ".csproj",
            ".razor",
            ".resx"
        };

        List<string> excludedFiles = [];
        foreach (string projectRoot in projectRoots)
        {
            string fullRoot = Path.Combine(path1: ReleaseTestPaths.Root, path2: projectRoot);
            foreach (string fullFile in Directory.EnumerateFiles(path: fullRoot, searchPattern: "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(relativeTo: ReleaseTestPaths.Root, path: fullFile).Replace(oldChar: '\\', newChar: '/');
                string[] segments = relative.Split('/');
                if (segments.Any(segment => segment is "bin" or "obj"))
                    continue;

                bool isSource = requiredExtensions.Contains(Path.GetExtension(relative))
                    || relative.EndsWith("/packages.lock.json", StringComparison.OrdinalIgnoreCase)
                    || relative.EndsWith(".razor.css", StringComparison.OrdinalIgnoreCase);
                if (!isSource)
                    continue;

                if (!IsAdmittedByDockerignore(rules, relative, out string? blockedAt))
                    excludedFiles.Add($"{relative} (blocked at '{blockedAt}')");
            }
        }

        await Assert.That(excludedFiles)
            .IsEmpty()
            .Because("Every Browser build-graph source file and its ancestor directories must be admitted by src/Configurator.Browser/Dockerfile.dockerignore.");

        string[] mustRemainDenied =
        [
            ".git/HEAD",
            "dev/active/browser-launch-readiness/browser-launch-readiness-plan.md",
            "tests/Configurator.Core.Tests/Configurator.Core.Tests.csproj",
            "src/Configurator.Browser/bin/Release/net10.0/Configurator.Browser.dll",
            "src/Configurator.Browser/obj/Release/net10.0/temp.cs",
            "src/Configurator.Browser/Workspace/obj/Release/net10.0/temp.cs",
            "src/Configurator.Browser/Workspace/bin/Release/net10.0/Configurator.Browser.Workspace.dll",
            "artifacts/configurator/browser/wwwroot/index.html",
            ".env",
            "src/Configurator.Browser/.env.local",
            "src/Configurator.Browser/secrets.json",
            "src/Configurator.Browser/private.key",
            "src/Configurator.Browser/cert.pem",
            "src/Configurator.Browser/bundle.pfx",
            "src/Configurator.Browser/bundle.p12"
        ];
        foreach (string deniedPath in mustRemainDenied)
        {
            await Assert.That(IsAdmittedByDockerignore(rules, deniedPath, out _))
                .IsFalse()
                .Because($"Sensitive or non-build path must stay excluded by Dockerfile.dockerignore: {deniedPath}");
        }
    }

    private static (bool IsNegation, Regex Pattern)[] ParseDockerignoreRules(string[] lines)
    {
        List<(bool IsNegation, Regex Pattern)> parsed = [];
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            bool isNegation = line.StartsWith('!');
            if (isNegation)
                line = line[1..].TrimStart();

            line = line.TrimStart('/');
            if (line.Length > 1 && line.EndsWith('/'))
                line = line[..^1];
            if (line.Length == 0)
                continue;

            parsed.Add((isNegation, CompileDockerignoreGlob(line)));
        }

        return [.. parsed];
    }

    private static Regex CompileDockerignoreGlob(string pattern)
    {
        var regex = new System.Text.StringBuilder("^");
        int i = 0;
        while (i < pattern.Length)
        {
            if (pattern[i] == '*' && i + 1 < pattern.Length && pattern[i + 1] == '*')
            {
                if (i + 2 < pattern.Length && pattern[i + 2] == '/')
                {
                    regex.Append("(?:.*/)?");
                    i += 3;
                }
                else
                {
                    regex.Append(".*");
                    i += 2;
                }
            }
            else if (pattern[i] == '*')
            {
                regex.Append("[^/]*");
                i++;
            }
            else if (pattern[i] == '?')
            {
                regex.Append("[^/]");
                i++;
            }
            else
            {
                regex.Append(Regex.Escape(pattern[i].ToString()));
                i++;
            }
        }

        regex.Append('$');
        return new Regex(regex.ToString(), RegexOptions.CultureInvariant);
    }

    private static bool IsAdmittedByDockerignore(
        (bool IsNegation, Regex Pattern)[] rules,
        string relativePath,
        out string? blockedAt)
    {
        string[] segments = relativePath.Split('/');
        string current = string.Empty;
        for (int i = 0; i < segments.Length; i++)
        {
            current = i == 0 ? segments[0] : $"{current}/{segments[i]}";
            if (IsPathIgnored(rules, current))
            {
                blockedAt = current;
                return false;
            }
        }

        blockedAt = null;
        return true;
    }

    private static bool IsPathIgnored((bool IsNegation, Regex Pattern)[] rules, string path)
    {
        bool ignored = false;
        foreach ((bool isNegation, Regex pattern) in rules)
        {
            if (pattern.IsMatch(path))
                ignored = !isNegation;
        }

        return ignored;
    }

    [Test]
    [Arguments("Core", typeof(ProtectedArtifactWriter), "Configurator.Artifacts")]
    [Arguments("Artifacts", typeof(PresentationWorkspace), "Configurator.Presentation")]
    [Arguments("Presentation", typeof(ProtectedArtifactWriter), "Configurator.Artifacts")]
    [Arguments("Cli", typeof(StandaloneArchitectureTests), "Configurator.Architecture.Tests")]
    [Arguments("Terminal", typeof(CliCommandSchemaMetadata), "Configurator.Cli")]
    [Arguments("Desktop", typeof(CliCommandSchemaMetadata), "Configurator.Cli")]
    [Arguments("Browser", typeof(ProtectedArtifactWriter), "Configurator.Artifacts")]
    [Arguments("Browser.Workspace", typeof(ProtectedArtifactWriter), "Configurator.Artifacts")]
    [Arguments("Browser.Host", typeof(ProtectedArtifactWriter), "Configurator.Artifacts")]
    public async Task CompiledDependencyGuardRejectsForbiddenLocalEdges(
        string owner, Type forbiddenDependency, string forbiddenAssembly)
    {
        Type? browserRegistry = owner == "Browser"
            ? System.Reflection.Assembly.LoadFile(await ReleaseTestPaths.ProductAssemblyAsync("Browser.Workspace").ConfigureAwait(continueOnCapturedContext: true))
                .GetType("Configurator.Browser.Services.BrowserDefinitionRegistry", throwOnError: true)
            : null;
        Type[] allowedTypes = AllowedFirstPartyDependencies(owner).Select(name => name switch
        {
            "Configurator.Core" => typeof(Definition),
            "Configurator.Artifacts" => typeof(ProtectedArtifactWriter),
            "Configurator.Presentation" => typeof(PresentationWorkspace),
            "Configurator.Browser.Workspace" => browserRegistry!,
            _ => throw new InvalidOperationException($"No compiled canary type for {name}.")
        }).ToArray();
        using var allowedImage = CompileDependencyCanary(owner, allowedTypes);
        using var allowedPe = new PEReader(allowedImage);
        await Assert.That(FirstPartyDependencyViolations(owner, allowedPe.GetMetadataReader())).IsEmpty();

        using var forbiddenImage = CompileDependencyCanary(owner, allowedTypes.Append(forbiddenDependency));
        using var forbiddenPe = new PEReader(forbiddenImage);
        MetadataReader metadata = forbiddenPe.GetMetadataReader();
        await Assert.That(metadata.AssemblyReferences
            .Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name)))
            .Contains(forbiddenAssembly);
        await Assert.That(FirstPartyDependencyViolations(owner, metadata))
            .IsEquivalentTo([$"Configurator.{owner} -> {forbiddenAssembly} is forbidden"]);
    }

    [Test]
    public Task WorkerEvaluatedInputsRemainInsideConfigurator() =>
        EvaluatedSourceAndProjectInputsRemainInsideConfigurator("Browser.Worker");

    [Test]
    public Task WorkerCompiledClosureContainsOnlyCore() =>
        CompiledProductClosureHasNoEventOrTestDependency("Browser.Worker");

    [Test]
    [Arguments(typeof(PresentationWorkspace), "Configurator.Presentation")]
    [Arguments(typeof(ProtectedArtifactWriter), "Configurator.Artifacts")]
    public Task WorkerCompiledDependencyGuardRejectsForbiddenEdges(Type forbiddenDependency, string forbiddenAssembly) =>
        CompiledDependencyGuardRejectsForbiddenLocalEdges("Browser.Worker", forbiddenDependency, forbiddenAssembly);

    private static string[] AllowedFirstPartyDependencies(string owner) => owner switch
    {
        "Core" or "Browser.Host" => [],
        "Artifacts" => ["Configurator.Core"],
        "Presentation" => ["Configurator.Core"],
        "Browser.Worker" => ["Configurator.Core"],
        "Cli" => ["Configurator.Core", "Configurator.Artifacts", "Configurator.Presentation"],
        "Terminal" => ["Configurator.Core", "Configurator.Artifacts", "Configurator.Presentation"],
        "Desktop" => ["Configurator.Core", "Configurator.Artifacts", "Configurator.Presentation"],
        "Browser" => ["Configurator.Browser.Workspace"],
        "Browser.Workspace" => ["Configurator.Core", "Configurator.Presentation"],
        _ => throw new ArgumentOutOfRangeException(nameof(owner), owner, "Unknown product owner.")
    };

    private static bool IsUiFramework(string package) =>
        package.StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase)
        || package.StartsWith("MudBlazor", StringComparison.OrdinalIgnoreCase)
        || package.StartsWith("Terminal.Gui", StringComparison.OrdinalIgnoreCase)
        || package.StartsWith("Spectre.Console", StringComparison.OrdinalIgnoreCase);

    internal static bool IsCodeStyleCompilerInput(JsonElement item) =>
        string.Equals(a: Path.GetFileName(item.GetProperty("FullPath").GetString()),
            b: "Configurator.CodeStyle.Analyzers.csproj", StringComparison.Ordinal)
        && item.TryGetProperty("OutputItemType", out JsonElement itemType) && itemType.GetString() == "Analyzer"
        && item.TryGetProperty("ReferenceOutputAssembly", out JsonElement runtimeReference)
        && runtimeReference.GetString() == "false";

    private static string[] FirstPartyDependencyViolations(string owner, MetadataReader metadata)
    {
        string[] allowed = AllowedFirstPartyDependencies(owner);
        string[] actual = metadata.AssemblyReferences
            .Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))
            .Where(name => name.StartsWith("Configurator.", StringComparison.Ordinal)).ToArray();
        return actual.Except(allowed, StringComparer.Ordinal)
            .Select(name => $"Configurator.{owner} -> {name} is forbidden")
            .Concat(allowed.Except(actual, StringComparer.Ordinal)
                .Select(name => $"Configurator.{owner} -> {name} is missing")).ToArray();
    }

    private static MemoryStream CompileDependencyCanary(string owner, IEnumerable<Type> dependencies)
    {
        var assembly = new PersistedAssemblyBuilder(new AssemblyName($"Configurator.{owner}"), typeof(object).Assembly);
        ModuleBuilder module = assembly.DefineDynamicModule("DependencyCanary");
        TypeBuilder type = module.DefineType("DependencyCanary", TypeAttributes.Public);
        int index = 0;
        foreach (Type dependency in dependencies)
            type.DefineField($"Dependency{index++}", dependency, FieldAttributes.Public);
        type.CreateType();
        var image = new MemoryStream();
        assembly.Save(image);
        image.Position = 0;
        return image;
    }

    [Test]
    public async Task NeutralDefinitionComposesWithoutEventAndRemainsRestricted()
    {
        Definition definition = DefinitionCodec.ParseJson("""
            {"schemaVersion":"0.0.1","profile":"bounded-v0.0.1","familyId":"9284f310-9901-411b-8024-c14444dce5db","revision":1,
             "project":{"id":"neutral.service","name":"Neutral","publisher":"Example"},
             "applicationVersions":["1"],"entryPoints":["setup"],"locales":["en"],
             "requiredCapabilities":["projection.copy","projection.object","schema.enum","schema.object","schema.string"],
             "configuration":{"type":"object","additionalProperties":false,"required":["mode"],
                "x-configurator":{"sensitivity":"public"},"properties":{
                   "mode":{"type":"string","title":"Mode","enum":["local","remote"],
                      "x-configurator":{"sensitivity":"public","detail":"basic"}}}},
             "artifacts":[{"id":"config","format":"json","fileName":"service.json",
                "targetUpdateMode":"create","restartRequirement":"process",
                "projection":{"op":"object","members":{"mode":{"op":"copy","reference":{"scope":"root","path":"/mode"}}}}}]}
            """u8.ToArray());
        var answers = new AnswerSnapshot(1, new Dictionary<string, JsonElement>
        {
            ["mode"] = JsonSerializer.SerializeToElement("local")
        });
        DefinitionArtifactResult result = DefinitionArtifactComposer.Compose(definition.Preparation, "config", answers);
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(result.Artifact!.Bytes.Span.SequenceEqual("""{"mode":"local"}"""u8)).IsTrue();
        await Assert.That(result.Artifact!.Sensitivity).IsEqualTo(ArtifactSensitivity.Restricted);
        using var publicStream = new MemoryStream();
        await Assert.That(() => ProtectedArtifactWriter.WritePublic(publicStream, ArtifactKind.Configuration, result.Artifact.Bytes))
            .Throws<IOException>();
        await Assert.That(publicStream.Length).IsEqualTo(0);
        bool supported = OperatingSystem.IsLinux()
            && RuntimeInformation.ProcessArchitecture is RuntimeArchitecture.X64 or RuntimeArchitecture.Arm64;
        await Assert.That(new ProtectedArtifactWriter().IsAvailable).IsEqualTo(supported);
    }

    [Test]
    public async Task GeneratedContractMatchesCompiledSchemas()
    {
        using JsonDocument baseline = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(path1: ReleaseTestPaths.Root, path2: "eng/configurator/generated/frozen-contract-baseline.json")).ConfigureAwait(continueOnCapturedContext: true));
        await Assert.That(baseline.RootElement.GetProperty("definitionSchemaSha256").GetString())
            .IsEqualTo(ReleaseTestPaths.Hash(System.Text.Encoding.UTF8.GetBytes(DefinitionSchema.Generate())));
        await Assert.That(baseline.RootElement.GetProperty("authoringSchemaSha256").GetString())
            .IsEqualTo(ReleaseTestPaths.Hash(System.Text.Encoding.UTF8.GetBytes(DefinitionAuthoringSchema.Generate())));
        await Assert.That(baseline.RootElement.GetProperty("commandSchemaSha256").GetString())
            .IsEqualTo(ReleaseTestPaths.Hash(CliCommandSchemaMetadata.GenerateSchema()));
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(path1: ReleaseTestPaths.Root, path2: "schemas/setup-definition.schema.json")).ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(DefinitionSchema.Generate());
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(path1: ReleaseTestPaths.Root, path2: "schemas/configurator-authoring.schema.json")).ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(DefinitionAuthoringSchema.Generate());
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(path1: ReleaseTestPaths.Root, path2: "schemas/configurator-answers.schema.json")).ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(DefinitionSchema.GenerateAnswers());
        await Assert.That(await File.ReadAllBytesAsync(Path.Combine(path1: ReleaseTestPaths.Root, path2: CliCommandSchemaMetadata.RelativePath)).ConfigureAwait(continueOnCapturedContext: true))
            .IsEquivalentTo(CliCommandSchemaMetadata.GenerateSchema());
        await Assert.That(baseline.RootElement.GetProperty("signedPublicationEnabled").GetBoolean()).IsFalse();
    }
}
