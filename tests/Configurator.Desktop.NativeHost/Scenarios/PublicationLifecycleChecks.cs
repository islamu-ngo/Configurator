namespace Configurator.Desktop.NativeHost;

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core.Artifacts;
using Configurator.Desktop.Composition;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Platform.Storage;
using Configurator.Desktop.Platform.Threading;
using Configurator.Desktop.ViewModels.Editors;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Windows;

internal static partial class Program
{
    private static async Task CloseLifecycleAsync()
    {
        string largeName = new('x', 65536);
        byte[] expected = System.Text.Encoding.UTF8.GetBytes("{\"name\":\"" + largeName + "\"}");
        foreach (string check in new[] { "D15-close-drain-settles", "D16-close-deadline-unknown", "D17-close-stay-force" })
            await CheckCloseLifecycleAsync(check: check, largeName: largeName, expected).ConfigureAwait(continueOnCapturedContext: true);
    }

    private static async Task CheckCloseLifecycleAsync(string check, string largeName, byte[] expected)
    {
        _currentCheck = check;
        _currentStep = "close-drain";
        var clock = new NativeCloseClock();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ReadOnlyMemory<byte> borrowed = default;
        using var shell = PublicationShell(async (_, bytes, _) =>
        {
            borrowed = bytes;
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            return ProtectedArtifactCommitResult.InstalledVerified();
        }, clock);
        MainWindow? window = null;
        int closeCount = 0;
        try
        {
            window = new MainWindow();
            window.DataContext = shell;
            window.Closed += (_, _) => { Interlocked.Increment(ref closeCount); closed.TrySetResult(); };
            window.Show();
            Require(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(NativeDefinition()).ConfigureAwait(continueOnCapturedContext: true), "close-definition");
            Require(shell.Workspace.Form!.SelectLocale(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName),
                "close-workspace-locale");
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Input<TextBox>(window, "Service name").Text = largeName;
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Select(window, shell, "config");
            await PrepareAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            Click(window.GetNamedControl<Button>("SaveSelection"));
            _currentStep = "close-writer-entered";
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            Require(borrowed.Span.SequenceEqual(expected), "close-large-publication");
            Task physical = shell.ActiveCompletion;
            if (check == "D15-close-drain-settles")
                await RequestTitleBarCloseAsync(window).ConfigureAwait(continueOnCapturedContext: true);
            else
                window.Close();
            window.Close();
            Require(window.IsVisible && !closed.Task.IsCompleted && !physical.IsCompleted &&
                !shell.Publisher.CanSave, "close-released-pending-work");
            if (check != "D15-close-drain-settles")
            {
                Require(clock.DueTime == TimeSpan.FromSeconds(2), "close-deadline-budget");
                await ExpireCloseDeadlineAsync(shell, clock).ConfigureAwait(continueOnCapturedContext: true);
                await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
                Require(window.IsVisible && !closed.Task.IsCompleted && shell.CloseDecisionRequired &&
                    shell.Publisher.CurrentPublication is { IsUnknown: true, IsSettled: false }, "close-unknown-not-retained");
                Button stay = window.GetNamedControl<Button>("StayOpen");
                Button force = window.GetNamedControl<Button>("ForceClose");
                Require(stay.IsEffectivelyVisible && stay.IsEffectivelyEnabled &&
                    force.IsEffectivelyVisible && force.IsEffectivelyEnabled &&
                    ReferenceEquals(objA: stay.Command, objB: shell.StayOpenCommand) &&
                    ReferenceEquals(objA: force.Command, objB: shell.ForceCloseCommand) &&
                    !string.IsNullOrWhiteSpace(AutomationProperties.GetName(stay)) &&
                    !string.IsNullOrWhiteSpace(AutomationProperties.GetName(force)) &&
                    !string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(stay)) &&
                    !string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(force)) &&
                    stay.Focus(), "close-controls-unreachable");
                await CaptureAsync(window, check + "-unknown").ConfigureAwait(continueOnCapturedContext: true);
                RequireSafe(value: window.GetNamedControl<TextBlock>("CloseStatus").Text, privatePath: "Example service");
                if (check == "D17-close-stay-force")
                {
                    Click(stay);
                    await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
                    Require(window.IsVisible && !shell.IsClosing && shell.IsBusy &&
                        !physical.IsCompleted && !shell.Publisher.CanSave, "stay-open-released-owner");
                    window.Close();
                    await ExpireCloseDeadlineAsync(shell, clock).ConfigureAwait(continueOnCapturedContext: true);
                    Click(force);
                    await closed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                    Require(!physical.IsCompleted &&
                        borrowed.Span.SequenceEqual(expected), "force-close-cleared-consumer");
                }
            }
            release.TrySetResult();
            _currentStep = "close-physical-settlement";
            await physical.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            _currentStep = "close-window-retired";
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Require(Volatile.Read(ref closeCount) == 1 && !window.IsVisible && window.DataContext is null &&
                shell.Workspace.Form is null && !shell.Publisher.CanSave &&
                borrowed.ToArray().All(value => value == 0), "close-late-callback-or-cleanup");
            Require(shell.Publisher.PublicationHistory.Single().Outcomes.Single().Result is
            { InstallationEstablished: true, VerificationSucceeded: true }, "close-installation-lost");
            Pass();
        }
        finally
        {
            try
            {
                release.TrySetResult();
                await shell.ActiveCompletion.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                window?.Close();
            }
            finally { window?.Dispose(); }
        }
    }

    private static async Task RequestTitleBarCloseAsync(MainWindow window)
    {
        _currentStep = "titlebar-frame";
        // Xvfb has no window manager to constrain cascading dialog placement.
        // Put the complete title bar on the framebuffer before measuring its button.
        window.Position = new PixelPoint(x: 20, y: 20);
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        var closeButton = window.GetVisualDescendants().OfType<Button>()
            .SingleOrDefault(button => button.Name == "PART_CloseButton" &&
                button.IsEffectivelyVisible && button.IsEffectivelyEnabled && button.Bounds.Width > 0 && button.Bounds.Height > 0);
        if (closeButton is null || window.TryGetPlatformHandle() is not { Handle: not 0 } platform)
            throw new QualificationException("titlebar-close-control-unavailable");

        PixelPoint point = closeButton.PointToScreen(new Point(x: closeButton.Bounds.Width / 2, y: closeButton.Bounds.Height / 2));
        var input = new ProcessStartInfo("xdotool") { UseShellExecute = false };
        input.ArgumentList.Add("windowraise");
        input.ArgumentList.Add(platform.Handle.ToInt64().ToString(CultureInfo.InvariantCulture));
        input.ArgumentList.Add("windowfocus");
        input.ArgumentList.Add("--sync");
        input.ArgumentList.Add(platform.Handle.ToInt64().ToString(CultureInfo.InvariantCulture));
        input.ArgumentList.Add("mousemove");
        input.ArgumentList.Add(point.X.ToString(CultureInfo.InvariantCulture));
        input.ArgumentList.Add(point.Y.ToString(CultureInfo.InvariantCulture));
        input.ArgumentList.Add("click");
        input.ArgumentList.Add("1");

        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Observe(object? sender, WindowClosingEventArgs args) => requested.TrySetResult();
        window.Closing += Observe;
        try
        {
            _currentStep = "titlebar-input-dispatch";
            using var process = Process.Start(input) ?? throw new QualificationException("titlebar-input-unavailable");
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            Require(process.ExitCode == 0, "titlebar-input-failed");
            _currentStep = "titlebar-closing-event";
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally
        {
            window.Closing -= Observe;
        }
    }

    private static async Task ExpireCloseDeadlineAsync(DesktopShellViewModel shell, NativeCloseClock clock)
    {
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, PropertyChangedEventArgs args)
        {
            if (!shell.CloseDecisionRequired) return;
            signal.TrySetResult();
        }
        shell.PropertyChanged += Changed;
        try
        {
            clock.Expire();
            await signal.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { shell.PropertyChanged -= Changed; }
    }

    private sealed class NativeCloseClock : TimeProvider
    {
        private readonly List<CloseTimer> _timers = [];
        internal TimeSpan DueTime { get; private set; }
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            DueTime = dueTime;
            var timer = new CloseTimer(callback, state);
            _timers.Add(timer);
            return timer;
        }
        internal void Expire()
        {
            foreach (CloseTimer timer in _timers.ToArray()) timer.Fire();
        }
        private sealed class CloseTimer(TimerCallback callback, object? state) : ITimer
        {
            private int _finished;
            public bool Change(TimeSpan dueTime, TimeSpan period) => Volatile.Read(ref _finished) == 0;
            internal void Fire()
            {
                if (Interlocked.Exchange(ref _finished, 1) != 0) return;
                callback(state);
            }
            public void Dispose() => Interlocked.Exchange(ref _finished, 1);
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    private static async Task LargePartialBundleAsync()
    {
        _currentStep = "large-concurrent-bundle-conflict";
        string directory = Directory.CreateTempSubdirectory("configurator-native-partial-").FullName;
        string largeName = new('x', 65536);
        byte[] expected = System.Text.Encoding.UTF8.GetBytes("{\"name\":\"" + largeName + "\"}");
        byte[] concurrent = "synthetic-concurrent-output\n"u8.ToArray();
        var writer = new ProtectedArtifactWriter();
        bool conflictCreated = false;
        using var shell = PublicationShell(async (path, bytes, token) =>
        {
            using ProtectedArtifactPreparation preparation = await writer.PrepareAsync(
                Configurator.Core.ArtifactKind.Unknown, path, bytes, token).ConfigureAwait(continueOnCapturedContext: true);
            return await preparation.CommitAsync(token).ConfigureAwait(continueOnCapturedContext: true);
        }, publishBundle: (artifacts, output, observe, token) =>
        {
            Require(artifacts.Select(artifact => artifact.ArtifactId).SequenceEqual(["config", "yaml"]),
                "large-partial-selection");
            return ProtectedArtifactBundlePublisher.PublishAsync(writer, artifacts, output, outcome =>
            {
                observe(outcome);
                if (outcome.ArtifactId != "config") return;
                Require(outcome.Result is { InstallationEstablished: true, VerificationSucceeded: true },
                    "large-partial-first-installation");
                if (OperatingSystem.IsLinux())
                {
                    using var conflict = new FileStream(Path.Combine(path1: output, path2: "service.yaml"), new FileStreamOptions
                    {
                        Mode = FileMode.CreateNew,
                        Access = FileAccess.Write,
                        Share = FileShare.None,
                        UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                    });
                    conflict.Write(concurrent);
                    conflictCreated = true;
                }
            }, token);
        });
        using var window = new MainWindow { DataContext = shell };
        try
        {
            window.Show();
            Require(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(NativeDefinition()).ConfigureAwait(continueOnCapturedContext: true), "large-partial-definition");
            Require(shell.Workspace.Form!.SelectLocale(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName),
                "large-partial-workspace-locale");
            shell.Publisher.OutputDirectory = directory;
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Input<TextBox>(window, "Service name").Text = largeName;
            foreach (string id in shell.Publisher.SelectedArtifactIds.ToArray()) Include(window, id, selected: false);
            Include(window, "config", selected: true);
            Include(window, "yaml", selected: true);
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            await PrepareBundleAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            await CaptureAsync(window, "large-partial-preparation").ConfigureAwait(continueOnCapturedContext: true);
            Require(shell.Publisher.CanSaveBundle, "large-partial-not-ready:" + shell.Status);
            await ActionAsync(window, shell, "SaveSelection",
                () => !shell.IsSaving && shell.Status.StartsWith("bundle-save-", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
            await shell.ActiveCompletion.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            ProtectedArtifactPublicationReceipt receipt = shell.Publisher.PublicationHistory.Single();
            await CaptureAsync(window, "large-partial-bundle").ConfigureAwait(continueOnCapturedContext: true);
            Require(conflictCreated && receipt.IsSettled && !receipt.IsUnknown && !receipt.CleanupFailed
                && receipt.Outcomes.Count == 2
                && receipt.Outcomes[0] is { ArtifactId: "config", Result.InstallationEstablished: true, Result.VerificationSucceeded: true }
                && receipt.Outcomes[1] is { ArtifactId: "yaml", Result.Status: ProtectedArtifactStatus.TargetChanged, Result.InstallationEstablished: false }
                && !shell.Publisher.CanSaveBundle, "large-partial-receipt");
            Require((await File.ReadAllBytesAsync(Path.Combine(path1: directory, path2: "service.json")).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(expected)
                && (await File.ReadAllBytesAsync(Path.Combine(path1: directory, path2: "service.yaml")).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(concurrent),
                "large-partial-prefix-or-overwrite");
            Require(OperatingSystem.IsLinux()
                && File.GetUnixFileMode(Path.Combine(path1: directory, path2: "service.json")) == (UnixFileMode.UserRead | UnixFileMode.UserWrite)
                && Directory.GetFileSystemEntries(directory).Length == 2, "large-partial-permissions-or-cleanup");
            TextBlock facts = window.GetNamedControl<TextBlock>("PublicationReceipt");
            Require(facts.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(facts.Text)
                && !facts.Text.Contains(largeName[..32], StringComparison.Ordinal), "large-partial-visible-safe-receipt");
        }
        finally
        {
            await shell.ActiveCompletion.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            window.Close();
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task PhysicalSettlementAsync()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ReadOnlyMemory<byte> borrowed = default;
        byte[] consumed = [];
        using var shell = PublicationShell(async (_, bytes, _) =>
        {
            borrowed = bytes;
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            consumed = bytes.ToArray();
            return ProtectedArtifactCommitResult.InstalledUnverified().WithCleanupFailure();
        });
        using var window = new MainWindow { DataContext = shell };
        try
        {
            window.Show();
            Require(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(NativeDefinition()).ConfigureAwait(continueOnCapturedContext: true), "settlement-definition");
            Require(shell.Workspace.Form!.SelectLocale(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName),
                "settlement-workspace-locale");
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Select(window, shell, "environment");
            await PrepareAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            TextBox retainedControl = Input<TextBox>(window, "Service name");
            Click(window.GetNamedControl<Button>("SaveSelection"));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            Task completion = shell.ActiveCompletion;
            Click(window.GetNamedControl<Button>("Cancel"));
            Require(!completion.IsCompleted && shell.IsBusy && !shell.Publisher.CanSave &&
                await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true) != DesktopPreparationOutcome.Prepared, "physical-owner-released");
            Require(borrowed.Span.SequenceEqual("NAME=Example service\n"u8), "borrowed-input-cleared");
            await CaptureAsync(window, "settlement-pending").ConfigureAwait(continueOnCapturedContext: true);
            release.TrySetResult();
            await completion.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            ProtectedArtifactPublicationReceipt receipt = shell.Publisher.PublicationHistory.Single();
            Require(consumed.AsSpan().SequenceEqual("NAME=Example service\n"u8) &&
                borrowed.ToArray().All(value => value == 0), "physical-consumption-or-cleanup");
            Require(receipt.IsSettled && receipt.CleanupFailed &&
                receipt.Outcomes.Single().Result is { InstallationEstablished: true, VerificationSucceeded: false } &&
                !shell.Publisher.CanSave, "historical-installation-lost");
            TextBlock facts = window.GetNamedControl<TextBlock>("PublicationReceipt");
            Require(facts.Text is { Length: > 0 } text &&
                !text.Contains("Example service", StringComparison.Ordinal), "receipt-rendering");
            Require(!string.IsNullOrWhiteSpace(AutomationProperties.GetName(facts)) &&
                !string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(facts)) &&
                ReferenceEquals(objA: retainedControl, objB: Input<TextBox>(window, "Service name")), "receipt-control-identity");
            shell.Navigation.Layout.ReviewCommand.Execute(null);
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            facts.BringIntoView();
            Require(facts.IsEffectivelyVisible && facts.Focus() && facts.IsFocused, "settlement-keyboard-focus");
            await CaptureAsync(window, "settlement-receipt").ConfigureAwait(continueOnCapturedContext: true);
        }
        finally
        {
            release.TrySetResult();
            await shell.ActiveCompletion.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            window.Close();
        }
    }

    private static DesktopShellViewModel PublicationShell(
        Func<string, ReadOnlyMemory<byte>, CancellationToken, Task<ProtectedArtifactCommitResult>> save,
        TimeProvider? timeProvider = null,
        Func<IReadOnlyList<DefinitionArtifact>, string, Action<ProtectedArtifactBundleOutcome>, CancellationToken,
            Task<ProtectedArtifactBundleResult>>? publishBundle = null)
    {
        var messenger = new StrongReferenceMessenger();
        var dialogs = new NoDialogs();
        DefinitionLoaderViewModel? loader = null;
        FormWorkspaceViewModel? workspace = null;
        ArtifactPublisherViewModel? publisher = null;
        DesktopImportReviewViewModel? importReview = null;
        try
        {
            loader = LocalDefinitionLoader(messenger, dialogs);
            workspace = new(messenger);
            publisher = new(messenger, dialogs, save, Path.GetTempPath(), protectedOutputAvailable: true, publishBundle);
            importReview = new(messenger, dialogs, publisher, DesktopLocalFiles.OpenRead, DesktopDispatcher.YieldDispatcherAsync, DesktopDispatcher.Deliver);
            var app = (App)Application.Current!;
            var shell = new DesktopShellViewModel(messenger, loader, workspace, publisher, importReview,
                timeProvider, app.Appearance);
            loader = null;
            workspace = null;
            publisher = null;
            importReview = null;
            return shell;
        }
        finally
        {
            importReview?.Dispose();
            loader?.Dispose();
            workspace?.Dispose();
            publisher?.Dispose();
        }
    }

    private sealed class NoDialogs : IStorageDialogService
    {
        public Task<StorageSelection<Uri>> SelectAsync(DesktopPathSelectionKind kind, CancellationToken cancellationToken = default) =>
            Task.FromResult(new StorageSelection<Uri>(StorageSelectionStatus.Cancelled));

        public Task<StorageSelection<BoundedFileInput>> ReadImportAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new StorageSelection<BoundedFileInput>(StorageSelectionStatus.Cancelled));
    }
}
