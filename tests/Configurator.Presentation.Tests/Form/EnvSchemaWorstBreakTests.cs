namespace Configurator.Presentation.Tests;

using System.Text;
using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Core.Dotenv;

internal sealed class EnvSchemaWorstBreakTests
{
    private const string Source = """
        # @defaultRequired=false
        # ---
        # @type=boolean
        CONTROL=
        LABEL=
        # @when(eq($CONTROL,true))
        RESULT=upper($LABEL)
        """;
    private const string Canary = "synthetic-guard-canary";

    [Test]
    public async Task RevocationWhileExportAwaitsItsFinalSinkInvalidatesDeliveryBeforeReturning()
    {
        using var slot = new EnvSchemaWorkspaceAdmission();
        var ws = ((EnvSchemaWorkspaceOpened)slot.Open(Encoding.UTF8.GetBytes(Source),
            EnvironmentDestinationDialect.Compose, DefinitionSessionPrivacy.BrowserNoSecrets,
            DefinitionProfile.Capabilities.ToHashSet(StringComparer.Ordinal))).Workspace;
        ws.Form.SetSecretEntryEnabled(enabled: true);
        ws.Form.SetValue(["CONTROL"], JsonSerializer.SerializeToElement(value: true));
        ws.Form.EditValue(["LABEL"], Canary);
        var receipt = await ws.PrepareAsync([ws.Form.Definition.Artifacts.Single().Id], draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(receipt?.Succeeded).IsEqualTo(expected: true);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sink = new List<string>();
        var pending = ws.ExportAsync(receipt!, async (artifacts, token) =>
        {
            entered.SetResult(token);
            await gate.Task.WaitAsync(TimeSpan.FromSeconds(15), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            token.ThrowIfCancellationRequested();
            sink.Add(Encoding.UTF8.GetString(artifacts.Single().Bytes.Span));
        }).AsTask();
        var finalToken = await entered.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(continueOnCapturedContext: true);
        ws.Form.SetSecretEntryEnabled(enabled: false);
        await Assert.That(finalToken.IsCancellationRequested).IsTrue();
        gate.SetResult();
        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(sink.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task HeldProtectedDerivationCannotPublishOrExportAfterLossOfAuthority(bool replace)
    {
        using var slot = new EnvSchemaWorkspaceAdmission();
        var bytes = Encoding.UTF8.GetBytes(Source);
        LocalEnvWorkspace Open() => ((EnvSchemaWorkspaceOpened)slot.Open(bytes, EnvironmentDestinationDialect.DockerRun,
            DefinitionSessionPrivacy.BrowserNoSecrets, DefinitionProfile.Capabilities.ToHashSet(StringComparer.Ordinal))).Workspace;
        LocalEnvWorkspace first = Open();
        string[] ids = [first.Form.Definition.Artifacts.Single().Id];
        static void Supply(LocalEnvWorkspace ws)
        {
            ws.Form.SetSecretEntryEnabled(enabled: true);
            if (!ws.Form.SetValue(["CONTROL"], JsonSerializer.SerializeToElement(value: true)) ||
                !ws.Form.EditValue(["LABEL"], Canary)) throw new InvalidOperationException("fixture-not-admitted");
        }
        Supply(first);
        var earlier = await first.PrepareAsync(ids, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(earlier?.Succeeded).IsEqualTo(expected: true);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = first.PrepareAsync(ids, draft: false, async _ =>
        {
            reached.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(15), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        }).AsTask();
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(continueOnCapturedContext: true);
        var current = first;
        if (replace) current = Open();
        else current.Form.SetSecretEntryEnabled(enabled: false);
        release.SetResult();
        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(continueOnCapturedContext: true)).IsNull();
        await Assert.That(await current.ExportAsync(earlier!, (_, _) => throw new InvalidOperationException()).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(current.Form.Snapshot().Values.Count).IsEqualTo(0);
        await Assert.That(current.Form.CanUndo).IsFalse();
        await Assert.That(await current.PrepareAsync(ids, draft: false).ConfigureAwait(continueOnCapturedContext: true)).IsNull();
        var lockedDraft = await current.PrepareAsync(ids, draft: true).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(lockedDraft?.Succeeded).IsEqualTo(expected: false);
        string publicState = JsonSerializer.Serialize(new { current.Origin, lockedDraft, earlier });
        await Assert.That(publicState.Contains(Canary, StringComparison.OrdinalIgnoreCase)).IsFalse();
        Supply(current);
        var fresh = await current.PrepareAsync(ids, draft: false).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(fresh?.Succeeded).IsEqualTo(expected: true);
        var sink = new List<string>();
        await Assert.That(await current.ExportAsync(fresh!, (artifacts, token) =>
        {
            token.ThrowIfCancellationRequested();
            sink.Add(Encoding.UTF8.GetString(artifacts.Single().Bytes.Span));
            return ValueTask.CompletedTask;
        }).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(sink.Single().Contains("RESULT=SYNTHETIC-GUARD-CANARY\n", StringComparison.Ordinal)).IsTrue();
        await Assert.That(await current.ExportAsync(fresh!, (_, _) => throw new InvalidOperationException()).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
    }
}
