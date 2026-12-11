namespace Configurator.Presentation.Tests;

using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;

public sealed partial class DefinitionRootEditingTests
{
    [Test]
    public async Task ReusedCoordinatesCannotAuthorizeRetiredRootCompletion()
    {
        using var form = new DefinitionFormModel(NestedVariant().Preparation);
        form.SelectVariant(["provider"], 0);
        string original = form.GetEditorIdentity(["provider", "value"]);
        var release = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DefinitionImportResult> pending = form.ImportAsync("config", _ => release.Task);
        form.SelectVariant(["provider"], 1);
        form.SelectVariant(["provider"], 0);
        release.SetResult("""{"provider":{"kind":"first","value":91}}"""u8.ToArray());
        await Assert.That((await pending.WaitAsync(TimeSpan.FromSeconds(10))).Succeeded).IsFalse();
        await Assert.That(form.GetEditorIdentity(["provider", "value"])).IsNotEqualTo(original);
        await Assert.That(form.Snapshot().Values["provider"].TryGetProperty("value", out _)).IsFalse();
    }

    [Test]
    public async Task RetiredBranchCompletionCannotRestoreSecretsOrPreparedOutput()
    {
        using var form = new DefinitionFormModel(NestedVariant().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        form.SelectVariant(["provider"], 0);
        JsonObject supplied = JsonNode.Parse(form.Snapshot().Values["provider"].GetRawText())!.AsObject();
        supplied["password"] = "synthetic-retired-secret";
        form.SetValue(["provider"], JsonSerializer.SerializeToElement(supplied));
        using DefinitionArtifact artifact = DefinitionArtifactComposer.Compose(form.Definition, "config", form.Snapshot()).Artifact!;
        using DefinitionPreparedAdoption adoption = DefinitionPresentationOperation.Adopt(artifact);
        using PresentationOutcome outcome = await adoption.ExecuteAsync(CancellationToken.None);
        ReadOnlyMemory<byte> retiredBytes = outcome.Output;
        var completion = new TaskCompletionSource<PresentationOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var discarded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var presentation = new PresentationSession(new WeakReferenceMessenger());
        WorkspaceId.TryCreate("retired-root", out WorkspaceId id);
        using PresentationWorkspace workspace = presentation.CreateWorkspace(id, new HeldOperation(completion.Task));
        workspace.CompletionDiscarded += (_, _) => discarded.TrySetResult();
        form.InputChanged += (_, _) => { workspace.Deactivate(); workspace.Activate(); };
        workspace.Activate();
        Task execution = workspace.ExecuteAsync(Guid.NewGuid());
        using var document = form.OpenDocument();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DefinitionDocumentParseResult> pending = document.ParseAsync(_ =>
        {
            entered.SetResult();
            return release.Task;
        });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        string original = form.GetEditorIdentity(["provider", "value"]);
        form.SelectVariant(["provider"], 1);
        form.SelectVariant(["provider"], 0);
        form.SetSecretEntryEnabled(false);
        byte[] bytes = """{"answerContractVersion":"0.0.1","values":{"provider":{"kind":"first","value":91}},"omitted":[]}"""u8.ToArray();
        release.SetResult(bytes);
        completion.SetResult(outcome);
        await execution.WaitAsync(TimeSpan.FromSeconds(10));
        await discarded.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await workspace.WaitForPendingOperationsAsync().WaitAsync(TimeSpan.FromSeconds(10));
        using DefinitionDocumentParseResult parsed = await pending.WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.That(parsed.Succeeded).IsFalse();
        await Assert.That(bytes.All(value => value == 0)).IsTrue();
        await Assert.That(form.GetEditorIdentity(["provider", "value"])).IsNotEqualTo(original);
        await Assert.That(form.CopyGeneratedPassword()).IsNull();
        await Assert.That(form.Snapshot().Values["provider"].TryGetProperty("value", out _)).IsFalse();
        await Assert.That(form.Snapshot().Values["provider"].TryGetProperty("password", out _)).IsFalse();
        await Assert.That(workspace.Output.IsEmpty).IsTrue();
        await Assert.That(workspace.Result).IsNull();
        await Assert.That(retiredBytes.ToArray().All(value => value == 0)).IsTrue();
    }

    private sealed class HeldOperation(Task<PresentationOutcome> completion) : IPresentationOperation
    {
        public Task<PresentationOutcome> ExecuteAsync(CancellationToken cancellationToken) => completion;
    }
}
