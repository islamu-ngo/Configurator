namespace Configurator.Desktop.Tests;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Platform.Storage;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Desktop.Views.Windows;

internal sealed class DesktopDefinitionAdmissionTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task MissingSourceCannotGrantTheLoaderAnImplicitCapability(bool missingFetcher)
    {
        using var remote = new HeldFetcher();
        using var store = new Configurator.Catalog.Embedded.EmbeddedDefinitionStoreProvider();
        using var shell = DesktopTestContext.Root();

        await Assert.That(() =>
        {
            using var loader = new DefinitionLoaderViewModel(
                new WeakReferenceMessenger(), shell.Loader.StorageDialogs, DesktopLocalFiles.OpenRead, missingFetcher ? null! : remote,
                missingFetcher ? store : null!);
        }).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task RetirementLeavesTheBorrowedTransportWithItsOwner()
    {
        using var remote = new HeldFetcher();
        using var shell = DesktopTestContext.Root(remoteFetcher: remote);
        shell.Loader.DefinitionUrl = "https://public.example/definition.json";
        Task<bool> pending = shell.Loader.FetchDefinitionAsync();
        try
        {
            await remote.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            shell.Dispose();
            shell.Dispose();
        }
        finally { remote.Result.TrySetResult(new DefinitionRemoteNetworkError()); }

        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(remote.Disposals).IsEqualTo(0);
    }

    [Test]
    [NotInParallel]
    public async Task QueuedReviewFocusDoesNotActOnTheReplacementWorkspace()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            var messenger = new WeakReferenceMessenger();
            using var shell = DesktopTestContext.Root(messenger: messenger);
            using var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(2)).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The focus fixture did not load.");
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                // Queue A's destination focus and replace A before the Loaded-priority callback runs.
                messenger.Send(new FocusRequestedMessage("SelectOutput"));
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(3)).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The replacement fixture did not load.");
                shell.Navigation.Layout.ReviewCommand.Execute(null);
                bool focusedBeforeDelivery = window.GetNamedControl<Button>("SelectOutput").IsFocused;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                return (focusedBeforeDelivery, focusedAfterDelivery: window.GetNamedControl<Button>("SelectOutput").IsFocused,
                    revision: shell.Workspace.Profiles!.Target.Revision);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(observed.revision).IsEqualTo(3L);
        await Assert.That(observed.focusedBeforeDelivery).IsFalse();
        await Assert.That(observed.focusedAfterDelivery).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task HeldReplacementDoesNotRetirePreparedWorkspaceAndCannotWinAfterNewerAdmission(bool physicalWrite)
    {
        string? directory = physicalWrite && OperatingSystem.IsLinux()
            ? Directory.CreateTempSubdirectory("configurator-admission-").FullName
            : null;
        if (physicalWrite && directory is null) return;
        try { await VerifyHeldReplacementAsync(directory).ConfigureAwait(continueOnCapturedContext: true); }
        finally
        {
            if (directory is not null) Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task VerifyHeldReplacementAsync(string? physicalOutputDirectory)
    {
        const string privateSentinel = "synthetic-held-private-owner";
        const string revisedSentinel = "synthetic-revised-private-owner";
        byte[] rejectedCandidate = DesktopApplicationTests.Definition(4);
        using var fetcher = new HeldFetcher();
        var writeCommitted = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writeRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int writes = 0;
        using var shell = DesktopTestContext.Root(remoteFetcher: fetcher, protectedOutputAvailable: true,
            outputDirectory: physicalOutputDirectory, save: async (path, bytes, token) =>
            {
                Interlocked.Increment(ref writes);
                var outcome = ProtectedArtifactCommitResult.InstalledVerified();
                if (physicalOutputDirectory is not null)
                {
                    using var staged = await new ProtectedArtifactWriter().PrepareAsync(ArtifactKind.Unknown, path, bytes, token).ConfigureAwait(continueOnCapturedContext: true);
                    outcome = await staged.CommitAsync(token).ConfigureAwait(continueOnCapturedContext: true);
                }
                writeCommitted.TrySetResult(path);
                await writeRelease.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
                return outcome;
            });
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        var original = shell.Workspace.Form!;
        original.EditValue(["owner", "name"], privateSentinel);
        await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
        var prepared = shell.Publisher.Preparation;
        await Assert.That(prepared).IsNotNull();

        shell.ConfirmWorkspaceDiscard = _ => Task.FromResult(result: false);
        await Assert.That(await shell.Loader.LoadDefinitionBytesAsync(rejectedCandidate).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(original);
        await Assert.That(shell.Publisher.Preparation).IsSameReferenceAs(prepared);
        await Assert.That(original.Snapshot().Values["owner"].GetProperty("name").GetString())
            .IsEqualTo(privateSentinel);
        await Assert.That(writes).IsEqualTo(0);

        var discardAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var outdatedDecision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        shell.ConfirmWorkspaceDiscard = _ =>
        {
            discardAsked.TrySetResult();
            return outdatedDecision.Task;
        };
        Task<bool> outdatedReplacement = shell.Loader.LoadDefinitionBytesAsync(rejectedCandidate);
        try
        {
            await discardAsked.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            original.EditValue(["owner", "name"], revisedSentinel);
        }
        finally { outdatedDecision.TrySetResult(result: true); }
        await Assert.That(await outdatedReplacement.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(original);
        await Assert.That(original.Snapshot().Values["owner"].GetProperty("name").GetString())
            .IsEqualTo(revisedSentinel);
        await Assert.That(shell.Publisher.Preparation).IsNull();
        await Assert.That(writes).IsEqualTo(0);
        await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
        prepared = shell.Publisher.Preparation;
        await Assert.That(prepared).IsNotNull();
        if (physicalOutputDirectory is not null)
            await Assert.That(Directory.GetFileSystemEntries(physicalOutputDirectory)).IsEmpty();

        shell.Loader.DefinitionUrl = "https://public.example/definition.json";
        Task<bool> pending = shell.Loader.FetchDefinitionAsync();
        await fetcher.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        bool sameFormWhileHeld = ReferenceEquals(objA: shell.Workspace.Form, objB: original);
        bool samePreparationWhileHeld = ReferenceEquals(objA: shell.Publisher.Preparation, objB: prepared);
        bool retainedPrivateEditWhileHeld =
            original.Snapshot().Values["owner"].GetProperty("name").GetString() == revisedSentinel;

        Task<ProtectedArtifactPublicationReceipt?> saving = shell.Publisher.SaveSelectionAsync();
        int confirmed = 0;
        shell.ConfirmWorkspaceDiscard = _ =>
        {
            confirmed++;
            return Task.FromResult(result: true);
        };
        bool winner;
        Guid attemptId;
        string target;
        byte[]? installedBytes = null;
        try
        {
            target = await writeCommitted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            var attempt = shell.Publisher.LatestPublication ??
                throw new InvalidOperationException("The held Save did not report an attempt.");
            await Assert.That(attempt.IsSettled).IsFalse();
            attemptId = attempt.AttemptId;
            if (physicalOutputDirectory is not null && OperatingSystem.IsLinux())
            {
                installedBytes = await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(installedBytes.Length).IsGreaterThan(0);
                await Assert.That(File.GetUnixFileMode(target)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            winner = await shell.Loader.LoadDefinitionBytesAsync(DesktopApplicationTests.Definition(3)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(original.Snapshot).Throws<ObjectDisposedException>();
        }
        finally
        {
            fetcher.Result.TrySetResult(new DefinitionRemoteSuccess(
                DefinitionSourceCodec.ParseJson(rejectedCandidate)));
            writeRelease.TrySetResult();
        }
        await Assert.That(await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await saving.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(sameFormWhileHeld).IsTrue();
        await Assert.That(samePreparationWhileHeld).IsTrue();
        await Assert.That(retainedPrivateEditWhileHeld).IsTrue();
        await Assert.That(confirmed).IsEqualTo(1);
        await Assert.That(winner).IsTrue();
        await Assert.That(shell.Workspace.Profiles?.Target.Revision).IsEqualTo(3);
        await Assert.That(shell.Publisher.Preparation).IsNull();
        await Assert.That(shell.Publisher.CanSaveSelection).IsFalse();
        var receipt = shell.Publisher.PublicationHistory.Single();
        await Assert.That(receipt.AttemptId).IsEqualTo(attemptId);
        await Assert.That(receipt.IsSettled).IsTrue();
        await Assert.That(receipt.Outcomes.Single().Result!.VerificationSucceeded).IsTrue();
        await Assert.That(await shell.Publisher.SaveSelectionAsync().ConfigureAwait(continueOnCapturedContext: true)).IsNull();
        await Assert.That(writes).IsEqualTo(1);
        if (installedBytes is not null && physicalOutputDirectory is not null)
        {
            await Assert.That((await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(installedBytes)).IsTrue();
            await Assert.That(Directory.GetFileSystemEntries(physicalOutputDirectory)).IsEquivalentTo([target]);
        }
        await Assert.That(original.Snapshot).Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task FillingMissingFieldsDoesNotWaiveDiscardForEarlierPrivateEdits()
    {
        using var shell = DesktopTestContext.Root();
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        var active = shell.Workspace.Form!;
        active.EditValue(["owner", "name"], "synthetic-private-before-fill");
        await Assert.That(await shell.ImportReview.CompareAsync(_ => Task.FromResult<ReadOnlyMemory<byte>>(
            """{"name":"synthetic-imported-name"}"""u8.ToArray())).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(await shell.ImportReview.FillImportFieldsAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(active.Undo()).IsTrue();

        int confirmations = 0;
        shell.ConfirmWorkspaceDiscard = _ =>
        {
            confirmations++;
            return Task.FromResult(result: false);
        };
        bool accepted = await shell.Loader.LoadDefinitionBytesAsync(DesktopApplicationTests.Definition(3)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(accepted).IsFalse();
        await Assert.That(confirmations).IsEqualTo(1);
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(active);
        await Assert.That(active.Snapshot().Values["owner"].GetProperty("name").GetString())
            .IsEqualTo("synthetic-private-before-fill");
    }

    [Test]
    public async Task NonInteractiveBytesRefuseDirtyReplacementWithoutRequestingConsent()
    {
        using var shell = DesktopTestContext.Root();
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(
            DesktopApplicationTests.Definition(2)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        var original = shell.Workspace.Form!;
        original.EditValue(["name"], "synthetic-unsaved-name");
        long revision = original.InputRevision;
        int confirmations = 0;
        shell.ConfirmWorkspaceDiscard = _ =>
        {
            confirmations++;
            return Task.FromResult(result: true);
        };

        bool accepted = await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(
            DesktopApplicationTests.Definition(3)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(accepted).IsFalse();
        await Assert.That(confirmations).IsEqualTo(0);
        await Assert.That(shell.Status).IsEqualTo("workspace-discard-denied");
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(original);
        await Assert.That(original.InputRevision).IsEqualTo(revision);
    }

    [Test]
    public async Task PreCancelledNonInteractiveBytesDoNotStartAnAdmission()
    {
        using var shell = DesktopTestContext.Root();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
        string status = shell.Status;

        bool accepted = await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(
            DesktopApplicationTests.Definition(), cancellationToken: cancellation.Token).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(accepted).IsFalse();
        await Assert.That(shell.HasPendingAdmission).IsFalse();
        await Assert.That(shell.Workspace.Form).IsNull();
        await Assert.That(shell.Status).IsEqualTo(status);
    }

    [Test]
    public async Task MixedDiscriminatorsCannotReplaceTheWorkspaceOrReserveARevision()
    {
        using var shell = DesktopTestContext.Root();
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(
            DesktopApplicationTests.Definition(2)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        var original = shell.Workspace.Form!;
        byte[] replacement = DesktopApplicationTests.Definition(3);
        var mixed = System.Text.Json.Nodes.JsonNode.Parse(replacement)!.AsObject();
        mixed["$schema"] = "urn:islamu:configurator:authoring:v0.0.1";

        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(
            System.Text.Encoding.UTF8.GetBytes(mixed.ToJsonString())).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(original);
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(
            replacement).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
    }

    [Test]
    public async Task ConflictingCanonicalIdentityDoesNotReplaceTheActiveWorkspace()
    {
        using var shell = DesktopTestContext.Root();
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(2)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        var original = shell.Workspace.Form;
        bool accepted = await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(accepted).IsFalse();
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(original);

        // Retire the form without replacing the shell's admission lifetime.
        shell.Workspace.Clear();
        await Assert.That(shell.Workspace.Form).IsNull();
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences()).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Workspace.Form).IsNull();
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(2)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
    }

    [Test]
    public async Task DeniedReplacementPreservesPrivateEditsAndThePreparedSelection()
    {
        using var shell = DesktopTestContext.Root(openDefinition: _ =>
            new MemoryStream(DesktopApplicationTests.Definition(3)));
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(2)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        var original = shell.Workspace.Form!;
        original.EditValue(["owner", "name"], "synthetic-private-owner");
        await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
        var prepared = shell.Publisher.Preparation;
        await Assert.That(prepared).IsNotNull();
        await Assert.That(original.HasWorkspaceChanges).IsTrue();
        long revision = original.InputRevision;

        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        shell.ConfirmWorkspaceDiscard = _ => { asked.TrySetResult(); return decision.Task; };
        shell.Loader.DefinitionPath = "replacement.json";
        Task<bool> replacement = shell.Loader.LoadDefinitionAsync();
        try { await asked.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true); }
        finally { decision.TrySetResult(result: false); }

        await Assert.That(await replacement.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(original);
        await Assert.That(shell.Publisher.Preparation).IsSameReferenceAs(prepared);
        await Assert.That(original.InputRevision).IsEqualTo(revision);
        await Assert.That(original.Snapshot().Values["owner"].GetProperty("name").GetString())
            .IsEqualTo("synthetic-private-owner");

        // A winner may still bind this identity to different bytes after the denial.
        shell.ConfirmWorkspaceDiscard = _ => Task.FromResult(result: true);
        await Assert.That(await shell.Loader.LoadDefinitionBytesAsync(
            DesktopApplicationTests.DefinitionWithExperiences(revision: 3)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(shell.Workspace.Profiles!.Target.Revision).IsEqualTo(3);
        await Assert.That(await shell.Loader.LoadDefinitionBytesAsync(
            DesktopApplicationTests.Definition(3)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
    }

    [Test]
    public async Task ANewEditInvalidatesOutstandingDiscardConsent()
    {
        using var shell = DesktopTestContext.Root(openDefinition: _ =>
            new MemoryStream(DesktopApplicationTests.Definition(3)));
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(2)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        var original = shell.Workspace.Form!;
        original.EditValue(["name"], "first-unsaved-name");
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var choice = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        shell.ConfirmWorkspaceDiscard = _ => { asked.TrySetResult(); return choice.Task; };
        shell.Loader.DefinitionPath = "synthetic.json";
        Task<bool> replacement = shell.Loader.LoadDefinitionAsync();
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        original.EditValue(["name"], "later-unsaved-name");
        choice.SetResult(result: true);

        await Assert.That(await replacement.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(original);
        await Assert.That(original.Snapshot().Values["name"].GetString()).IsEqualTo("later-unsaved-name");
    }

    [Test]
    public async Task AdmissionHistoryRefusesNewIdentityAtCapacityWithoutEvictingOrResettingTheWorkspace()
    {
        using var shell = DesktopTestContext.Root();
        for (int revision = 1; revision <= 128; revision++)
            await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(revision)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        var original = shell.Workspace.Form;
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(129)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(original);
        await Assert.That(shell.Status).IsEqualTo("definition-admission-limit");
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(1)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(129)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
    }

    [Test]
    [NotInParallel]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task CapacityRefusalLetsTheOperatorContinueWithTheSamePreparedWorkspace(string locale)
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root(protectedOutputAvailable: true);
            for (int revision = 1; revision <= 128; revision++)
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.DefinitionWithExperiences(
                    includeArabic: true, revision)).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("Could not fill the admission history: " + shell.Status);
            shell.Workspace.SelectedLocale = locale;
            if (shell.Workspace.SelectedLocale != locale)
                throw new InvalidOperationException("The admission fixture did not select the requested locale.");
            var active = shell.Workspace.Form;
            await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
            var prepared = shell.Publisher.Preparation ??
                throw new InvalidOperationException("The admitted fixture could not prepare its output.");
            var window = new MainWindow { DataContext = shell, Width = 960, Height = 800 };
            try
            {
                window.Show();
                shell.Navigation.Layout.OpenCommand.Execute(null);
                bool refused = !await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(129)).ConfigureAwait(continueOnCapturedContext: true);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var status = window.GetNamedControl<TextBlock>("Status");
                string? renderedRefusal = status.IsEffectivelyVisible ? status.Text : null;
                var continueWorkspace = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.IsEffectivelyVisible &&
                        Equals(objA: button.Content, objB: shell.Workspace.Strings["ContinueWorkspace"]));
                if (!continueWorkspace.Focus(NavigationMethod.Tab))
                    throw new InvalidOperationException("Continue current workspace could not receive keyboard focus.");
                window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
                window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
                Dispatcher.UIThread.RunJobs();
                return (refused, renderedRefusal, expectedRefusal: shell.Workspace.Strings["WorkspaceAdmissionLimit"],
                    continued: shell.Navigation.Layout.IsConfigure, retainedForm: ReferenceEquals(objA: active, objB: shell.Workspace.Form),
                    retainedPreparation: ReferenceEquals(objA: prepared, objB: shell.Publisher.Preparation));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.refused).IsTrue();
        await Assert.That(result.renderedRefusal).IsEqualTo(result.expectedRefusal);
        await Assert.That(result.continued).IsTrue();
        await Assert.That(result.retainedForm).IsTrue();
        await Assert.That(result.retainedPreparation).IsTrue();
    }

    private sealed class HeldFetcher : IDefinitionRemoteFetcher
    {
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<DefinitionRemoteResult> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<DefinitionRemoteResult> FetchAsync(string url, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            return Result.Task;
        }

        internal int Disposals { get; private set; }
        public void Dispose() => Disposals++;
    }
}
