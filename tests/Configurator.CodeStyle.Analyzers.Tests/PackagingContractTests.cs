using System.Reflection;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Xml.Linq;
using Configurator.CodeStyle.CodeFixes;

namespace Configurator.CodeStyle.Analyzers.Tests;

internal sealed class PackagingContractTests
{
    [Test]
    public async Task CompilerAnalyzerDoesNotBringWorkspaceOrEditorAssemblies()
    {
        var assembly = typeof(ConfiguratorCodeStyleAnalyzer).Assembly;
        await Assert.That(typeof(RoleDependencyAnalyzer).Assembly).IsEqualTo(assembly);
        await Assert.That(assembly.GetReferencedAssemblies().Where(reference =>
            reference.Name?.StartsWith("Configurator.", StringComparison.Ordinal) == true)).IsEmpty();
        using var lockStream = OpenFixture("AnalyzerLock.json");
        using var lockFile = await JsonDocument.ParseAsync(lockStream).ConfigureAwait(continueOnCapturedContext: false);
        var packages = lockFile.RootElement.GetProperty("dependencies").GetProperty(".NETStandard,Version=v2.0");

        await Assert.That(assembly.GetReferencedAssemblies().Select(reference => reference.Name ?? string.Empty)
            .Where(IsEditorDependency)).IsEmpty();
        await Assert.That(packages.EnumerateObject().Select(package => package.Name)
            .Where(IsEditorDependency)).IsEmpty();
    }

    [Test]
    public async Task CodeFixProviderLivesInSeparateWorkspaceAssembly()
    {
        var assembly = typeof(ConfiguratorCodeStyleCodeFixProvider).Assembly;
        await Assert.That(assembly.GetName().Name).IsEqualTo("Configurator.CodeStyle.CodeFixes");
        await Assert.That(assembly.GetReferencedAssemblies().Select(reference => reference.Name))
            .Contains("Microsoft.CodeAnalysis.Workspaces");
    }

    [Test]
    [Arguments(typeof(ConfiguratorCodeStyleAnalyzer), "AnalyzerProject.xml", "AnalyzerLock.json",
        "Microsoft.CodeAnalysis.CSharp")]
    [Arguments(typeof(ConfiguratorCodeStyleCodeFixProvider), "CodeFixProject.xml", "CodeFixLock.json",
        "Microsoft.CodeAnalysis.CSharp.Workspaces")]
    public async Task BuildToolKeepsRoslynPrivateAndTargetsCompilerHost(
        Type toolType, string projectFixture, string lockFixture, string hostPackage)
    {
        ArgumentNullException.ThrowIfNull(toolType);
        using var projectStream = OpenFixture(projectFixture);
        var projectFile = XDocument.Load(projectStream);
        using var lockStream = OpenFixture(lockFixture);
        using var lockFile = await JsonDocument.ParseAsync(lockStream).ConfigureAwait(continueOnCapturedContext: false);
        var packages = lockFile.RootElement.GetProperty("dependencies").GetProperty(".NETStandard,Version=v2.0");

        await Assert.That(toolType.Assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName)
            .IsEqualTo(".NETStandard,Version=v2.0");
        await Assert.That(projectFile.Descendants("IsPackable").Single().Value).IsEqualTo("false");
        await Assert.That(projectFile.Descendants("PackageReference").Where(reference =>
            !string.Equals((string?)reference.Attribute("PrivateAssets"), "all", StringComparison.OrdinalIgnoreCase)))
            .IsEmpty();
        await Assert.That(packages.GetProperty(hostPackage).GetProperty("type").GetString()).IsEqualTo("Direct");
        await Assert.That(packages.GetProperty(hostPackage).GetProperty("resolved").GetString()).IsEqualTo("4.14.0");
    }

    private static bool IsEditorDependency(string name) =>
        name.Contains("Workspaces", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Features", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("System.Composition", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("Configurator.CodeStyle.CodeFixes", StringComparison.OrdinalIgnoreCase);

    private static Stream OpenFixture(string name) =>
        typeof(PackagingContractTests).Assembly.GetManifestResourceStream(name)
        ?? throw new InvalidOperationException($"Missing build contract fixture: {name}");
}
