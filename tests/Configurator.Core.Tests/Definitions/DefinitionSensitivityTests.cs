using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;

namespace Configurator.Core.Tests.Definitions;

internal sealed class DefinitionSensitivityTests
{
    [Test]
    public async Task PublicLabelsNeverDemoteAnswerDerivedArtifacts()
    {
        DefinitionArtifactResult result = DefinitionArtifactComposer.Compose(
            DefinitionFixture.Parse().Preparation, "config", DefinitionFixture.Answers());
        await Assert.That(result.Artifact!.Sensitivity).IsEqualTo(ArtifactSensitivity.Restricted);
        await Assert.That(ArtifactPolicy.TryProjectPublic(ArtifactKind.Configuration,
            result.Artifact.Bytes, out var bytes)).IsFalse();
        await Assert.That(bytes.IsEmpty).IsTrue();
    }

    [Test]
    public async Task DiagnosticsAndStringRepresentationsNeverEchoAnswers()
    {
        const string marker = "private-answer-marker";
        Definition definition = DefinitionFixture.Parse(DefinitionFixture.Json.Replace(
            oldValue: "\"maxLength\":80", newValue: "\"maxLength\":2", StringComparison.Ordinal));
        var answers = DefinitionFixture.Answers($$"""{"service.name":"{{marker}}"}""");
        DefinitionArtifactResult result = DefinitionArtifactComposer.Compose(definition.Preparation, "config", answers);
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Diagnostics.Count).IsGreaterThan(0);
        await Assert.That(string.Join("", result.Diagnostics).Contains(marker, StringComparison.Ordinal)).IsFalse();
        await Assert.That(answers.ToString().Contains(marker, StringComparison.Ordinal)).IsFalse();
    }
}
