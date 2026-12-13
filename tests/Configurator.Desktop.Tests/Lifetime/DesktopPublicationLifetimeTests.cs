namespace Configurator.Desktop.Tests;

using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core.Artifacts;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Operations;
using Configurator.Desktop.Resources;

internal sealed class DesktopPublicationLifetimeTests
{
    [Test]
    public async Task EarlierSettlementCannotDetachTheActiveAttemptOrMisreportUnattemptedOutputs()
    {
        var strings = new DesktopStrings("en");
        var history = new DesktopPublicationHistory(() => strings, () => false, () => { });
        using var earlier = history.BeginPublication(local: false, ["first"]);
        using var active = history.BeginPublication(local: false, ["installed", "uncertain", "remaining"]);
        earlier.Complete([new("first", ProtectedArtifactCommitResult.InstalledVerified())]);
        earlier.Dispose();
        await Assert.That(history.CurrentPublication?.AttemptId).IsEqualTo(active.Receipt.AttemptId);
        active.Complete([
            new("installed", ProtectedArtifactCommitResult.InstalledVerified()),
            new("uncertain", null) { IsUnknown = true },
            new("remaining", null)
        ]);
        active.Dispose();
        await Assert.That(history.PublicationHistory.Count).IsEqualTo(2);
        await Assert.That(history.PublicationHistory[0].Outcomes[0].Result?.InstallationEstablished).IsTrue();
        await Assert.That(history.PublicationSummary).Contains("uncertain: " + strings["PublicationUnknown"]);
        await Assert.That(history.PublicationSummary).Contains("remaining: " + strings["PublicationNotAttempted"]);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task LateOutputPickerCannotChangeADifferentOrClosedWorkspace(bool close)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var selected = new TaskCompletionSource<Uri?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = DesktopTestContext.Root(select: (_, _) =>
        {
            started.TrySetResult();
            return selected.Task;
        });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(2)).ConfigureAwait(continueOnCapturedContext: true);
        string directory = shell.Publisher.OutputDirectory;
        Task<bool> picking = shell.Publisher.SelectOutputDirectoryAsync();
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            if (close) shell.Dispose();
            else
                await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition(3))
                    .ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        }
        finally { selected.TrySetResult(new Uri("file:///synthetic/retired")); }
        await Assert.That(await picking.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Publisher.OutputDirectory).IsEqualTo(directory);
        await Assert.That(shell.Publisher.SelectOutputDirectoryCommand.CanExecute(null)).IsEqualTo(!close);
    }

    [Test]
    [Arguments(false, "cancel")]
    [Arguments(true, "cancel")]
    [Arguments(false, "token")]
    [Arguments(true, "token")]
    [Arguments(false, "edit")]
    [Arguments(true, "edit")]
    [Arguments(false, "dispose")]
    [Arguments(true, "dispose")]
    public async Task RetiredPreparationSettlesWithoutRunningQueuedOwnerAdoption(bool bundle, string retirement)
    {
        var owner = new HeldOwnerContext();
        using var cancellation = new CancellationTokenSource();
        using var shell = DesktopTestContext.Root(protectedOutputAvailable: true);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        Task<DesktopPreparationOutcome> preparing = Task.FromResult(DesktopPreparationOutcome.Invalid);
        owner.Run(() => preparing = bundle
            ? shell.Publisher.PrepareBundleAsync(cancellation.Token)
            : shell.Publisher.PrepareAsync(cancellation.Token));
        await owner.Posted.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        Task physical = shell.ActiveCompletion;
        await Assert.That(physical.IsCompleted).IsFalse();
        await Assert.That(shell.IsBusy).IsTrue();
        owner.Run(() =>
        {
            switch (retirement)
            {
                case "cancel": shell.Cancel(); break;
                case "token": cancellation.Cancel(); break;
                case "edit": shell.Workspace.Form!.GetFieldEditor("name").Input.Text = "Changed"; break;
                case "dispose": shell.Dispose(); break;
            }
        });
        try
        {
            await physical.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(await preparing.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(
                retirement is "cancel" or "token" ? DesktopPreparationOutcome.Cancelled : DesktopPreparationOutcome.Retired);
            await Assert.That(shell.Publisher.Preparation).IsNull();
            await Assert.That(shell.Publisher.CanSave || shell.Publisher.CanSaveBundle).IsFalse();
            owner.Drain();
            await Assert.That(shell.Publisher.Preparation).IsNull();
            await Assert.That(shell.Publisher.CanSave || shell.Publisher.CanSaveBundle).IsFalse();
            await Assert.That(shell.IsBusy).IsFalse();
        }
        finally { owner.Drain(); }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task PreparationAdoptsOnlyOnItsCapturedOwner(bool bundle)
    {
        var owner = new HeldOwnerContext();
        using var shell = DesktopTestContext.Root(protectedOutputAvailable: true);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        bool offOwnerNotification = false;
        shell.Publisher.PropertyChanged += (_, _) =>
            offOwnerNotification |= !ReferenceEquals(objA: SynchronizationContext.Current, objB: owner);
        Task<DesktopPreparationOutcome> preparing = Task.FromResult(DesktopPreparationOutcome.Invalid);
        owner.Run(() => preparing = bundle ? shell.Publisher.PrepareBundleAsync() : shell.Publisher.PrepareAsync());
        await owner.Posted.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.Publisher.Preparation).IsNull();
        await Assert.That(shell.Publisher.CanSave || shell.Publisher.CanSaveBundle).IsFalse();
        owner.Drain();
        await Assert.That(await preparing.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        owner.Drain();
        await Assert.That(bundle ? shell.Publisher.CanSaveBundle : shell.Publisher.CanSave).IsTrue();
        await Assert.That(offOwnerNotification).IsFalse();
        owner.Run(shell.Dispose);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task PreparationFaultIsTypedAndCannotLeavePreparedOutput(bool bundle, bool unrequestedCancellation)
    {
        var messenger = new WeakReferenceMessenger();
        using var shell = DesktopTestContext.Root(messenger: messenger, protectedOutputAvailable: true);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        var observer = new object();
        messenger.Register<object, StatusChangedMessage>(observer, (_, message) =>
        {
            if (!message.Status.StartsWith("artifact-ready:", StringComparison.Ordinal) &&
                !message.Status.StartsWith("bundle-selected:", StringComparison.Ordinal)) return;
            if (unrequestedCancellation) throw new OperationCanceledException("synthetic-private-fault");
            throw new InvalidOperationException("synthetic-private-fault");
        });
        DesktopPreparationOutcome result = await (bundle
            ? shell.Publisher.PrepareBundleAsync() : shell.Publisher.PrepareAsync()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result).IsEqualTo(DesktopPreparationOutcome.Faulted);
        await Assert.That(shell.Publisher.Preparation).IsNull();
        await Assert.That(shell.Publisher.CanSave || shell.Publisher.CanSaveBundle).IsFalse();
        await Assert.That(shell.IsBusy).IsFalse();
        await Assert.That(shell.Status).IsEqualTo("preparation-fault");
        messenger.UnregisterAll(observer);
        await Assert.That(await (bundle ? shell.Publisher.PrepareBundleAsync() : shell.Publisher.PrepareAsync())
            .ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(DesktopPreparationOutcome.Prepared);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SavePhysicallySettlesAfterOwnerContextStops(bool bundle)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var owner = new HeldOwnerContext();
        ReadOnlyMemory<byte> borrowed = default;
        DefinitionArtifact? borrowedArtifact = null;
        using var shell = DesktopTestContext.Root(async (_, bytes, _) =>
        {
            borrowed = bytes;
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            return ProtectedArtifactCommitResult.InstalledUnverified().WithCleanupFailure();
        }, protectedOutputAvailable: true, publishBundle: async (artifacts, _, observe, _) =>
        {
            borrowedArtifact = artifacts[0];
            observe(new("environment", ProtectedArtifactCommitResult.InstalledUnverified().WithCleanupFailure()));
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            throw new IOException("synthetic-private-fault");
        });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.ArtifactId = "environment";
        shell.Publisher.SelectArtifact("config", selected: false);
        shell.Publisher.SelectArtifact("environment", selected: true);
        await (bundle ? shell.Publisher.PrepareBundleAsync() : shell.Publisher.PrepareAsync()).ConfigureAwait(continueOnCapturedContext: true);
        Task saving = Task.CompletedTask;
        owner.Run(() => saving = bundle ? shell.Publisher.SaveBundleAsync() : shell.Publisher.SaveAsync());
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        Task physical = shell.ActiveCompletion;
        owner.Run(shell.Dispose);
        bool offOwnerNotification = false;
        shell.PropertyChanged += (_, _) =>
            offOwnerNotification |= !ReferenceEquals(objA: SynchronizationContext.Current, objB: owner);
        release.TrySetResult();
        try
        {
            await physical.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await saving.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            if (bundle) await Assert.That(() => borrowedArtifact!.Bytes).Throws<ObjectDisposedException>();
            else await Assert.That(borrowed.ToArray().All(value => value == 0)).IsTrue();
            await Assert.That(shell.Publisher.PublicationHistory.Single().IsSettled).IsTrue();
            await Assert.That(shell.Publisher.PublicationHistory.Single().Outcomes.Single()
                .Result!.InstallationEstablished).IsTrue();
            await Assert.That(offOwnerNotification).IsFalse();
        }
        finally { owner.Drain(); }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SaveConsumerRunsOutsideOwnerSynchronizationContext(bool bundle)
    {
        SynchronizationContext? consumerContext = null;
        using var shell = DesktopTestContext.Root((_, _, _) =>
        {
            consumerContext = SynchronizationContext.Current;
            return Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified());
        }, protectedOutputAvailable: true, publishBundle: (_, _, _, _) =>
        {
            consumerContext = SynchronizationContext.Current;
            return Task.FromException<ProtectedArtifactBundleResult>(new IOException("synthetic-save-fault"));
        });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.ArtifactId = "environment";
        await Assert.That(await (bundle ? shell.Publisher.PrepareBundleAsync() : shell.Publisher.PrepareAsync())
            .ConfigureAwait(continueOnCapturedContext: true))
            .IsEqualTo(DesktopPreparationOutcome.Prepared);
        SynchronizationContext? previous = SynchronizationContext.Current;
        Task saving;
        SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
        try { saving = bundle ? shell.Publisher.SaveBundleAsync() : shell.Publisher.SaveAsync(); }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        await saving.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(consumerContext).IsNull();
        await Assert.That(shell.Publisher.PublicationHistory.Single().IsSettled).IsTrue();
    }

    [Test]
    [Arguments("cancel")]
    [Arguments("edit")]
    [Arguments("dispose")]
    public async Task BorrowedSaveBytesSurviveInvalidationUntilConsumerSettles(string invalidation)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ReadOnlyMemory<byte> borrowed = default;
        byte[] consumed = [];
        using var shell = DesktopTestContext.Root(async (_, bytes, _) =>
        {
            borrowed = bytes;
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            consumed = bytes.ToArray();
            return ProtectedArtifactCommitResult.InstalledUnverified().WithCleanupFailure();
        }, protectedOutputAvailable: true);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.ArtifactId = "environment";
        await Assert.That(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        Task<ProtectedArtifactCommitResult> saving = shell.Publisher.SaveAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            if (invalidation == "dispose")
            {
                shell.Dispose();
                shell.Dispose();
            }
            else if (invalidation == "edit")
                shell.Workspace.Form!.GetFieldEditor("name").Input.Text = "Changed";
            else shell.Cancel();
            await Assert.That(borrowed.Span.SequenceEqual("NAME=Example service\n"u8)).IsTrue();
            await Assert.That(shell.IsBusy).IsTrue();
            await Assert.That(shell.Publisher.CanSave).IsFalse();
            if (invalidation != "dispose")
                await Assert.That(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Busy);
        }
        finally { release.TrySetResult(); }
        ProtectedArtifactCommitResult result = await saving.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(consumed.AsSpan().SequenceEqual("NAME=Example service\n"u8)).IsTrue();
        await Assert.That(result.InstallationEstablished).IsTrue();
        await Assert.That(result.CleanupFailed).IsTrue();
        await Assert.That(borrowed.ToArray().All(value => value == 0)).IsTrue();
        await Assert.That(shell.IsBusy).IsFalse();
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        ProtectedArtifactPublicationReceipt receipt = shell.Publisher.PublicationHistory.Single();
        await Assert.That(receipt.IsSettled).IsTrue();
        await Assert.That(receipt.Outcomes.Single().Result).IsEqualTo(result);
        await Assert.That(receipt.CleanupFailed).IsTrue();
        await Assert.That(shell.Publisher.PublicationSummary).DoesNotContain("Example service");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DefinitionAndImportReadsRetainBorrowedMemoryAndCancellationUntilCleanup(bool definitionRead)
    {
        byte[] input = definitionRead ? DesktopApplicationTests.Definition() : """{"name":"Imported"}"""u8.ToArray();
        using var stream = new HeldReadStream(input);
        using var shell = DesktopTestContext.Root(
            openDefinition: definitionRead ? _ => stream : null,
            openImport: definitionRead ? null : _ => stream);
        Task<bool> loading;
        if (definitionRead)
        {
            shell.Loader.DefinitionPath = "synthetic.json";
            loading = shell.Loader.LoadDefinitionAsync();
        }
        else
        {
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
            shell.ImportReview.ExistingFilePath = "synthetic.json";
            loading = shell.ImportReview.ImportFileAsync();
        }
        await stream.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        Task settlement = shell.ActiveCompletion;
        try
        {
            shell.Dispose();
            shell.Dispose();
            await Assert.That(stream.Borrowed.Span[..input.Length].SequenceEqual(input)).IsTrue();
            await Assert.That(settlement.IsCompleted).IsFalse();
            await Assert.That(definitionRead ? shell.HasPendingAdmission : shell.IsBusy).IsTrue();
            // A disposed CTS would make registration throw while the consumer still owns its token.
            using CancellationTokenRegistration registration = stream.Token.Register(() => { });
        }
        finally { stream.Release.TrySetResult(); }
        await Assert.That(await loading.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await settlement.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(stream.Borrowed.ToArray().All(value => value == 0)).IsTrue();
        await Assert.That(stream.CloseCount).IsEqualTo(1);
        await Assert.That(shell.Workspace.Form).IsNull();
        await Assert.That(shell.IsBusy).IsFalse();
    }

    [Test]
    public async Task FaultedBundleRetainsObservedPrefixAndBorrowedArtifactsAfterRepeatedDisposal()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        DefinitionArtifact? borrowed = null;
        byte[] consumed = [];
        using var shell = DesktopTestContext.Root(protectedOutputAvailable: true,
            publishBundle: async (artifacts, _, observe, _) =>
            {
                borrowed = artifacts[0];
                observe(new("environment", ProtectedArtifactCommitResult.InstalledUnverified().WithCleanupFailure()));
                entered.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
                consumed = borrowed.Bytes.ToArray();
                throw new IOException("synthetic-private-path-and-exception");
            });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.SelectArtifact("config", selected: false);
        shell.Publisher.SelectArtifact("environment", selected: true);
        shell.Publisher.SelectArtifact("yaml", selected: true);
        await Assert.That(await shell.Publisher.PrepareBundleAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        Task<ProtectedArtifactBundleResult?> saving = shell.Publisher.SaveBundleAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        Task settlement = shell.ActiveCompletion;
        try
        {
            shell.Dispose();
            shell.Dispose();
            await Assert.That(settlement.IsCompleted).IsFalse();
            ProtectedArtifactPublicationReceipt active = shell.Publisher.CurrentPublication!;
            await Assert.That(active.Outcomes[0].Result!.InstallationEstablished).IsTrue();
            await Assert.That(active.Outcomes[0].Result!.VerificationSucceeded).IsFalse();
            await Assert.That(active.Outcomes[1].Result).IsNull();
            await Assert.That(active.IsSettled).IsFalse();
            await Assert.That(active.CleanupFailed).IsTrue();
        }
        finally { release.TrySetResult(); }
        await Assert.That(await saving.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsNull();
        await settlement.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(consumed.AsSpan().SequenceEqual("NAME=Example service\n"u8)).IsTrue();
        await Assert.That(() => borrowed!.Bytes).Throws<ObjectDisposedException>();
        ProtectedArtifactPublicationReceipt receipt = shell.Publisher.PublicationHistory.Single();
        await Assert.That(receipt.Failed && receipt.IsUnknown && receipt.IsSettled).IsTrue();
        await Assert.That(receipt.Outcomes[0].Result!.InstallationEstablished).IsTrue();
        await Assert.That(shell.Publisher.PublicationSummary).DoesNotContain("synthetic-private");
        await Assert.That(shell.Publisher.PublicationSummary).DoesNotContain("Example service");
    }

    [Test]
    public async Task RealBundleObserverRetainsInstalledPrefixWhileFollowingWorkIsPending()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Directory.CreateTempSubdirectory("desktop-prefix-").FullName;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using var shell = DesktopTestContext.Root(outputDirectory: directory, protectedOutputAvailable: true,
                publishBundle: async (artifacts, destination, observe, token) =>
                {
                    await Task.Yield();
                    return await ProtectedArtifactBundlePublisher.PublishAsync(new ProtectedArtifactWriter(),
                        artifacts, destination, outcome =>
                        {
                            observe(outcome);
                            if (outcome.ArtifactId != "environment") return;
                            entered.TrySetResult();
                            release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).GetAwaiter().GetResult();
                        }, token).ConfigureAwait(continueOnCapturedContext: true);
                });
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
            shell.Publisher.SelectArtifact("config", selected: false);
            shell.Publisher.SelectArtifact("environment", selected: true);
            shell.Publisher.SelectArtifact("yaml", selected: true);
            await Assert.That(await shell.Publisher.PrepareBundleAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
            Task<ProtectedArtifactBundleResult?> saving = shell.Publisher.SaveBundleAsync();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            try
            {
                shell.Cancel();
                ProtectedArtifactPublicationReceipt active = shell.Publisher.CurrentPublication!;
                await Assert.That(active.Outcomes[0].Result!.Succeeded).IsTrue();
                await Assert.That(active.Outcomes[1].Result).IsNull();
                await Assert.That(active.IsSettled).IsFalse();
                await Assert.That(shell.Publisher.PublicationSummary).Contains("unknown");
                await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
            }
            finally { release.TrySetResult(); }
            ProtectedArtifactBundleResult result = (await saving.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true))!;
            await Assert.That(result.CompletionCode).IsEqualTo(ProtectedArtifactBundleCompletionCode.Cancelled);
            ProtectedArtifactPublicationReceipt receipt = shell.Publisher.PublicationHistory.Single();
            await Assert.That(receipt.Outcomes[0].Result!.Succeeded).IsTrue();
            await Assert.That(receipt.Outcomes[1].Result).IsNull();
            byte[] written = await File.ReadAllBytesAsync(Path.Combine(path1: directory, path2: "service.env"))
                .ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(written.AsSpan().SequenceEqual("NAME=Example service\n"u8)).IsTrue();
            await Assert.That(File.Exists(Path.Combine(path1: directory, path2: "service.yaml"))).IsFalse();
            await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
        }
        finally
        {
            release.TrySetResult();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task HistoryRetainsSixteenCopiedSettlementsPlusOneIndependentActiveAttempt()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int attempts = 0;
        using var shell = DesktopTestContext.Root(async (_, _, _) =>
        {
            if (++attempts == 19)
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            }
            return ProtectedArtifactCommitResult.InstalledVerified();
        }, protectedOutputAvailable: true);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        var ids = new List<Guid>();
        for (int index = 0; index < 18; index++)
        {
            await Assert.That(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
            await shell.Publisher.SaveAsync().ConfigureAwait(continueOnCapturedContext: true);
            ids.Add(shell.Publisher.LatestPublication!.AttemptId);
        }
        IReadOnlyList<ProtectedArtifactPublicationReceipt> snapshot = shell.Publisher.PublicationHistory;
        await Assert.That(snapshot.Select(receipt => receipt.AttemptId).SequenceEqual(ids.Skip(2))).IsTrue();
        await Assert.That(await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        Task<ProtectedArtifactCommitResult> pending = shell.Publisher.SaveAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            shell.Cancel();
            await Assert.That(shell.Publisher.PublicationHistory).Count().IsEqualTo(16);
            await Assert.That(shell.Publisher.CurrentPublication!.IsSettled).IsFalse();
            await Assert.That(shell.Publisher.CurrentPublication.Outcomes).Count().IsEqualTo(1);
        }
        finally { release.TrySetResult(); }
        await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.Publisher.PublicationHistory).Count().IsEqualTo(16);
        await Assert.That(snapshot.Select(receipt => receipt.AttemptId).SequenceEqual(ids.Skip(2))).IsTrue();
        await Assert.That(shell.Publisher.PublicationHistory[0].AttemptId).IsEqualTo(ids[3]);
        await Assert.That(shell.Publisher.CurrentPublication).IsNull();
    }

    private sealed class HeldOwnerContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _pending = new();
        internal TaskCompletionSource Posted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void Post(SendOrPostCallback callback, object? state)
        {
            _pending.Enqueue(() => callback(state));
            Posted.TrySetResult();
        }

        internal void Run(Action action)
        {
            SynchronizationContext? previous = Current;
            SetSynchronizationContext(this);
            try { action(); }
            finally { SetSynchronizationContext(previous); }
        }

        internal void Drain()
        {
            while (_pending.TryDequeue(out Action? action)) Run(action);
        }
    }

    private sealed class HeldReadStream(byte[] input) : MemoryStream
    {
        public override long Length => input.Length;
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Memory<byte> Borrowed { get; private set; }
        internal CancellationToken Token { get; private set; }
        internal int CloseCount { get; private set; }
        private bool _read;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_read) return 0;
            _read = true;
            Borrowed = buffer;
            Token = cancellationToken;
            input.CopyTo(buffer);
            Entered.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            return input.Length;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) CloseCount++;
            base.Dispose(disposing);
        }
    }
}
