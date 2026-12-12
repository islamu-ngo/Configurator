namespace Configurator.Terminal.Tests;

using System.Text;
using Configurator.Terminal;
using global::Terminal.Gui.Input;

internal sealed partial class TerminalImportOperationTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ImportCommandReturnsAndAnotherOwnerActionRunsWhileReadIsSuspended(bool blockedOpen)
    {
        using var owner = new ControlledTerminalSynchronizationContext();
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseOpen = new ManualResetEventSlim();
        Harness? harness = null;
        Task? command = null;
        try
        {
            await owner.InvokeAsync(() => harness = new Harness(owner, async (_, _) =>
            {
                reached.TrySetResult();
                // A native open can block synchronously before the reader yields its first task.
                if (blockedOpen)
                {
                    if (!releaseOpen.Wait(TimeSpan.FromSeconds(10), CancellationToken.None))
                        throw new TimeoutException("blocked-open-not-released");
                }
                else await release.Task.ConfigureAwait(continueOnCapturedContext: false);
                return Encoding.UTF8.GetBytes("""{"name":"imported","token":"synthetic-private"}""");
            })).ConfigureAwait(continueOnCapturedContext: true);
            command = owner.InvokeAsync(() => harness!.Import());
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await command.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() => harness!.Window.PublicInput.Text = "new-visible-draft")
                .WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally
        {
            if (command is { IsCompleted: false }) owner.RecoverBlockedCallbacks();
            releaseOpen.Set();
            release.TrySetResult();
            if (command is not null) await command.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            owner.ResumeOwnerDispatch();
            if (harness is not null) await harness.Window.ImportCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() => harness?.Dispose()).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    [Test]
    [Arguments("edit")]
    [Arguments("target")]
    [Arguments("path")]
    [Arguments("clear")]
    [Arguments("dispose")]
    public async Task LateReadCannotReplaceNewerEditorTargetOrLifetime(string invalidation)
    {
        using var owner = new ControlledTerminalSynchronizationContext();
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        byte[] bytes = Encoding.UTF8.GetBytes("""{"name":"late-answer","token":"synthetic-late-private"}""");
        Harness? harness = null;
        int reads = 0;
        string status = string.Empty;
        try
        {
            await owner.InvokeAsync(() => harness = new Harness(owner, async (_, _) =>
            {
                Interlocked.Increment(ref reads);
                reached.TrySetResult();
                await release.Task.ConfigureAwait(continueOnCapturedContext: false);
                return bytes;
            })).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() => harness!.Import()).ConfigureAwait(continueOnCapturedContext: true);
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() =>
            {
                switch (invalidation)
                {
                    case "edit": harness!.Window.PublicInput.Text = "uncommitted-new-answer"; break;
                    case "target": harness!.Button("Artifact").InvokeCommand(Command.Accept); break;
                    case "path": harness!.ImportPath.Text = "replacement.json"; break;
                    case "clear": harness!.Window.ClearPrivateState(); break;
                    case "dispose": harness!.Window.Dispose(); break;
                }
                if (invalidation != "dispose") harness!.Import();
                status = harness!.Window.StatusText;
            }).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(reads).IsEqualTo(1);
            release.TrySetResult();
            await harness!.Window.ImportCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() =>
            {
                if (invalidation == "dispose") return;
                if (harness.Form.Snapshot().Values.ContainsKey("token")) throw new InvalidOperationException("stale-import-applied");
                if (harness.Window.StatusText != status) throw new InvalidOperationException("stale-import-status");
            }).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(bytes.All(value => value == 0)).IsTrue();
        }
        finally
        {
            release.TrySetResult();
            if (harness is not null) await harness.Window.ImportCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() => harness?.Dispose()).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    [Test]
    public async Task SuccessfulImportAppliesOnOwnerAndClearsReadStorage()
    {
        using var owner = new ControlledTerminalSynchronizationContext();
        byte[] bytes = Encoding.UTF8.GetBytes("""{"name":"imported","token":"synthetic-private"}""");
        Harness? harness = null;
        int changedOn = 0;
        try
        {
            await owner.InvokeAsync(() =>
            {
                harness = new Harness(owner, (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(bytes));
                harness.Form.InputChanged += (_, _) => changedOn = Environment.CurrentManagedThreadId;
                harness.Import();
            }).ConfigureAwait(continueOnCapturedContext: true);
            await harness!.Window.ImportCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() =>
            {
                if (harness.Form.Snapshot().Values["name"].GetString() != "imported")
                    throw new InvalidOperationException("import-not-applied");
                if (harness.Window.StatusText != TerminalStrings.Get("ImportReady"))
                    throw new InvalidOperationException("import-status-missing");
            }).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(changedOn).IsEqualTo(owner.OwnerThreadId);
            await Assert.That(bytes.All(value => value == 0)).IsTrue();
        }
        finally { await owner.InvokeAsync(() => harness?.Dispose()).ConfigureAwait(continueOnCapturedContext: true); }
    }

    [Test]
    [Arguments("io")]
    [Arguments("permission")]
    [Arguments("oversize")]
    [Arguments("invalid")]
    public async Task RejectedReadLeavesAnswersAndDiagnosticsValueFree(string failure)
    {
        using var owner = new ControlledTerminalSynchronizationContext();
        byte[] bytes = failure == "oversize" ? new byte[4 * 1024 * 1024 + 1]
            : Encoding.UTF8.GetBytes("synthetic-private-invalid-content");
        Harness? harness = null;
        try
        {
            await owner.InvokeAsync(() =>
            {
                harness = new Harness(owner, (_, _) => failure switch
                {
                    "io" => throw new IOException("synthetic-private-path"),
                    "permission" => throw new UnauthorizedAccessException("synthetic-private-path"),
                    _ => Task.FromResult<ReadOnlyMemory<byte>>(bytes)
                });
                harness.Import();
            }).ConfigureAwait(continueOnCapturedContext: true);
            await harness!.Window.ImportCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            string status = string.Empty;
            await owner.InvokeAsync(() =>
            {
                status = harness.Window.StatusText;
                if (harness.Form.Snapshot().Values.ContainsKey("token")) throw new InvalidOperationException("rejected-import-applied");
            }).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(status).Contains(TerminalStrings.Get("ImportFailed"));
            await Assert.That(status).DoesNotContain("synthetic-private");
            if (failure is "oversize" or "invalid") await Assert.That(bytes.All(value => value == 0)).IsTrue();
        }
        finally { await owner.InvokeAsync(() => harness?.Dispose()).ConfigureAwait(continueOnCapturedContext: true); }
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task FillCommandReturnsDuringCooperativeAdoptionAndCloseDrainsIt(bool retained, bool close)
    {
        using var owner = new ControlledTerminalSynchronizationContext();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Harness? harness = null;
        bool suspend = !retained;
        int reads = 0;
        try
        {
            await owner.InvokeAsync(() =>
            {
                harness = new Harness(owner, (_, _) =>
                {
                    Interlocked.Increment(ref reads);
                    return Task.FromResult<ReadOnlyMemory<byte>>("""{"name":"filled-value"}"""u8.ToArray());
                }, new CloseClock(), cooperativeYield: async token =>
                {
                    if (!suspend || harness!.Form.ImportComparison is null) return;
                    entered.TrySetResult();
                    try { await release.Task.WaitAsync(token).ConfigureAwait(continueOnCapturedContext: true); }
                    finally
                    {
                        exiting.TrySetResult();
                        await cleanup.Task.ConfigureAwait(continueOnCapturedContext: true);
                    }
                });
                if (retained)
                {
                    harness.ImportPath.Text = "synthetic-import.json";
                    harness.Button("ImportSelected").InvokeCommand(Command.Accept);
                }
                else harness.Import();
            }).ConfigureAwait(continueOnCapturedContext: true);
            if (retained)
            {
                await harness!.Window.ImportCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
                await owner.InvokeAsync(() =>
                {
                    var report = harness.Form.ImportComparison;
                    if (report is null) throw new InvalidOperationException("comparison-not-retained");
                    suspend = true;
                    harness.Button("FillFields").InvokeCommand(Command.Accept);
                    if (!ReferenceEquals(objA: report, objB: harness.Form.ImportComparison))
                        throw new InvalidOperationException("fill-replaced-retained-report");
                    if (harness.Window.StatusText != TerminalStrings.Get("ImportAdopting"))
                        throw new InvalidOperationException("retained-adoption-status-not-shown");
                }).ConfigureAwait(continueOnCapturedContext: true);
            }
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() =>
            {
                if (!harness!.Window.IsImportBusy || harness.Window.ImportCompletion.IsCompleted ||
                    harness.Form.InputRevision != 0)
                    throw new InvalidOperationException("fill-command-did-not-return-during-adoption");
                if (close) harness.Window.RequestStopFromSignal();
                else release.TrySetResult();
            }).ConfigureAwait(continueOnCapturedContext: true);
            await exiting.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(harness!.Window.ImportCompletion.IsCompleted).IsFalse();
            if (close) await Assert.That(harness.Window.ShutdownCompletion.IsCompleted).IsFalse();
            cleanup.TrySetResult();
            await harness.Window.ImportCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            if (close) await harness.Window.ShutdownCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(reads).IsEqualTo(1);
            await owner.InvokeAsync(() =>
            {
                if (close)
                {
                    if (harness.Form.Snapshot().Values.Count != 0 || harness.Form.ImportComparison is not null)
                        throw new InvalidOperationException("closed-adoption-published");
                }
                else if (harness.Form.Snapshot().Values["name"].GetString() != "filled-value" ||
                    harness.Window.StatusText != TerminalStrings.Get("ImportReady"))
                    throw new InvalidOperationException("fill-did-not-settle-on-owner");
            }).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally
        {
            release.TrySetResult();
            cleanup.TrySetResult();
            if (harness is not null) await harness.Window.ImportCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() => harness?.Dispose()).ConfigureAwait(continueOnCapturedContext: true);
        }
    }
}
