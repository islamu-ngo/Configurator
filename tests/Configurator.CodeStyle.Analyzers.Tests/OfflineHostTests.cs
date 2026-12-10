using Configurator.CodeStyle.CodeFixes;
using Microsoft.CodeAnalysis;

namespace Configurator.CodeStyle.Analyzers.Tests;

public sealed class OfflineHostTests
{
    [Test]
    public async Task ValidSyntheticSourceCompilesAndProducesNoCodeStyleDiagnostics()
    {
        using var fixture = new RoslynTestDocument("internal sealed class Entry { }");
        var compilation = await fixture.GetCompilationAsync();
        await Assert.That(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            .IsEmpty();

        var diagnostics = await fixture.AnalyzeAsync(new ConfiguratorCodeStyleAnalyzer());
        await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task CodeFixProviderLeavesUnrelatedCompilerDiagnosticAlone()
    {
        using var fixture = new RoslynTestDocument("internal sealed class Entry { public int Read() => \"text\"; }");
        var compilation = await fixture.GetCompilationAsync();
        var unrelatedDiagnostic = compilation.GetDiagnostics().Single(diagnostic => diagnostic.Id == "CS0029");
        var provider = new ConfiguratorCodeStyleCodeFixProvider();

        var fixes = await fixture.CollectFixesAsync(provider, unrelatedDiagnostic);

        await Assert.That(provider.FixableDiagnosticIds).DoesNotContain("CS0029");
        await Assert.That(fixes).IsEmpty();
    }
}
