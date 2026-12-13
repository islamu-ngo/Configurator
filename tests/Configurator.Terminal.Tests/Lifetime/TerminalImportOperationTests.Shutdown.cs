namespace Configurator.Terminal.Tests;

using System.Text;
using global::Terminal.Gui.Input;

internal sealed partial class TerminalImportOperationTests
{
    [Test]
    public async Task OffOwnerSignalClearsBufferImmediatelyAndChangesModelOnlyOnOwner()
    {
        using var owner = new ControlledTerminalSynchronizationContext();
        Harness? harness = null;
        TerminalSignalScope? signals = null;
        var cleared = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await owner.InvokeAsync(() =>
            {
                harness = new Harness(owner, (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(ReadOnlyMemory<byte>.Empty));
                harness.Form.GetFieldEditor("token").Input.Text = "synthetic-private";
                harness.Secret.TryReplace("synthetic-private");
                harness.Form.InputChanged += (_, _) => cleared.TrySetResult(Environment.CurrentManagedThreadId);
                signals = new TerminalSignalScope(harness.Secret, harness.Window.RequestStopFromSignal);
            }).ConfigureAwait(continueOnCapturedContext: true);
            await Task.Run(() => { signals!.RequestStop(); signals.RequestStop(); }).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(harness!.Secret.Count).IsEqualTo(0);
            await Assert.That(await cleared.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(owner.OwnerThreadId);
        }
        finally
        {
            signals?.Dispose();
            await owner.InvokeAsync(() => harness?.Dispose()).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    [Test]
    public async Task CloseKeepsOwnerSessionRunningWhileCancelledReadDrains()
    {
        using var owner = new ControlledTerminalSynchronizationContext();
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Harness? harness = null;
        bool running = false;
        bool keyboardAccepted = true;
        try
        {
            await owner.InvokeAsync(() =>
            {
                harness = new Harness(owner, async (_, _) =>
                {
                    reached.TrySetResult();
                    await release.Task.ConfigureAwait(continueOnCapturedContext: false);
                    return Encoding.UTF8.GetBytes("{}");
                });
                harness.Begin();
                harness.Import();
            }).ConfigureAwait(continueOnCapturedContext: true);
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() =>
            {
                harness!.Button("Close").InvokeCommand(Command.Accept);
                running = harness.Window.IsRunning && !harness.Window.StopRequested;
                keyboardAccepted = harness.Window.HandleWorkbenchKey(Key.F7);
            }).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(running).IsTrue();
            await Assert.That(keyboardAccepted).IsFalse();
        }
        finally
        {
            release.TrySetResult();
            if (harness is not null) await harness.Window.ImportCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() => harness?.Dispose()).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CloseDeadlineDetachesUiWhileOwnedReadEventuallyClearsBytes(bool previousSave)
    {
        if (previousSave && !OperatingSystem.IsLinux()) return;
        string directory = Directory.CreateTempSubdirectory("terminal-close-import-").FullName;
        using var owner = new ControlledTerminalSynchronizationContext();
        var clock = new CloseClock();
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        byte[] bytes = Encoding.UTF8.GetBytes("""{"name":"late-answer","token":"synthetic-late-private"}""");
        Harness? harness = null;
        Task publication = Task.CompletedTask;
        try
        {
            await owner.InvokeAsync(() =>
            {
                harness = new Harness(owner, async (_, _) =>
                {
                    reached.TrySetResult();
                    await release.Task.ConfigureAwait(continueOnCapturedContext: false);
                    return bytes;
                }, clock, outputDirectory: directory);
                if (previousSave)
                {
                    harness.Form.GetFieldEditor("name").Input.Text = "sample";
                    harness.Form.GetFieldEditor("token").Input.Text = "synthetic-private";
                    harness.Operation.AdoptPreparation(harness.Operation.PrepareAsync().GetAwaiter().GetResult());
                    publication = harness.Operation.ExecuteAsync(CancellationToken.None);
                }
            }).ConfigureAwait(continueOnCapturedContext: true);
            await publication.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() =>
            {
                harness!.Window.PublicInput.Text = "sample";
                harness.Begin();
                harness.Import();
            }).ConfigureAwait(continueOnCapturedContext: true);
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() => harness!.Button("Close").InvokeCommand(Command.Accept)).ConfigureAwait(continueOnCapturedContext: true);
            clock.Advance(TimeSpan.FromMilliseconds(1999));
            bool stopped = true;
            await owner.InvokeAsync(() => stopped = harness!.Window.StopRequested).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(stopped).IsFalse();
            clock.Advance(TimeSpan.FromMilliseconds(1));
            await harness!.Window.ShutdownCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            string status = string.Empty;
            await owner.InvokeAsync(() =>
            {
                stopped = harness.Window.StopRequested;
                status = harness.Window.StatusText;
                harness.Window.Dispose();
            }).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(stopped).IsTrue();
            if (previousSave)
            {
                await Assert.That(status).Contains(TerminalStrings.Get("ShutdownUnknown"));
                await Assert.That(status).Contains("config: " + TerminalStrings.Get("OutputWritten"));
            }
            else await Assert.That(status).IsEqualTo(TerminalStrings.Get("ShutdownUnknown"));
            release.TrySetResult();
            await harness.Window.ImportCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(bytes.All(value => value == 0)).IsTrue();
        }
        finally
        {
            release.TrySetResult();
            if (harness is not null) await harness.Window.ImportCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() => harness?.Dispose()).ConfigureAwait(continueOnCapturedContext: true);
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task CloseDeadlineRetainsAttemptAndKnownWrittenPrefixBesideUnresolvedOutput()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Directory.CreateTempSubdirectory("terminal-close-receipt-").FullName;
        using var owner = new ControlledTerminalSynchronizationContext();
        var clock = new CloseClock();
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Harness? harness = null;
        Task? publication = null;
        try
        {
            await owner.InvokeAsync(() =>
            {
                harness = new Harness(owner, (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(ReadOnlyMemory<byte>.Empty),
                    clock, outputDirectory: directory, outcomeObserver: outcome =>
                    {
                        if (outcome.Result is not { InstallationEstablished: true }) return;
                        reached.TrySetResult();
                        release.Task.GetAwaiter().GetResult();
                    });
                harness.Window.PublicInput.Text = "sample";
                harness.Form.GetFieldEditor("token").Input.Text = "synthetic-private";
                harness.Operation.ArtifactId = "environment";
                harness.Operation.ToggleCurrentArtifact();
                harness.Window.Prepare();
                harness.Begin();
            }).ConfigureAwait(continueOnCapturedContext: true);
            await harness!.Window.PreparationCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            publication = Task.Run(() => harness!.Workspace.ExecuteAsync(Guid.CreateVersion7()));
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            Guid attempt = harness!.Operation.CurrentPublication!.AttemptId;
            await Assert.That(Directory.GetFiles(directory)).Count().IsEqualTo(1);
            await owner.InvokeAsync(() => harness.Button("Close").InvokeCommand(Command.Accept)).ConfigureAwait(continueOnCapturedContext: true);
            clock.Advance(TimeSpan.FromSeconds(2));
            await harness.Window.ShutdownCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            string status = string.Empty;
            await owner.InvokeAsync(() => status = harness.Window.StatusText).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(harness.Operation.IsPublishing).IsTrue();
            await Assert.That(harness.Operation.CurrentPublication!.IsUnknown).IsTrue();
            await Assert.That(status).Contains(attempt.ToString("N"));
            await Assert.That(status).Contains("config");
            await Assert.That(status).Contains(TerminalStrings.Get("OutputWritten"));
            await Assert.That(status).Contains("environment");
            await Assert.That(status).Contains(TerminalStrings.Get("PublicationUnknown"));
            await Assert.That(status).DoesNotContain(directory);
            await Assert.That(status).DoesNotContain("synthetic-private");
        }
        finally
        {
            release.TrySetResult();
            if (publication is not null) await publication.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            if (harness is not null) await harness.Workspace.WaitForPendingOperationsAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() => harness?.Dispose()).ConfigureAwait(continueOnCapturedContext: true);
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task QueuedImportAdmissionAfterDisposalCannotTouchFormOrView()
    {
        using var owner = new ControlledTerminalSynchronizationContext();
        var queued = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
        byte[] bytes = Encoding.UTF8.GetBytes("""{"name":"late-answer","token":"synthetic-late-private"}""");
        Harness? harness = null;
        int mutations = 0;
        try
        {
            await owner.InvokeAsync(() =>
            {
                harness = new Harness(owner, (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(bytes),
                    dispatch: action => queued.TrySetResult(action));
                harness.Import();
            }).ConfigureAwait(continueOnCapturedContext: true);
            Action pending = await queued.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() =>
            {
                harness!.Window.Dispose();
                harness.Form.InputChanged += (_, _) => mutations++;
                pending();
            }).ConfigureAwait(continueOnCapturedContext: true);
            await harness!.Window.ImportCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(mutations).IsEqualTo(0);
            await Assert.That(bytes.All(value => value == 0)).IsTrue();
        }
        finally { await owner.InvokeAsync(() => harness?.Dispose()).ConfigureAwait(continueOnCapturedContext: true); }
    }

    [Test]
    public async Task SaveCommandObservesUnexpectedWorkerFaultWithoutExposingExceptionText()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var owner = new ControlledTerminalSynchronizationContext();
        Harness? harness = null;
        try
        {
            await owner.InvokeAsync(() =>
            {
                harness = new Harness(owner, (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(ReadOnlyMemory<byte>.Empty),
                    beforePublication: _ => throw new InvalidOperationException("synthetic-private-path"));
                harness.Window.PublicInput.Text = "sample";
                harness.Form.GetFieldEditor("token").Input.Text = "synthetic-private";
                harness.Window.Prepare();
            }).ConfigureAwait(continueOnCapturedContext: true);
            await harness!.Window.PreparationCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() => harness.Button("SaveProtected").InvokeCommand(Command.Accept)).ConfigureAwait(continueOnCapturedContext: true);
            await harness!.Window.SaveCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            string status = string.Empty;
            await owner.InvokeAsync(() => status = harness.Window.StatusText).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(harness.Workspace.IsBusy).IsFalse();
            await Assert.That(status).Contains(TerminalStrings.Get("PublicationFailed"));
            await Assert.That(status).DoesNotContain("synthetic-private-path");
        }
        finally { await owner.InvokeAsync(() => harness?.Dispose()).ConfigureAwait(continueOnCapturedContext: true); }
    }

    [Test]
    public async Task CancellationCannotRetireReadOwnershipWhileOwnerAdmissionIsExecuting()
    {
        using var owner = new ControlledTerminalSynchronizationContext();
        var applying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        byte[] bytes = Encoding.UTF8.GetBytes("""{"name":"imported","token":"synthetic-private"}""");
        Harness? harness = null;
        try
        {
            await owner.InvokeAsync(() =>
            {
                harness = new Harness(owner, (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(bytes));
                harness.Form.InputChanged += (_, _) =>
                {
                    applying.TrySetResult();
                    release.Task.GetAwaiter().GetResult();
                };
                harness.Import();
            }).ConfigureAwait(continueOnCapturedContext: true);
            await applying.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Task.Run(() => harness!.Window.RequestStopFromSignal()).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(async () => await harness!.Window.ImportCompletion.WaitAsync(TimeSpan.FromMilliseconds(250)).ConfigureAwait(continueOnCapturedContext: true))
                .Throws<TimeoutException>();
            await Assert.That(harness!.Window.IsImportBusy).IsTrue();
        }
        finally
        {
            release.TrySetResult();
            if (harness is not null) await harness.Window.ImportCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() => harness?.Dispose()).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    [Test]
    public async Task FrameworkStopUsesTheSameBoundedReadDrainAsCloseButton()
    {
        using var owner = new ControlledTerminalSynchronizationContext();
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Harness? harness = null;
        Task? running = null;
        try
        {
            await owner.InvokeAsync(() =>
            {
                harness = new Harness(owner, async (_, _) =>
                {
                    reached.TrySetResult();
                    await release.Task.ConfigureAwait(continueOnCapturedContext: false);
                    return Encoding.UTF8.GetBytes("{}");
                }, nativeDispatch: true);
            }).ConfigureAwait(continueOnCapturedContext: true);
            running = owner.InvokeAsync(() => harness!.RunImport());
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            harness!.QueueFrameworkStop();
            await Assert.That(async () => await running.WaitAsync(TimeSpan.FromMilliseconds(250)).ConfigureAwait(continueOnCapturedContext: true)).Throws<TimeoutException>();
        }
        finally
        {
            if (running?.IsCompleted == true)
                await owner.InvokeAsync(() => harness?.Window.RequestStopFromSignal()).ConfigureAwait(continueOnCapturedContext: true);
            release.TrySetResult();
            if (harness is not null) await harness.Window.ImportCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            if (running is not null) await running.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await owner.InvokeAsync(() => harness?.Dispose()).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    private sealed class CloseClock : TimeProvider
    {
        private readonly List<CloseTimer> _timers = [];
        private TimeSpan _elapsed;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new CloseTimer(this, callback, state, _elapsed + dueTime);
            lock (_timers) _timers.Add(timer);
            return timer;
        }

        internal void Advance(TimeSpan elapsed)
        {
            CloseTimer[] due;
            lock (_timers)
            {
                _elapsed += elapsed;
                due = _timers.Where(timer => !timer.Disposed && timer.Due <= _elapsed).ToArray();
            }
            foreach (CloseTimer timer in due) timer.Fire();
        }

        private sealed class CloseTimer(CloseClock clock, TimerCallback callback, object? state, TimeSpan due) : ITimer
        {
            internal TimeSpan Due { get; private set; } = due;
            internal bool Disposed { get; private set; }
            internal void Fire() { Dispose(); callback(state); }
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (clock._timers)
                {
                    if (Disposed) return false;
                    Due = clock._elapsed + dueTime;
                    return true;
                }
            }
            public void Dispose() { lock (clock._timers) Disposed = true; }
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
}
