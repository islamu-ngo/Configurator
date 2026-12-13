namespace Configurator.Desktop.Tests;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Configurator.Artifacts;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Windows;

internal sealed partial class DesktopCloseLifecycleTests
{
    [Test]
    public async Task CloseRetiresImportReviewButWaitsForItsPhysicalRead()
    {
        var supplied = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = DesktopTestContext.Root();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        var form = shell.Workspace.Form!;
        long revision = form.InputRevision;
        Task<bool> reviewing = shell.ImportReview.CompareAsync(_ => supplied.Task);
        Task settlement = shell.ActiveCompletion;
        Task<bool> closing = shell.RequestCloseAsync();
        byte[] input = """{"name":"retired-import"}"""u8.ToArray();
        try
        {
            await Assert.That(shell.IsBusy && shell.ImportReview.IsBusy).IsTrue();
            await Assert.That(settlement.IsCompleted || closing.IsCompleted).IsFalse();
            await Assert.That(shell.ImportReview.HasImportComparison).IsFalse();
        }
        finally { supplied.TrySetResult(input); }
        await Assert.That(await reviewing.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(await closing.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await settlement.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.IsBusy || shell.ImportReview.IsBusy).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.ImportComparison).IsNull();
        await Assert.That(input.All(value => value == 0)).IsTrue();
    }

    [Test]
    public async Task DeadlineKeepsUnknownWorkOwnedAndStayOpenWithdrawsOnlyCloseIntent()
    {
        var clock = new CloseClock();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = DesktopTestContext.Root(async (_, _, _) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            return ProtectedArtifactCommitResult.InstalledVerified();
        }, protectedOutputAvailable: true, timeProvider: clock);
        await PrepareAsync(shell).ConfigureAwait(continueOnCapturedContext: true);
        Task saving = shell.Publisher.SaveAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        using var decision = new CloseDecisionSignal(shell);
        Task<bool> closing = shell.RequestCloseAsync();
        try
        {
            await Assert.That(ReferenceEquals(objA: closing, objB: shell.RequestCloseAsync())).IsTrue();
            await Assert.That(clock.RequestedDueTime).IsEqualTo(TimeSpan.FromSeconds(2));
            clock.Advance(TimeSpan.FromMilliseconds(1999));
            await Assert.That(shell.CloseDecisionRequired).IsFalse();
            clock.Advance(TimeSpan.FromMilliseconds(1));
            await decision.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(closing.IsCompleted).IsFalse();
            await Assert.That(shell.CloseDecisionRequired && shell.IsClosing && shell.IsBusy).IsTrue();
            await Assert.That(shell.Publisher.CurrentPublication!.IsUnknown).IsTrue();
            await Assert.That(shell.Publisher.CanSave).IsFalse();
            shell.StayOpen();
            await Assert.That(await closing.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
            await Assert.That(shell.IsClosing || shell.CloseDecisionRequired || shell.IsCloseAuthorized).IsFalse();
            await Assert.That(shell.IsBusy).IsTrue();
        }
        finally { release.TrySetResult(); }
        await saving.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.IsCloseAuthorized).IsFalse();
        await Assert.That(shell.Workspace.Form).IsNotNull();
        await Assert.That(shell.Publisher.PublicationHistory.Single().Outcomes.Single().Result!.Succeeded).IsTrue();
        await Assert.That(await shell.RequestCloseAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DeliberateForceCloseRetainsPhysicalOwnerAndFencesLateCallbacks(bool fail)
    {
        var clock = new CloseClock();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ReadOnlyMemory<byte> borrowed = default;
        using var shell = DesktopTestContext.Root(async (_, bytes, _) =>
        {
            borrowed = bytes;
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            if (fail) throw new IOException("synthetic-private-exception");
            return ProtectedArtifactCommitResult.InstalledUnverified().WithCleanupFailure();
        }, protectedOutputAvailable: true, timeProvider: clock);
        await PrepareAsync(shell).ConfigureAwait(continueOnCapturedContext: true);
        Task saving = shell.Publisher.SaveAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        Task physical = shell.ActiveCompletion;
        using var decision = new CloseDecisionSignal(shell);
        Task<bool> closing = shell.RequestCloseAsync();
        try
        {
            shell.ForceClose();
            await Assert.That(closing.IsCompleted).IsFalse();
            clock.Advance(TimeSpan.FromSeconds(2));
            await decision.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            shell.ForceClose();
            await Assert.That(await closing.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
            shell.Dispose();
            shell.Dispose();
            await Assert.That(physical.IsCompleted).IsFalse();
            await Assert.That(borrowed.Span.SequenceEqual("NAME=Example service\n"u8)).IsTrue();
        }
        finally { release.TrySetResult(); }
        string status = shell.Status;
        await saving.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await physical.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.Status).IsEqualTo(status);
        await Assert.That(shell.Workspace.Form).IsNull();
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That(borrowed.ToArray().All(value => value == 0)).IsTrue();
        ProtectedArtifactPublicationReceipt receipt = shell.Publisher.PublicationHistory.Single();
        await Assert.That(receipt.IsSettled).IsTrue();
        await Assert.That(receipt.Failed).IsEqualTo(fail);
        await Assert.That(shell.Publisher.PublicationSummary).DoesNotContain("synthetic-private");
        if (!fail)
            await Assert.That(receipt.Outcomes.Single().Result!.InstallationEstablished).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SettlementAndDeadlineOrderingsAuthorizeOnlyOneActiveClose(bool deadlineFirst)
    {
        var clock = new CloseClock();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = DesktopTestContext.Root(async (_, _, _) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            return ProtectedArtifactCommitResult.InstalledVerified();
        }, protectedOutputAvailable: true, timeProvider: clock);
        await PrepareAsync(shell).ConfigureAwait(continueOnCapturedContext: true);
        Task saving = shell.Publisher.SaveAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        using var decision = new CloseDecisionSignal(shell);
        Task<bool> closing = shell.RequestCloseAsync();
        try
        {
            if (deadlineFirst)
            {
                clock.Advance(TimeSpan.FromSeconds(2));
                await decision.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            }
            release.TrySetResult();
            await saving.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            if (!deadlineFirst) clock.Advance(TimeSpan.FromSeconds(2));
            await Assert.That(await closing.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
            await Assert.That(shell.IsCloseAuthorized).IsTrue();
            await Assert.That(shell.CloseDecisionRequired).IsFalse();
            await Assert.That(shell.IsBusy).IsFalse();
        }
        finally { release.TrySetResult(); }
    }

    [Test]
    public async Task AWithdrawnCloseCannotAuthorizeItsReplacementIntent()
    {
        var clock = new CloseClock();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = DesktopTestContext.Root(async (_, _, _) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            return ProtectedArtifactCommitResult.InstalledVerified();
        }, protectedOutputAvailable: true, timeProvider: clock);
        await PrepareAsync(shell).ConfigureAwait(continueOnCapturedContext: true);
        Task saving = shell.Publisher.SaveAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        Task<bool> first = shell.RequestCloseAsync();
        shell.StayOpen();
        Task<bool> second = shell.RequestCloseAsync();
        try
        {
            await Assert.That(ReferenceEquals(objA: first, objB: second)).IsFalse();
            await Assert.That(await first.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
            await Assert.That(shell.IsClosing).IsTrue();
            release.TrySetResult();
            await saving.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(await second.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        }
        finally { release.TrySetResult(); }
    }

    private static async Task PrepareAsync(DesktopShellViewModel shell)
    {
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.ArtifactId = "environment";
        await Assert.That(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
    }

    internal sealed class CloseDecisionSignal : IDisposable
    {
        private readonly DesktopShellViewModel _shell;
        private readonly TaskCompletionSource _signal = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal CloseDecisionSignal(DesktopShellViewModel shell)
        {
            _shell = shell;
            _shell.PropertyChanged += Changed;
        }

        internal Task WaitAsync(TimeSpan timeout) => _signal.Task.WaitAsync(timeout);

        private void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (!_shell.CloseDecisionRequired) return;
            _shell.PropertyChanged -= Changed;
            _signal.TrySetResult();
        }

        public void Dispose() => _shell.PropertyChanged -= Changed;
    }

    internal sealed class CloseClock : TimeProvider
    {
        private readonly List<CloseTimer> _timers = [];
        internal TimeSpan RequestedDueTime { get; private set; }
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            RequestedDueTime = dueTime;
            var timer = new CloseTimer(callback, state, dueTime);
            _timers.Add(timer);
            return timer;
        }
        internal void Advance(TimeSpan elapsed)
        {
            foreach (CloseTimer timer in _timers.ToArray()) timer.Advance(elapsed);
        }

        private sealed class CloseTimer(TimerCallback callback, object? state, TimeSpan dueTime) : ITimer
        {
            private readonly object _gate = new();
            private TimeSpan _remaining = dueTime;
            private bool _disposed;
            public bool Change(TimeSpan due, TimeSpan period)
            {
                lock (_gate)
                {
                    if (_disposed) return false;
                    _remaining = due;
                    return true;
                }
            }
            internal void Advance(TimeSpan elapsed)
            {
                lock (_gate)
                {
                    if (_disposed || _remaining == Timeout.InfiniteTimeSpan) return;
                    _remaining -= elapsed;
                    if (_remaining > TimeSpan.Zero) return;
                    _remaining = Timeout.InfiniteTimeSpan;
                }
                callback(state);
            }
            public void Dispose() { lock (_gate) _disposed = true; }
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    [Test]
    [NotInParallel]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OrdinaryWindowCloseWaitsForPhysicalSettlement(bool fromSettings)
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var clock = new CloseClock();
            ReadOnlyMemory<byte> borrowed = default;
            using var shell = DesktopTestContext.Root(async (_, bytes, _) =>
            {
                borrowed = bytes;
                entered.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
                return ProtectedArtifactCommitResult.InstalledVerified();
            }, protectedOutputAvailable: true, timeProvider: clock);
            var window = new MainWindow { DataContext = shell };
            int closeCount = 0;
            window.Closed += (_, _) => { closeCount++; closed.TrySetResult(); };
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
                shell.Publisher.ArtifactId = "environment";
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                if (await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true) != DesktopPreparationOutcome.Prepared)
                    throw new InvalidOperationException("The close scenario did not prepare its synthetic output.");
                Task saving = shell.Publisher.SaveAsync();
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                if (fromSettings)
                    shell.Navigation.Layout.SettingsCommand.Execute(null);
                Task physical = shell.ActiveCompletion;
                var form = shell.Workspace.Form;
                using var decision = new CloseDecisionSignal(shell);
                window.Close();
                if (!window.IsVisible || closed.Task.IsCompleted || !shell.IsBusy || physical.IsCompleted)
                    throw new InvalidOperationException("The window closed or retired the held write before physical settlement.");
                bool borrowIntact = borrowed.Span.SequenceEqual("NAME=Example service\n"u8);
                window.Close();
                clock.Advance(TimeSpan.FromSeconds(2));
                await decision.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var stay = window.GetNamedControl<Avalonia.Controls.Button>("StayOpen");
                bool decisionReachable = stay.IsEffectivelyVisible && stay.IsFocused;
                bool stillPending = shell.Status != "save-complete" &&
                    ReferenceEquals(objA: physical, objB: shell.ActiveCompletion) && !physical.IsCompleted;
                shell.StayOpen();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                bool stayed = window.IsVisible && ReferenceEquals(objA: form, objB: shell.Workspace.Form) &&
                    ReferenceEquals(objA: physical, objB: shell.ActiveCompletion);
                window.Close();
                release.TrySetResult();
                await saving.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                return (borrowIntact, decisionReachable, stillPending, stayed,
                    closedOnce: closeCount == 1 && shell.Workspace.Form is null,
                    borrowCleared: borrowed.Span.IndexOfAnyExcept((byte)0) < 0);
            }
            finally
            {
                release.TrySetResult();
                await shell.ActiveCompletion.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                window.Close();
            }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(observed.borrowIntact).IsTrue();
        await Assert.That(observed.decisionReachable).IsTrue();
        await Assert.That(observed.stillPending).IsTrue();
        await Assert.That(observed.stayed).IsTrue();
        await Assert.That(observed.closedOnce).IsTrue();
        await Assert.That(observed.borrowCleared).IsTrue();
    }
}
