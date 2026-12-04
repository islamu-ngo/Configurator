namespace Configurator.Presentation.Tests;

using System.Text;
using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Core.Dotenv;

public sealed class EnvSchemaWorstBreakTests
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
        var ws = ((EnvSchemaWorkspaceOutcome.Opened)slot.Open(Encoding.UTF8.GetBytes(Source),
            EnvironmentDestinationDialect.Compose, DefinitionSessionPrivacy.BrowserNoSecrets,
            DefinitionProfile.Capabilities.ToHashSet(StringComparer.Ordinal))).Workspace;
        ws.Form.SetSecretEntryEnabled(true);
        ws.Form.SetValue(["CONTROL"], JsonSerializer.SerializeToElement(true));
        ws.Form.EditValue(["LABEL"], Canary);
        var receipt = await ws.PrepareAsync([ws.Form.Definition.Artifacts.Single().Id], false);
        await Assert.That(receipt?.Succeeded).IsEqualTo(true);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sink = new List<string>();
        var pending = ws.ExportAsync(receipt!, async (artifacts, token) =>
        {
            entered.SetResult(token);
            await gate.Task.WaitAsync(TimeSpan.FromSeconds(15), CancellationToken.None);
            token.ThrowIfCancellationRequested();
            sink.Add(Encoding.UTF8.GetString(artifacts.Single().Bytes.Span));
        }).AsTask();
        var finalToken = await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        ws.Form.SetSecretEntryEnabled(false);
        await Assert.That(finalToken.IsCancellationRequested).IsTrue();
        gate.SetResult();
        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(15))).IsFalse();
        await Assert.That(sink.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task HeldProtectedDerivationCannotPublishOrExportAfterLossOfAuthority(bool replace)
    {
        using var slot = new EnvSchemaWorkspaceAdmission();
        var bytes = Encoding.UTF8.GetBytes(Source);
        LocalEnvWorkspace Open() => ((EnvSchemaWorkspaceOutcome.Opened)slot.Open(bytes, EnvironmentDestinationDialect.DockerRun,
            DefinitionSessionPrivacy.BrowserNoSecrets, DefinitionProfile.Capabilities.ToHashSet(StringComparer.Ordinal))).Workspace;
        LocalEnvWorkspace first = Open();
        string[] ids = [first.Form.Definition.Artifacts.Single().Id];
        static void Supply(LocalEnvWorkspace ws)
        {
            ws.Form.SetSecretEntryEnabled(true);
            if (!ws.Form.SetValue(["CONTROL"], JsonSerializer.SerializeToElement(true)) ||
                !ws.Form.EditValue(["LABEL"], Canary)) throw new InvalidOperationException("fixture-not-admitted");
        }
        Supply(first);
        var earlier = await first.PrepareAsync(ids, false);
        await Assert.That(earlier?.Succeeded).IsEqualTo(true);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = first.PrepareAsync(ids, false, async _ =>
        {
            reached.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(15), CancellationToken.None);
        }).AsTask();
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var current = first;
        if (replace) current = Open();
        else current.Form.SetSecretEntryEnabled(false);
        release.SetResult();
        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(15))).IsNull();
        await Assert.That(await current.ExportAsync(earlier!, (_, _) => throw new InvalidOperationException())).IsFalse();
        await Assert.That(current.Form.Snapshot().Values.Count).IsEqualTo(0);
        await Assert.That(current.Form.CanUndo).IsFalse();
        await Assert.That(await current.PrepareAsync(ids, false)).IsNull();
        var lockedDraft = await current.PrepareAsync(ids, true);
        await Assert.That(lockedDraft?.Succeeded).IsEqualTo(false);
        string publicState = JsonSerializer.Serialize(new { current.Origin, lockedDraft, earlier });
        await Assert.That(publicState.Contains(Canary, StringComparison.OrdinalIgnoreCase)).IsFalse();
        Supply(current);
        var fresh = await current.PrepareAsync(ids, false);
        await Assert.That(fresh?.Succeeded).IsEqualTo(true);
        var sink = new List<string>();
        await Assert.That(await current.ExportAsync(fresh!, (artifacts, token) =>
        {
            token.ThrowIfCancellationRequested();
            sink.Add(Encoding.UTF8.GetString(artifacts.Single().Bytes.Span));
            return ValueTask.CompletedTask;
        })).IsTrue();
        await Assert.That(sink.Single().Contains("RESULT=SYNTHETIC-GUARD-CANARY\n", StringComparison.Ordinal)).IsTrue();
        await Assert.That(await current.ExportAsync(fresh!, (_, _) => throw new InvalidOperationException())).IsFalse();
    }
}
