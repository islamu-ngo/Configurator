namespace Configurator.Desktop.Tests;

using Avalonia.Headless;
using Avalonia.Threading;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Windows;

internal sealed partial class DesktopCloseLifecycleTests
{
    [Test]
    [NotInParallel]
    public async Task FailedCloseDeadlineKeepsWindowOpenAndDoesNotEscapeToDispatcher()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            var failure = new InvalidOperationException("synthetic-close-timer-private-detail");
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var supplied = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var reported = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var shell = DesktopTestContext.Root(timeProvider: new FailingCloseClock(failure));
            var window = new MainWindow { DataContext = shell };
            shell.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(DesktopShellViewModel.Status) && shell.Status == "close-failed")
                    reported.TrySetResult(result: true);
            };
            Dispatcher.UIThread.UnhandledException += ObserveEscapedFault;
            Task? review = null;
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
                review = shell.ImportReview.CompareAsync(_ =>
                {
                    entered.TrySetResult();
                    return supplied.Task;
                });
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                Task settlement = shell.ActiveCompletion;
                window.Close();
                return (contained: await reported.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true),
                    retained: window.IsVisible && !shell.IsCloseAuthorized && !settlement.IsCompleted,
                    settledIntent: !shell.IsClosing && !shell.CloseDecisionRequired,
                    display: shell.StatusDisplay);
            }
            finally
            {
                Dispatcher.UIThread.UnhandledException -= ObserveEscapedFault;
                supplied.TrySetResult("{}"u8.ToArray());
                if (review is not null) await review.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                window.Close();
            }

            void ObserveEscapedFault(object sender, DispatcherUnhandledExceptionEventArgs args)
            {
                if (!ReferenceEquals(objA: args.Exception, objB: failure)) return;
                args.Handled = true;
                reported.TrySetResult(result: false);
            }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(observed.contained).IsTrue().Because("the close fault must not escape to the dispatcher");
        await Assert.That(observed.retained && observed.settledIntent).IsTrue();
        await Assert.That(observed.display).DoesNotContain("synthetic-close-timer-private-detail");
    }

    private sealed class FailingCloseClock(Exception failure) : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            throw failure;
    }
}
