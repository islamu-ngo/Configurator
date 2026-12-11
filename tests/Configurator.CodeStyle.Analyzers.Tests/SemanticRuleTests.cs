using Configurator.CodeStyle.CodeFixes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Configurator.CodeStyle.Analyzers.Tests;

internal sealed class SemanticRuleTests
{
    private const string BoolCall = """
        class Fixture
        {
            static int Scale(int replicas, bool drainFirst) => replicas;
            static int Probe() => Scale(3, true);
        }
        """;

    [Test]
    [Arguments(BoolCall, "|drainFirst")]
    [Arguments("""
        record Deployment(int Replicas, bool DrainFirst);
        class Fixture { static Deployment Probe() => new(3, false); }
        """, "|DrainFirst")]
    public Task CG0001NamesAnAmbiguousBoolLiteralWithoutChangingBinding(string source, string expectedNames) =>
        SemanticRuleSpec.ExpectPreservingFix("CG0001", source, expectedNames);

    [Test]
    public async Task CG0001LeavesNamedLiteralsAndDescriptiveVariablesAlone()
    {
        using var fixture = new RoslynTestDocument("""
            class Fixture
            {
                static void Scale(int replicas, bool drainFirst) { }
                static void Probe(bool drainFirst)
                {
                    Scale(3, drainFirst: true);
                    Scale(3, drainFirst);
                }
            }
            """);
        await Assert.That(await SemanticRuleSpec.FindDiagnostics(fixture, "CG0001")
            .ConfigureAwait(continueOnCapturedContext: false)).IsEmpty();
    }

    [Test]
    public Task CG0002NamesConsecutivePositionalNullAndDefaultWithoutChangingBinding() =>
        SemanticRuleSpec.ExpectPreservingFix("CG0002", """
            #nullable enable
            class Fixture
            {
                static void Schedule(string? queue, int? priority) { }
                static void Probe() => Schedule(null, default);
            }
            """, "queue|priority");

    [Test]
    public async Task CG0002LeavesSeparatedOrAlreadyNamedNullAndDefaultAlone()
    {
        using var fixture = new RoslynTestDocument("""
            #nullable enable
            class Fixture
            {
                static void Schedule(string? queue, bool enabled, int? priority) { }
                static void Options(string? queue, int? priority) { }
                static void Probe(bool enabled)
                {
                    Schedule(null, enabled, default);
                    Options(queue: null, priority: default);
                }
            }
            """);
        await Assert.That(await SemanticRuleSpec.FindDiagnostics(fixture, "CG0002")
            .ConfigureAwait(continueOnCapturedContext: false)).IsEmpty();
    }

    [Test]
    public Task CG0003NamesAdjacentSameTypeValuesInTheirOriginalEvaluationOrder() =>
        SemanticRuleSpec.ExpectPreservingFix("CG0003", """
            class Fixture
            {
                static int ReadOffset() => 3;
                static int ReadCount() => 7;
                static void Slice(int offset, int count) { }
                static void Probe() => Slice(ReadOffset(), ReadCount());
            }
            """, "offset|count");

    [Test]
    public async Task CG0003LeavesEqualTypesSeparatedByADifferentTypeAlone()
    {
        using var fixture = new RoslynTestDocument("""
            class Fixture
            {
                static void Slice(int offset, string unit, int count) { }
                static void Probe(int start, int length) => Slice(start, "bytes", length);
            }
            """);
        await Assert.That(await SemanticRuleSpec.FindDiagnostics(fixture, "CG0003")
            .ConfigureAwait(continueOnCapturedContext: false)).IsEmpty();
    }

    [Test]
    public Task CG0004RemovesAnUnnecessaryNameFromAnUnambiguousCall() =>
        SemanticRuleSpec.ExpectPreservingFix("CG0004", """
            class Fixture
            {
                static void Archive(string path, int retentionDays) { }
                static void Probe(string file, int days) => Archive(file, retentionDays: days);
            }
            """, "|");

    [Test]
    public async Task CG0004DoesNotUndoNamesThatDisambiguateSameTypeValues()
    {
        using var fixture = new RoslynTestDocument("""
            class Fixture
            {
                static void Slice(int offset, int count) { }
                static void Probe() => Slice(offset: 3, count: 7);
            }
            """);
        await Assert.That(await SemanticRuleSpec.FindDiagnostics(fixture, "CG0004")
            .ConfigureAwait(continueOnCapturedContext: false)).IsEmpty();
    }

    [Test]
    [Arguments("record Fixture(int A, int B, int C, int D, int E);")]
    [Arguments("record Fixture(bool A, int B, bool C, bool D);")]
    [Arguments("record Fixture(int? A, int? B, int? C, string D);")]
    [Arguments("record Fixture(int A = 0, int B = 0, int C = 0);")]
    public async Task CG0005ReportsEachPositionalRecordThreshold(string source)
    {
        using var fixture = new RoslynTestDocument(source);
        var diagnostics = await SemanticRuleSpec.FindDiagnostics(fixture, "CG0005").ConfigureAwait(continueOnCapturedContext: false);
        var record = (await SemanticRuleSpec.Root(fixture.Document).ConfigureAwait(continueOnCapturedContext: false)).DescendantNodes()
            .OfType<RecordDeclarationSyntax>().Single();
        await SemanticRuleSpec.ExpectReportOn(diagnostics, record, "CG0005").ConfigureAwait(continueOnCapturedContext: false);
        await SemanticRuleSpec.ExpectNoFix(fixture, diagnostics).ConfigureAwait(continueOnCapturedContext: false);
    }

    [Test]
    [Arguments("record Fixture(bool A, bool B, int C, int D);")]
    [Arguments("record Fixture(int? A, string B, int? C, int? D);")]
    [Arguments("""
        record Fixture
        {
            public bool A { get; init; }
            public bool B { get; init; }
            public bool C { get; init; }
        }
        """)]
    public async Task CG0005LeavesSmallOrNominalRecordsAlone(string source)
    {
        using var fixture = new RoslynTestDocument(source);
        await Assert.That(await SemanticRuleSpec.FindDiagnostics(fixture, "CG0005")
            .ConfigureAwait(continueOnCapturedContext: false)).IsEmpty();
    }

    [Test]
    public async Task CG0006ReportsReciprocalIdentifierMismatchWithoutOfferingAFix()
    {
        using var fixture = new RoslynTestDocument(AuthorizationCall("tenantId, actorId"));
        var diagnostics = await SemanticRuleSpec.FindDiagnostics(fixture, "CG0006").ConfigureAwait(continueOnCapturedContext: false);
        var call = await SemanticRuleSpec.ProbeCall(fixture.Document).ConfigureAwait(continueOnCapturedContext: false);
        await SemanticRuleSpec.ExpectReportOn(diagnostics, call, "CG0006").ConfigureAwait(continueOnCapturedContext: false);
        await SemanticRuleSpec.ExpectNoFix(fixture, diagnostics).ConfigureAwait(continueOnCapturedContext: false);
    }

    [Test]
    [Arguments("actorId, tenantId")]
    [Arguments("otherId, actorId")]
    [Arguments("tenantId: tenantId, actorId: actorId")]
    public async Task CG0006LeavesCorrectMappingAndNonreciprocalMismatchAlone(string arguments)
    {
        using var fixture = new RoslynTestDocument(AuthorizationCall(arguments));
        await Assert.That(await SemanticRuleSpec.FindDiagnostics(fixture, "CG0006")
            .ConfigureAwait(continueOnCapturedContext: false)).IsEmpty();
    }

    [Test]
    [Arguments("CG0005")]
    [Arguments("CG0006")]
    public async Task ReportOnlyRulesAreNotAdvertisedOrRegisteredAsFixable(string id)
    {
        using var fixture = new RoslynTestDocument(AuthorizationCall("tenantId, actorId"));
        var call = await SemanticRuleSpec.ProbeCall(fixture.Document).ConfigureAwait(continueOnCapturedContext: false);
        var diagnostic = Diagnostic.Create(
            new DiagnosticDescriptor(id, "Report only", "Report only", "Testing", DiagnosticSeverity.Warning, true),
            call.GetLocation());

        await Assert.That(new ConfiguratorCodeStyleCodeFixProvider().FixableDiagnosticIds).DoesNotContain(id);
        await SemanticRuleSpec.ExpectNoFix(fixture, [diagnostic]).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static string AuthorizationCall(string arguments) => $$"""
        using System;
        class Fixture
        {
            static bool Authorize(Guid actorId, Guid tenantId) => actorId != tenantId;
            static bool Probe(Guid actorId, Guid tenantId, Guid otherId) => Authorize({{arguments}});
        }
        """;
}
