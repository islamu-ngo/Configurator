using System.Text;
using System.Text.Json;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Core.Tests.Definitions;

internal sealed class RecursiveConformanceTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task BundleCancellationAtEndOfSelectionPrecedesVariantDiagnostics(bool draft)
    {
        using Stream source = Resource("Conformance.RootVariant");
        using var bytes = new MemoryStream();
        await source.CopyToAsync(bytes).ConfigureAwait(continueOnCapturedContext: false);
        PreparationDefinition definition = DefinitionSourceCodec.ParseJson(bytes.ToArray()).Preparation;
        var answers = new AnswerSnapshot(1, new Dictionary<string, JsonElement>(StringComparer.Ordinal));
        using var cancellation = new CancellationTokenSource();

        await Assert.That(() =>
        {
            if (draft)
            {
                using var result = DefinitionDraftArtifactComposer.ComposeBundle(definition, Select(), answers, cancellation.Token);
            }
            else
            {
                using var result = DefinitionBundleComposer.Compose(definition, Select(), answers, cancellation.Token);
            }
        }).Throws<OperationCanceledException>();

        IEnumerable<string> Select()
        {
            yield return "config";
            cancellation.Cancel();
        }
    }

    [Test]
    public async Task LiteralRecursiveCorpusSpecifiesCompleteAndDraftOutput()
    {
        using Stream casesStream = Resource("Conformance.Cases");
        using JsonDocument cases = await JsonDocument.ParseAsync(casesStream).ConfigureAwait(continueOnCapturedContext: false);
        foreach (JsonElement item in cases.RootElement.GetProperty("cases").EnumerateArray())
        {
            string identity = item.GetProperty("id").GetString()!;
            using Stream definitionStream = Resource(item.GetProperty("definition").GetString() switch
            {
                "root-map" => "Conformance.RootMap",
                "root-variant" => "Conformance.RootVariant",
                "synthetic-library" => "Conformance.Library",
                _ => throw new InvalidDataException("Unknown conformance definition.")
            });
            using var bytes = new MemoryStream();
            await definitionStream.CopyToAsync(bytes).ConfigureAwait(continueOnCapturedContext: false);
            Definition definition = DefinitionSourceCodec.ParseJson(bytes.ToArray());
            var answers = new AnswerSnapshot(1,
                item.GetProperty("values").EnumerateObject().ToDictionary(
                    property => property.Name, property => property.Value.Clone(), StringComparer.Ordinal),
                item.GetProperty("omitted").EnumerateArray().Select(path => DefinitionPath.Parse(path.GetString()!)));
            await Assert.That(DefinitionValidator.Validate(definition.Preparation, answers).IsReady)
                .IsEqualTo(item.GetProperty("ready").GetBoolean()).Because(identity);
            DefinitionArtifactResult complete = DefinitionArtifactComposer.Compose(definition.Preparation, "config", answers);
            using DefinitionArtifact? artifact = complete.Artifact;
            string? expected = item.GetProperty("expectedJson").GetString();
            await Assert.That(complete.Succeeded).IsEqualTo(expected is not null).Because(identity);
            await Assert.That(artifact is null ? null : Encoding.UTF8.GetString(artifact.Bytes.Span))
                .IsEqualTo(expected).Because(identity);
            using DefinitionDraftArtifactResult draft = DefinitionDraftArtifactComposer.Compose(definition.Preparation, "config", answers);
            string? expectedDraft = item.GetProperty("expectedDraftJson").GetString();
            await Assert.That(draft.Succeeded).IsEqualTo(expectedDraft is not null).Because(identity);
            await Assert.That(draft.Artifact is null ? null : Encoding.UTF8.GetString(draft.Artifact.Bytes.Span))
                .IsEqualTo(expectedDraft).Because(identity);
        }
    }

    private static Stream Resource(string name) =>
        typeof(RecursiveConformanceTests).Assembly.GetManifestResourceStream(name)
        ?? throw new InvalidDataException("Missing conformance resource.");
}
