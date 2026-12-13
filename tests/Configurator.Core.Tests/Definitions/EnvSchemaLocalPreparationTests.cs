namespace Configurator.Core.Tests.Definitions;

using System.Text;
using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Core.Dotenv;

internal sealed class EnvSchemaLocalPreparationTests
{
    [Test]
    public async Task AdmitsOnlySanitizedSemanticsAndCountsOriginalTransformations()
    {
        var bytes = Encoding.UTF8.GetBytes("# @public\nLABEL=synthetic-local-canary\nTOKEN=op('synthetic-secret-locator')\n");
        var result = EnvSchemaLocalPreparation.Admit(bytes, EnvironmentDestinationDialect.Compose,
            DefinitionProfile.Capabilities.ToHashSet(StringComparer.Ordinal));
        await Assert.That(string.Join(",", result.DiagnosticCodes)).IsEqualTo("");
        var definition = result.Definition!;
        await Assert.That(definition.Localization.DefaultLocale).IsEqualTo("en");
        await Assert.That(definition.Localization.Direction("ar")).IsEqualTo("rtl");
        await Assert.That(result.Origin.UninitializedManualInputs).IsEqualTo(1);
        await Assert.That(result.Origin.Losses.Any(r => r.Classification == "discarded" && r.Code == "default-not-public")).IsTrue();
        await Assert.That(result.Origin.Losses.Any(r => r.Classification == "converted" && r.Code == "manual-application-value")).IsTrue();
        string schema = DefinitionAnswerSchemaGenerator.GenerateLocal(definition);
        string publicResults = JsonSerializer.Serialize(result.Origin) + schema;
        foreach (string forbidden in new[] { "synthetic-", "familyId", "publisher", "definitionDigest" })
            await Assert.That(publicResults.Contains(forbidden, StringComparison.Ordinal)).IsFalse();
        using var parsed = JsonDocument.Parse(schema);
        await Assert.That(parsed.RootElement.TryGetProperty("$id", out _)).IsFalse();
    }
}
