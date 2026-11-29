namespace Configurator.Desktop.Tests;

using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Views;
using SukiUI.Controls;

public sealed class DesktopHostInteractionTests
{
    [Test]
    [NotInParallel]
    public async Task WindowShortcutsCannotPrepareWhileKeyboardHelpIsOpen()
    {
        var result = await DesktopHeadless.Session.Dispatch(() =>
        {
            using var shell = DesktopTestContext.Root();
            using var window = new MainWindow { DataContext = shell };
            window.Show();
            try
            {
                if (!shell.Loader.LoadDefinition(DesktopApplicationTests.Definition()))
                    throw new InvalidOperationException("The Help fixture did not load.");
                var form = shell.Workspace.Form!;
                long revision = form.InputRevision;
                shell.OpenShortcutsHelp();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                bool opened = shell.ShortcutsDialogOpen;
                var key = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Enter,
                    KeyModifiers = Avalonia.Application.Current!.PlatformSettings!.HotkeyConfiguration.CommandModifiers
                };
                window.RaiseEvent(key);
                bool shielded = shell.ShortcutsDialogOpen && shell.Navigation.IsSettings &&
                    shell.ReviewAndPrepareCommand.ExecutionTask is null;
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                return (opened, shielded, handled: key.Handled, dismissed: !shell.ShortcutsDialogOpen,
                    unchanged: form.InputRevision == revision && shell.Publisher.Preparation is null);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));

        await Assert.That(result.opened).IsTrue();
        await Assert.That(result.shielded).IsTrue();
        await Assert.That(result.handled).IsTrue();
        await Assert.That(result.dismissed).IsTrue();
        await Assert.That(result.unchanged).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task ReplacingTheShellRetiresHelpAndRejectsNotificationsFromThePreviousShell()
    {
        var result = await DesktopHeadless.Session.Dispatch(() =>
        {
            var oldMessenger = new WeakReferenceMessenger();
            var newMessenger = new WeakReferenceMessenger();
            using var previous = DesktopTestContext.Root(messenger: oldMessenger);
            using var current = DesktopTestContext.Root(messenger: newMessenger);
            using var window = new MainWindow { DataContext = previous, Width = 1280 };
            window.Show();
            try
            {
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                int queued = 0;
                var toastHost = window.Hosts.OfType<SukiToastHost>().Single();
                toastHost.Manager.OnToastQueued += (_, _) => queued++;
                previous.OpenShortcutsHelp();
                Dispatcher.UIThread.RunJobs();
                bool opened = previous.ShortcutsDialogOpen;

                window.DataContext = current;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                oldMessenger.Send(new StatusChangedMessage("validation-ready"));
                bool rejected = queued == 0 && !current.ShortcutsDialogOpen;
                newMessenger.Send(new StatusChangedMessage("validation-ready"));
                return (opened, retired: !previous.ShortcutsDialogOpen, rejected, currentAccepted: queued == 1);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));

        await Assert.That(result.opened).IsTrue();
        await Assert.That(result.retired).IsTrue();
        await Assert.That(result.rejected).IsTrue();
        await Assert.That(result.currentAccepted).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task EscapeClosesTheSingleDiagnosticsDockWithoutCancellingPreparedOutput()
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            using var window = new MainWindow { DataContext = shell };
            window.Show();
            try
            {
                if (!shell.Loader.LoadDefinition(DesktopApplicationTests.Definition()))
                    throw new InvalidOperationException("The Escape fixture did not load.");
                await shell.Publisher.PrepareSelectionAsync();
                var preparation = shell.Publisher.Preparation;
                long revision = shell.Workspace.Form!.InputRevision;
                shell.SelectInspectorTab();
                shell.SelectDocumentTab();
                shell.SelectInspectorTab();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                 bool opened = shell.Navigation.IsInspectorTabVisible && !shell.Navigation.IsDocumentTabVisible;

                void Escape()
                {
                    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    Dispatcher.UIThread.RunJobs();
                }

                Escape();
                 bool closed = !shell.Navigation.IsInspectorTabVisible && !shell.Navigation.IsEndDockOpen;
                return (opened, closed, preserved: preparation is not null &&
                    ReferenceEquals(preparation, shell.Publisher.Preparation) &&
                    shell.Workspace.Form.InputRevision == revision);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));

        await Assert.That(result.opened).IsTrue();
        await Assert.That(result.closed).IsTrue();
        await Assert.That(result.preserved).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task ToastsRejectUnknownOutcomesAndRetireWhenWindowNarrows()
    {
        var result = await DesktopHeadless.Session.Dispatch(() =>
        {
            var messenger = new WeakReferenceMessenger();
            using var shell = DesktopTestContext.Root(messenger: messenger);
            using var window = new MainWindow { DataContext = shell, Width = 1200 };
            window.Show();
            try
            {
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var host = window.Hosts.OfType<SukiToastHost>().Single();
                var toasts = new List<string?>();
                int live = 0, peak = 0;
                host.Manager.OnToastQueued += (_, args) =>
                {
                    toasts.Add(args.Toast.Title);
                    peak = Math.Max(peak, ++live);
                };
                host.Manager.OnToastDismissed += (_, _) => live--;
                host.Manager.OnAllToastsDismissed += (_, _) => live = 0;
                messenger.Send(new StatusChangedMessage("definition-loaded:synthetic-private-marker"));
                messenger.Send(new StatusChangedMessage("synthetic-private-marker"));
                bool rejected = toasts.Count == 0 && shell.StatusDisplay.Length == 0;
                for (int i = 0; i < 8; i++)
                {
                    messenger.Send(new StatusChangedMessage("validation-ready"));
                    messenger.Send(new StatusChangedMessage("definition-loaded"));
                }
                bool fixedTitles = toasts.All(title =>
                    title == shell.Workspace.Strings["StatusCodeValidationReady"] ||
                    title == shell.Workspace.Strings["StatusCodeDefinitionLoaded"]);
                window.Width = 600;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                bool cleared = live == 0;
                int previous = toasts.Count;
                messenger.Send(new StatusChangedMessage("validation-ready"));
                return (rejected, fixedTitles, peak, cleared, narrowUsesInlineOnly: toasts.Count == previous);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));

        await Assert.That(result.rejected).IsTrue();
        await Assert.That(result.fixedTitles).IsTrue();
        await Assert.That(result.peak).IsGreaterThan(0);
        await Assert.That(result.peak).IsLessThanOrEqualTo(3);
        await Assert.That(result.cleared).IsTrue();
        await Assert.That(result.narrowUsesInlineOnly).IsTrue();
    }
}
