namespace Configurator.Core.Tests.Definitions.Authoring;

using System.Text;
using Configurator.Core.Definitions.Authoring;
using Configurator.Core.Dotenv;

internal sealed partial class EnvSchemaImportTests
{
    [Test]
    [Arguments(100, 100, "env-schema-directive")]
    [Arguments(101, 1, "env-schema-limit")]
    public async Task DiagnosticCapNeverReturnsPartialLedger(int count, int visible, string code)
    {
        string source = string.Concat(Enumerable.Range(start: 1, count: count).Select(i => $"# @quartzUnknown\nTEST_{i}=\n"));
        var result = Read(source, new(EnvironmentDestinationDialect.Compose));
        await Assert.That(result.Candidate).IsNull();
        await Assert.That(result.Diagnostics.Count).IsEqualTo(visible);
        await Assert.That(result.Diagnostics.All(d => d.Code == code)).IsTrue();
        if (count > 100) await Assert.That(result.Transformations).IsEmpty();
    }

    [Test]
    public async Task InvalidUtf8AfterSelectedFieldRefusesWithoutDecodeReplacement()
    {
        byte[] source = [.. Encoding.UTF8.GetBytes("KEEP=\n# "), 0xc0, 0x80];
        var result = EnvSchemaReader.Import(source, new(EnvironmentDestinationDialect.Compose, Pick: ["KEEP"]));
        await Assert.That(result.Candidate).IsNull();
        await Assert.That(result.Diagnostics.Single()).IsEqualTo(
            new EnvSchemaDiagnostic("env-schema-utf8", new() { Line = 2, Column = 3 }));
    }

    [Test]
    [Arguments(4096, false)]
    [Arguments(4097, true)]
    public async Task LedgerCapRetainsAllRowsOrNone(int rows, bool exceeds)
    {
        string source = "KEEP=\n" + string.Concat(Enumerable.Range(start: 1, count: 2047).Select(i => $"# @internal\nD_{i}=\n"));
        // 2047 internal items contribute field + discard rows. The last visible
        // field contributes one more row at either boundary.
        source = rows == 4096
            ? "ADDITIONAL=\n" + source
            : "ADDITIONAL=\nEXTRA=\n" + source;
        var result = Read(source, new(EnvironmentDestinationDialect.Compose));
        if (exceeds)
        {
            await Assert.That(result.Candidate).IsNull();
            await Assert.That(result.Diagnostics.Single().Code).IsEqualTo("env-schema-limit");
            await Assert.That(result.Transformations).IsEmpty();
        }
        else
        {
            await Assert.That(result.Candidate is not null).IsTrue();
            await Assert.That(result.Transformations.Count).IsEqualTo(4096);
        }
    }

    [Test]
    [Arguments("bytes", Configurator.Core.Composition.CompositionLimits.DefaultAggregateSourceBytes)]
    [Arguments("events", Configurator.Core.Composition.CompositionLimits.DefaultParserEvents)]
    [Arguments("scalar", Configurator.Core.Composition.CompositionLimits.DefaultScalarCharacters)]
    [Arguments("depth", Configurator.Core.Composition.CompositionLimits.DefaultNestingDepth)]
    public async Task StructuralBoundRefusesOnlyAfterCrossingProductionLimit(string counter, int limit)
    {
        var at = Import(limit);
        var over = Import(limit + 1);
        await Assert.That(string.Join(",", at.Diagnostics.Select(d => d.Code))).IsEqualTo("");
        await Assert.That(at.Candidate is not null).IsTrue();
        await Assert.That(over.Diagnostics.Single().Code).IsEqualTo("env-schema-limit");
        await Assert.That(over.Candidate is null && over.Transformations.Count == 0).IsTrue();

        EnvSchemaImportResult Import(int n) => Read(counter switch
        {
            "bytes" => "OK=\n" + new string(' ', n - 4),
            "events" => "OK=\n" + string.Concat(Enumerable.Repeat("#\n", n - 1)),
            "scalar" => "OK=" + new string('x', n),
            _ => "# @icon(" + new string('[', n - 2) + "0" + new string(']', n - 2) + ")\nOK=\n"
        }, new(EnvironmentDestinationDialect.Compose));
    }
}
