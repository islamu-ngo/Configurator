using Configurator.CodeStyle.CodeFixes;
using Microsoft.CodeAnalysis;

namespace Configurator.CodeStyle.Analyzers.Tests;

internal sealed class OfflineHostTests
{
    [Test]
    public async Task ForbiddenDependencyHasNoAutomaticEditorRewrite()
    {
        const string source = """
            namespace Configurator.Desktop.Views { class Panel { } }
            namespace Configurator.Desktop.ViewModels { class Model : Views.Panel { } }
            """;
        using var fixture = new RoslynTestDocument(source, assemblyName: "Configurator.Desktop");
        await SemanticRuleSpec.ExpectCompiles(fixture.Document).ConfigureAwait(false);
        var diagnostics = await fixture.AnalyzeAsync(new RoleDependencyAnalyzer()).ConfigureAwait(false);
        await Assert.That(diagnostics.Single().Id).IsEqualTo("CG0007");
        await Assert.That(new ConfiguratorCodeStyleCodeFixProvider().FixableDiagnosticIds).DoesNotContain("CG0007");
        await SemanticRuleSpec.ExpectNoFix(fixture, diagnostics).ConfigureAwait(false);
    }

    [Test]
    public async Task ValidSyntheticSourceCompilesAndProducesNoCodeStyleDiagnostics()
    {
        using var fixture = new RoslynTestDocument("internal sealed class Entry { }");
        var compilation = await fixture.GetCompilationAsync().ConfigureAwait(continueOnCapturedContext: false);
        await Assert.That(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            .IsEmpty();

        var diagnostics = await fixture.AnalyzeAsync(new ConfiguratorCodeStyleAnalyzer())
            .ConfigureAwait(continueOnCapturedContext: false);
        await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task CodeFixProviderLeavesUnrelatedCompilerDiagnosticAlone()
    {
        using var fixture = new RoslynTestDocument("internal sealed class Entry { public int Read() => \"text\"; }");
        var compilation = await fixture.GetCompilationAsync().ConfigureAwait(continueOnCapturedContext: false);
        var unrelatedDiagnostic = compilation.GetDiagnostics().Single(diagnostic => diagnostic.Id == "CS0029");
        var provider = new ConfiguratorCodeStyleCodeFixProvider();

        var fixes = await fixture.CollectFixesAsync(provider, unrelatedDiagnostic)
            .ConfigureAwait(continueOnCapturedContext: false);

        await Assert.That(provider.FixableDiagnosticIds).DoesNotContain("CS0029");
        await Assert.That(fixes).IsEmpty();
    }
}
