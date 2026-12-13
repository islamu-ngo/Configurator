namespace Configurator.Presentation.Tests;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;

internal sealed class DerivedValueWorstBreakTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    [Test]
    [Arguments(false, false, false)]
    [Arguments(true, false, false)]
    [Arguments(false, true, false)]
    [Arguments(true, true, false)]
    [Arguments(true, false, true)]
    public async Task HeldRestrictedPreparationHasNoAuthorityAfterRetirement(bool guard, bool reopen, bool implicitTarget)
    {
        JsonObject source = DerivedSuggestionPrivacyTests.Source();
        var fields = source["configuration"]!["properties"]!.AsObject();
        fields["gate"]!["x-configurator"]!["sensitivity"] = "secret";
        JsonObject metadata = fields["target"]!["x-configurator"]!.AsObject();
        if (implicitTarget) metadata.Remove("sensitivity");
        else metadata["sensitivity"] = "secret";
        source["configuration"]!["required"] = new JsonArray("target");
        // Only the guard reads the secret in the guarded row. In the other row the secret supplies data.
        JsonObject argument = new()
        {
            ["op"] = "ref",
            ["reference"] = new JsonObject
            {
                ["scope"] = "root",
                ["path"] = guard ? "/label" : "/gate"
            }
        };
        JsonObject suggestion = new() { ["expression"] = new JsonObject { ["op"] = "upper", ["operands"] = new JsonArray(argument) } };
        if (guard) suggestion["when"] = JsonNode.Parse("""{"op":"exists","reference":{"scope":"root","path":"/gate"}}""");
        metadata["suggestedFrom"] = suggestion;
        JsonObject projection = JsonNode.Parse("""
            {"op":"object","members":{"lamp":{"op":"derive","expression":{"op":"concat","operands":[
             {"op":"literal","value":"lamp-"},{"op":"ref","reference":{"scope":"root","path":"/target"}}]}}}}
            """)!.AsObject();
        if (guard) projection["when"] = suggestion["when"]!.DeepClone();
        source["outputs"]!["card.json"]!["projection"] = projection;
        Definition definition = DerivedSuggestionPrivacyTests.Compile(source);
        using var a = new DefinitionFormModel(definition.Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        a.EditValue(["label"], "green-lamp");
        a.EditValue(["gate"], "c41-synthetic-input");
        var review = a.ReviewSuggestion(DefinitionPath.Parse("/target"));
        var candidate = review.Candidates.Single();
        await Assert.That(a.ReadTransferPreview(review, candidate.Id)).IsNull();
        await Assert.That(a.ApplyTransfer(review, [candidate.Id]).Succeeded).IsTrue();
        AnswerSnapshot answers = a.Snapshot();
        string expected = guard ? """{"lamp":"lamp-GREEN-LAMP"}""" : """{"lamp":"lamp-C41-SYNTHETIC-INPUT"}""";
        using var session = new PresentationSession(new WeakReferenceMessenger());
        WorkspaceId.TryCreate(Guid.NewGuid().ToString("N"), out var currentId);
        using (var positive = session.CreateWorkspace(currentId,
            new DefinitionPresentationOperation(definition.Preparation, "card", answers)))
        {
            await positive.ExecuteAsync(Guid.NewGuid()).WaitAsync(Limit).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(positive.Result is DefinitionPreparationMetadata { Succeeded: true }).IsTrue();
            await Assert.That(positive.Output.Span.SequenceEqual(Encoding.UTF8.GetBytes(expected))).IsTrue();
        }

        var held = new HeldPrepared(new DefinitionPresentationOperation(definition.Preparation, "card", answers));
        WorkspaceId.TryCreate(Guid.NewGuid().ToString("N"), out var idA);
        using var workspace = session.CreateWorkspace(idA, held);
        Task running = workspace.ExecuteAsync(Guid.NewGuid());
        ReadOnlyMemory<byte> owned = await held.Prepared.Task.WaitAsync(Limit).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            await Assert.That(owned.Span.SequenceEqual(Encoding.UTF8.GetBytes(expected))).IsTrue();
            await Assert.That(workspace.Output.IsEmpty).IsTrue();
            var receipt = a.CaptureOutputExportContext(a.InputRevision, ["card"]);
            // Exercise the two owners' actual lifecycle entry points. This is a layer control,
            // not a claim that a form event alone deactivates an arbitrary workspace.
            if (reopen) { a.Dispose(); workspace.Dispose(); }
            else { a.SetSecretEntryEnabled(enabled: false); workspace.Deactivate(); }
            Definition? reopened = reopen ? DefinitionCodec.ParseJson(definition.CanonicalBytes) : null;
            using var b = reopened is not null ? new DefinitionFormModel(reopened.Preparation,
                DefinitionSessionPrivacy.BrowserNoSecrets) : null;
            DefinitionFormModel live = b ?? a;
            WorkspaceId.TryCreate(Guid.NewGuid().ToString("N"), out var idB);
            using var replacement = b is null ? null : session.CreateWorkspace(idB,
                new DefinitionPresentationOperation(b.Definition, "card", b.Snapshot()));
            if (replacement is not null)
            {
                replacement.Activate();
                await Assert.That(replacement.WorkspaceId == workspace.WorkspaceId).IsFalse();
                await Assert.That(reopened!.Digest).IsEqualTo(definition.Digest);
            }
            string before = JsonSerializer.Serialize(live.OutputWorkflow);
            held.Release.TrySetResult();
            await running.WaitAsync(Limit).ConfigureAwait(continueOnCapturedContext: true);
            await workspace.WaitForPendingOperationsAsync().WaitAsync(Limit).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(workspace.Output.IsEmpty && workspace.Result is null).IsTrue();
            if (replacement is not null)
                await Assert.That(replacement.Output.IsEmpty && replacement.Result is null && !replacement.IsBusy).IsTrue();
            await Assert.That(owned.Span.IndexOfAnyExcept((byte)0) < 0).IsTrue();
            await Assert.That(live.SessionPrivacy).IsEqualTo(DefinitionSessionPrivacy.BrowserNoSecrets);
            await Assert.That(live.RecordOutputExport(receipt, ["card"], DefinitionOutputDeliveryKind.DownloadRequested)).IsFalse();
            await Assert.That(JsonSerializer.Serialize(live.OutputWorkflow)).IsEqualTo(before);
            AnswerSnapshot now = live.Snapshot();
            await Assert.That(now.Values.ContainsKey("gate") || now.Values.ContainsKey("target")).IsFalse();
            await Assert.That(live.ReviewSuggestion(DefinitionPath.Parse("/target")).Candidates.Count).IsEqualTo(0);
            var refused = DefinitionArtifactComposer.Compose(live.Definition, "card", now);
            using var unexpected = refused.Artifact;
            await Assert.That(unexpected is null && !refused.Succeeded).IsTrue();
            await Assert.That(refused.Diagnostics.Any(d => d.Code == "value-required")).IsTrue();
            string diagnosticView = JsonSerializer.Serialize(refused.Diagnostics);
            await Assert.That(diagnosticView.Contains("c41-synthetic-input", StringComparison.Ordinal)
                || diagnosticView.Contains("green-lamp", StringComparison.Ordinal)).IsFalse();
            using var draft = DefinitionDraftArtifactComposer.Compose(live.Definition, "card", now);
            await Assert.That(draft.Artifact is null && draft.Completions.Count == 0).IsTrue();
            await Assert.That(draft.Diagnostics.Single().Code).IsEqualTo("draft-dependency-unresolved");
        }
        finally { held.Release.TrySetResult(); }
    }

    private sealed class HeldPrepared(IPresentationOperation inner) : IPresentationOperation
    {
        internal TaskCompletionSource<ReadOnlyMemory<byte>> Prepared { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<PresentationOutcome> ExecuteAsync(CancellationToken cancellationToken)
        {
            PresentationOutcome result = await inner.ExecuteAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            Prepared.SetResult(result.Output);
            await Release.Task.ConfigureAwait(continueOnCapturedContext: true); // Intentional noncooperating completed worker; no change to publication checks.
            return result;
        }
    }
}
