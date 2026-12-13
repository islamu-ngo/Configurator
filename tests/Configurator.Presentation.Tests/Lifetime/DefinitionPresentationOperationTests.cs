namespace Configurator.Presentation.Tests;

using System.Text;
using System.Text.Json;
using Configurator.Core.Definitions;

internal sealed class DefinitionPresentationOperationTests
{
    [Test]
    public async Task ImportCommitsOneRevisionOnlyWhileOriginalFormIsCurrent()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        var pending = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DefinitionImportResult> import = form.ImportAsync("config", _ => pending.Task);
        form.Fields.Single().Text = "later-edit";
        pending.SetResult("""{"name":"private-import-marker"}"""u8.ToArray());

        DefinitionImportResult discarded = await import.ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(discarded.Succeeded).IsFalse();
        await Assert.That(form.Snapshot().Values["service.name"].GetString()).IsEqualTo("later-edit");
        await Assert.That(form.InputRevision).IsEqualTo(1);
        await Assert.That(discarded.ToString()).DoesNotContain("private-import-marker");

        form.ResetValue(["service.name"]);
        DefinitionImportResult applied = await form.ImportAsync("config",
            _ => Task.FromResult<ReadOnlyMemory<byte>>("""{"name":"private-import-marker"}"""u8.ToArray())).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(applied.Succeeded).IsTrue();
        await Assert.That(form.InputRevision).IsEqualTo(3);
        await Assert.That(form.Fields.Single().Text).IsEqualTo("private-import-marker");
    }

    [Test]
    public async Task CancelledOrDisposedFormNeverAppliesPendingImport()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        using var cancellation = new CancellationTokenSource();
        var pending = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DefinitionImportResult> import = form.ImportAsync("config", _ => pending.Task, cancellation.Token);
        await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
        pending.SetResult("""{"name":"private-import-marker"}"""u8.ToArray());
        await Assert.That((await import.ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsFalse();

        var replaced = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DefinitionImportResult> oldImport = form.ImportAsync("config", _ => replaced.Task);
        form.Dispose();
        replaced.SetResult("""{"name":"private-import-marker"}"""u8.ToArray());
        await Assert.That((await oldImport.ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsFalse();
    }

    [Test]
    public async Task CapturedAnswersRemainStableAfterCallerChangesItsDictionary()
    {
        Definition definition = Definition();
        using JsonDocument initial = JsonDocument.Parse("\"local-service\"");
        using JsonDocument changed = JsonDocument.Parse("\"changed-service\"");
        var values = new Dictionary<string, JsonElement>
        {
            ["service.name"] = initial.RootElement
        };
        var operation = new DefinitionPresentationOperation(
            definition.Preparation, "config", new AnswerSnapshot(7, values));
        values["service.name"] = changed.RootElement;

        using PresentationOutcome outcome = await operation.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        var metadata = (DefinitionPreparationMetadata)outcome.CoreResult;

        await Assert.That(metadata.Succeeded).IsTrue();
        await Assert.That(metadata.InputRevision).IsEqualTo(7);
        await Assert.That(metadata.Digest).IsEqualTo(Configurator.Core.ArtifactDigest.Compute(outcome.Output.Span));
        await Assert.That(Encoding.UTF8.GetString(outcome.Output.Span))
            .IsEqualTo("{\"name\":\"local-service\"}");
        await Assert.That(metadata.ToString().Contains("local-service", StringComparison.Ordinal))
            .IsFalse();
    }

    [Test]
    public async Task InvalidAnswersProduceDiagnosticsWithoutPreparedOutput()
    {
        var operation = new DefinitionPresentationOperation(
            Definition().Preparation, "config",
            new AnswerSnapshot(1, new Dictionary<string, JsonElement>()));

        using PresentationOutcome outcome = await operation.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        var metadata = (DefinitionPreparationMetadata)outcome.CoreResult;

        await Assert.That(metadata.Succeeded).IsFalse();
        await Assert.That(metadata.DiagnosticCodes.Count > 0).IsTrue();
        await Assert.That(outcome.Output.IsEmpty).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CancelledSingleArtifactPreparationNeverReturnsOutput(bool draft)
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
        var operation = new DefinitionPresentationOperation(Definition().Preparation, "config",
            new AnswerSnapshot(1, new Dictionary<string, JsonElement>()), draft);

        await Assert.That(async () => { await operation.ExecuteAsync(cancellation.Token).ConfigureAwait(continueOnCapturedContext: true); })
            .Throws<OperationCanceledException>();
    }

    private static Definition Definition() => DefinitionCodec.ParseJson(
        Encoding.UTF8.GetBytes("""
        {
          "schemaVersion": "0.0.1",
          "profile": "bounded-v0.0.1",
          "familyId": "e201806e-18ec-40ee-8540-f5d1fa742ce1",
          "revision": 1,
          "project": {"id":"example.service","publisher":"example","name":"Example service"},
          "applicationVersions": ["1.0"],
          "entryPoints": ["setup"],
          "locales": ["en"],
          "configuration": {
            "type":"object","additionalProperties":false,"required":["service.name"],
            "x-configurator":{"sensitivity":"public"},
            "properties": {
              "service.name":{"type":"string","title":"Service name","x-configurator":{"sensitivity":"public","detail":"standard"}}
            }
          },
          "artifacts": [
            {
              "id":"config","format":"json","fileName":"service.json",
              "targetUpdateMode":"create","restartRequirement":"process",
              "projection":{"op":"object","members":{"name":{"op":"copy","reference":{"scope":"root","path":"/service.name"}}}}
            }
          ],
          "requiredCapabilities":["projection.copy","projection.object","schema.object","schema.string"]
        }
        """));
}
