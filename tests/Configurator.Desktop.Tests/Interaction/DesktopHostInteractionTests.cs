namespace Configurator.Desktop.Tests;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Views.Panels;
using Configurator.Desktop.Views.Windows;
using SukiUI.Controls;

internal sealed class DesktopHostInteractionTests
{
    [Test]
    [NotInParallel]
    public async Task WindowShortcutsCannotPrepareWhileKeyboardHelpIsOpen()
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            using var window = new MainWindow { DataContext = shell };
            window.Show();
            try
            {
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true))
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
                bool shielded = shell.ShortcutsDialogOpen && shell.Navigation.Layout.IsSettings &&
                    shell.ReviewAndPrepareCommand.ExecutionTask is null;
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                return (opened, shielded, handled: key.Handled, dismissed: !shell.ShortcutsDialogOpen,
                    unchanged: form.InputRevision == revision && shell.Publisher.Preparation is null);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(continueOnCapturedContext: true);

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
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(continueOnCapturedContext: true);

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
            using var window = new MainWindow { DataContext = shell, Width = 600, Height = 540 };
            window.Show();
            try
            {
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The Escape fixture did not load.");
                await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
                var preparation = shell.Publisher.Preparation;
                long revision = shell.Workspace.Form!.InputRevision;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var invoker = window.GetNamedControl<Button>("ConfigureTools");
                bool invokedFromTools = invoker.Focus();
                window.KeyPress(Key.F2, RawInputModifiers.None, PhysicalKey.F2, null);
                window.KeyRelease(Key.F2, RawInputModifiers.None, PhysicalKey.F2, null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var inspectorTab = window.GetNamedControl<Button>("InspectorDockTab");
                bool shortcutOpened = shell.Navigation.Layout.IsOverlayEndDockVisible &&
                    shell.Navigation.Layout.IsInspectorTabVisible && inspectorTab.IsFocused;
                shell.SelectDocumentTab();
                shell.SelectInspectorTab();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                bool opened = shell.Navigation.Layout.IsOverlayEndDockVisible && shell.Navigation.Layout.IsInspectorTabVisible &&
                    !shell.Navigation.Layout.IsDocumentTabVisible;

                void Escape()
                {
                    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    Dispatcher.UIThread.RunJobs();
                }

                Escape();
                bool closed = !shell.Navigation.Layout.IsInspectorTabVisible && !shell.Navigation.Layout.IsEndDockOpen;
                return (shortcutOpened, opened, closed, focusRestored: invokedFromTools && invoker.IsFocused,
                    preserved: preparation is not null &&
                    ReferenceEquals(objA: preparation, objB: shell.Publisher.Preparation) &&
                    shell.Workspace.Form.InputRevision == revision);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.shortcutOpened).IsTrue();
        await Assert.That(result.opened).IsTrue();
        await Assert.That(result.closed).IsTrue();
        await Assert.That(result.focusRestored).IsTrue();
        await Assert.That(result.preserved).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task CompactDiagnosticsTraversalSkipsCoveredWorkspaceControls()
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            using var window = new MainWindow { DataContext = shell, Width = 600, Height = 540 };
            window.Show();
            try
            {
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The keyboard traversal fixture did not load.");
                shell.SelectDocumentTab();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var dock = window.GetNamedControl<Border>("EndDockPane");
                var body = window.GetNamedControl<SplitView>("WorkspaceSplitView");
                var footer = window.GetNamedControl<WorkspaceActionBar>("PersistentWorkspaceActions");
                var appearance = window.GetNamedControl<ComboBox>("Appearance");
                var close = window.GetNamedControl<Button>("CloseEndDockButton");
                var source = dock.GetVisualDescendants().OfType<TextBox>()
                    .Single(editor => editor.Name == "DocumentSourceTextBox");
                var visited = new HashSet<Control>();
                bool coveredReached = false;
                foreach (var modifiers in new[] { RawInputModifiers.None, RawInputModifiers.Shift })
                {
                    if (!window.GetNamedControl<Button>("DocumentDockTab").Focus(NavigationMethod.Tab))
                        throw new InvalidOperationException("The document tab could not receive keyboard focus.");
                    for (int index = 0; index < 32; index++)
                    {
                        window.KeyPress(Key.Tab, modifiers, PhysicalKey.Tab, null);
                        window.KeyRelease(Key.Tab, modifiers, PhysicalKey.Tab, null);
                        Dispatcher.UIThread.RunJobs();
                        if (window.FocusManager?.GetFocusedElement() is not Control focused) continue;
                        visited.Add(focused);
                        coveredReached |= ReferenceEquals(objA: focused, objB: appearance) ||
                            focused.GetVisualAncestors().Any(ancestor => ancestor == body || ancestor == footer);
                    }
                }
                return (overlay: shell.Navigation.Layout.IsOverlayEndDockVisible, coveredReached,
                    reachesClose: visited.Contains(close), reachesSource: visited.Contains(source));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.overlay).IsTrue();
        await Assert.That(result.coveredReached).IsFalse();
        await Assert.That(result.reachesClose).IsTrue();
        await Assert.That(result.reachesSource).IsTrue();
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
                    peak = Math.Max(val1: peak, val2: ++live);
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
                messenger.Send(new StatusChangedMessage("save-target-exists"));
                bool superseded = live == 0;
                messenger.Send(new StatusChangedMessage("definition-loaded"));
                bool visibleBeforeNarrowing = live == 1;
                window.Width = 600;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                bool cleared = live == 0;
                int previous = toasts.Count;
                messenger.Send(new StatusChangedMessage("validation-ready"));
                return (rejected, fixedTitles, peak, superseded, visibleBeforeNarrowing, cleared,
                    narrowUsesInlineOnly: toasts.Count == previous);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.rejected).IsTrue();
        await Assert.That(result.fixedTitles).IsTrue();
        await Assert.That(result.peak).IsGreaterThan(0);
        await Assert.That(result.peak).IsEqualTo(1);
        await Assert.That(result.superseded).IsTrue();
        await Assert.That(result.visibleBeforeNarrowing).IsTrue();
        await Assert.That(result.cleared).IsTrue();
        await Assert.That(result.narrowUsesInlineOnly).IsTrue();
    }
}
