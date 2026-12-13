namespace Configurator.Presentation.Tests;

using System.Text.Json;
using Configurator.Core.Definitions;

internal sealed partial class DefinitionDocumentEditingTests
{
    [Test]
    [Arguments(DefinitionSessionPrivacy.BrowserNoSecrets, false)]
    [Arguments(DefinitionSessionPrivacy.BrowserSecretsEnabled, true)]
    [Arguments(DefinitionSessionPrivacy.NativeComplete, true)]
    public async Task AcquisitionRequiresRealWorkspacePolicy(DefinitionSessionPrivacy privacy, bool allowed)
    {
        using var form = new DefinitionFormModel(Definition().Preparation, privacy);
        using var session = form.OpenDocument();
        bool read = false;
        using var parsed = await session.ParseAsync(_ =>
        {
            read = true;
            return Task.FromResult(Envelope("""{"text":"ok"}"""));
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(read).IsEqualTo(allowed);
        await Assert.That(parsed.Succeeded).IsEqualTo(allowed);
        await Assert.That(session.Coverage.Count > 0).IsTrue();
        if (!allowed) await Assert.That(() => session.ReadSource()).Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments("edit")]
    [Arguments("revoke")]
    [Arguments("replace")]
    [Arguments("dispose")]
    [Arguments("text")]
    [Arguments("session")]
    [Arguments("cancel")]
    public async Task PendingAcquisitionCannotPublishAfterRetirement(string action)
    {
        using var form = new DefinitionFormModel(Definition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        using var session = form.OpenDocument();
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DefinitionDocumentParseResult> pending = session.ParseAsync(_ =>
        {
            entered.SetResult();
            return release.Task;
        }, cancellationToken: cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        switch (action)
        {
            case "edit": form.SetValue(["text"], JsonSerializer.SerializeToElement("newer")); break;
            case "revoke": form.SetSecretEntryEnabled(enabled: false); break;
            case "replace": form.OpenDocument().Dispose(); break;
            case "dispose": form.Dispose(); break;
            case "text": session.InvalidateText(); break;
            case "session": session.Dispose(); break;
            default: await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true); break;
        }
        byte[] bytes = Envelope("""{"text":"late"}""");
        release.SetResult(bytes);
        using var parsed = await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(parsed.Succeeded).IsFalse();
        await Assert.That(bytes.All(value => value == 0)).IsTrue();
        if (action == "edit") await Assert.That(form.Snapshot().Values["text"].GetString()).IsEqualTo("newer");
    }

    [Test]
    [Arguments("text")]
    [Arguments("edit")]
    [Arguments("revoke")]
    [Arguments("replace")]
    [Arguments("dispose")]
    [Arguments("candidate")]
    [Arguments("cancel")]
    public async Task RetiredCandidateCannotApplyOrRebase(string action)
    {
        using var form = new DefinitionFormModel(Definition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        using var session = form.OpenDocument();
        using var result = session.Parse(Envelope("""{"text":"candidate"}"""));
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DefinitionDocumentApplyResult> pending = Task.Run(async () =>
        {
            entered.SetResult();
            await release.Task.ConfigureAwait(continueOnCapturedContext: true);
            return session.Apply(result.Candidate!, cancellation.Token);
        });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        switch (action)
        {
            case "text": session.InvalidateText(); break;
            case "edit": form.SetValue(["text"], JsonSerializer.SerializeToElement("newer")); break;
            case "revoke": form.SetSecretEntryEnabled(enabled: false); break;
            case "replace": form.OpenDocument(DefinitionDocumentRepresentation.Environment, "env").Dispose(); break;
            case "dispose": form.Dispose(); break;
            case "candidate": result.Dispose(); break;
            default: await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true); break;
        }
        long revision = form.InputRevision;
        release.SetResult();
        DefinitionDocumentApplyResult applied = await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(applied.Succeeded).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        if (action == "cancel") await Assert.That(session.Apply(result.Candidate!).Succeeded).IsFalse();
        if (action == "edit") await Assert.That(form.Snapshot().Values["text"].GetString()).IsEqualTo("newer");
    }

    [Test]
    public async Task OriginalParseCancellationRetiresCandidateEvenWithoutApplyToken()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        using var session = form.OpenDocument();
        using var cancellation = new CancellationTokenSource();
        using var parsed = session.Parse(Envelope("""{"text":"candidate"}"""), cancellationToken: cancellation.Token);
        await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(session.Apply(parsed.Candidate!).Succeeded).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(0);
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
    }

    [Test]
    public async Task NewParseRetiresPriorCandidateAndCopiesCallerMemory()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        using var session = form.OpenDocument();
        byte[] source = Envelope("""{"text":"first"}""");
        using var first = session.Parse(source);
        Array.Fill(source, (byte)'x');
        using var second = session.Parse(Envelope("""{"text":"second"}"""));
        await Assert.That(session.Apply(first.Candidate!).Succeeded).IsFalse();
        await Assert.That(session.Apply(second.Candidate!).Succeeded).IsTrue();
        await Assert.That(form.Snapshot().Values["text"].GetString()).IsEqualTo("second");
        second.Dispose();
        await Assert.That(form.Snapshot().Values["text"].GetString()).IsEqualTo("second");
    }

    [Test]
    public async Task CandidateHasNoCallerMutableAnswerStorage()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        using var session = form.OpenDocument();
        byte[] bytes = Envelope("""{"text":"captured"}""");
        using var parsed = session.Parse(bytes);
        Array.Fill(bytes, (byte)'x');
        await Assert.That(session.Apply(parsed.Candidate!).Succeeded).IsTrue();
        await Assert.That(form.Snapshot().Values["text"].GetString()).IsEqualTo("captured");
    }

    [Test]
    public async Task PendingOlderReadCannotReplaceNewerParsedCandidate()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        using var session = form.OpenDocument();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<DefinitionDocumentParseResult> pending = session.ParseAsync(_ =>
        {
            entered.SetResult();
            return release.Task;
        });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        using var current = session.Parse(Envelope("""{"text":"current"}"""));
        release.SetResult(Envelope("""{"text":"stale"}"""));
        using var old = await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(old.Succeeded).IsFalse();
        await Assert.That(session.Apply(current.Candidate!).Succeeded).IsTrue();
        await Assert.That(form.Snapshot().Values["text"].GetString()).IsEqualTo("current");
    }

    [Test]
    [Arguments("edit")]
    [Arguments("text")]
    [Arguments("revoke")]
    [Arguments("replace")]
    [Arguments("dispose")]
    public async Task CompletedParseCannotPublishAfterAQueuedLifecycleChange(string action)
    {
        using var form = new DefinitionFormModel(Definition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        using var session = form.OpenDocument();
        var parsed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        byte[] bytes = Envelope("""{"text":"parsed"}""");
        Task<DefinitionDocumentParseResult> pending = session.ParseAsync(_ => Task.FromResult(bytes),
            cooperativeYield: _ =>
            {
                parsed.SetResult();
                return new ValueTask(release.Task);
            });
        await parsed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(bytes.All(value => value == 0)).IsTrue();
        switch (action)
        {
            case "edit": form.SetValue(["text"], JsonSerializer.SerializeToElement("newer")); break;
            case "text": session.InvalidateText(); break;
            case "revoke": form.SetSecretEntryEnabled(enabled: false); break;
            case "replace": form.OpenDocument().Dispose(); break;
            default: form.Dispose(); break;
        }
        long revision = form.InputRevision;
        release.SetResult();
        using var result = await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Candidate).IsNull();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        if (action == "edit") await Assert.That(form.Snapshot().Values["text"].GetString()).IsEqualTo("newer");
    }

    [Test]
    public async Task FailedReadReturnsOnlySafeDiagnostic()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        using var session = form.OpenDocument();
        using var result = await session.ParseAsync(_ => throw new IOException("synthetic-private-path")).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Diagnostics.Single().Code).IsEqualTo("document-read-failed");
        await Assert.That(JsonSerializer.Serialize(result)).DoesNotContain("synthetic-private-path");
        await Assert.That(form.InputRevision).IsEqualTo(0);
    }

    [Test]
    public async Task FailedYieldRetiresParsedCandidateWithoutPublishingItsAnswers()
    {
        using var form = new DefinitionFormModel(Definition().Preparation);
        using var session = form.OpenDocument();
        byte[] source = Envelope("""{"text":"private-candidate"}""");
        using var result = await session.ParseAsync(_ => Task.FromResult(source),
            cooperativeYield: _ => throw new InvalidOperationException("private-candidate"))
            .ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.Diagnostics.Single().Code).IsEqualTo("document-parse-failed");
        await Assert.That(result.Candidate).IsNull();
        await Assert.That(source.All(value => value == 0)).IsTrue();
        await Assert.That(JsonSerializer.Serialize(result)).DoesNotContain("private-candidate");
        await Assert.That(form.InputRevision).IsEqualTo(0);
    }
}
