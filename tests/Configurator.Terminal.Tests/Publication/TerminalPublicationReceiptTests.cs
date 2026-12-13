namespace Configurator.Terminal.Tests;

using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Presentation;

internal sealed class TerminalPublicationReceiptTests
{
    [Test]
    public async Task PresenterRequiresCurrentPreparationAndKeepsExitIndependentOfBrowsedHistory()
    {
        using var form = TerminalDefinitionFixture.Form();
        using var operation = new TerminalArtifactOperation(form, new UnavailableWriter(available: true),
            Path.GetTempPath(), publishBundle: (_, _, _, _) => Task.FromResult(
                new TerminalArtifactResult([new("config", ProtectedArtifactCommitResult.InstalledVerified())])));
        using var session = new PresentationSession(new StrongReferenceMessenger());
        WorkspaceId.TryCreate("definition", out var id);
        using var workspace = session.CreateWorkspace(id, operation);
        workspace.Activate();
        var presenter = new TerminalPublicationPresenter(operation, workspace);
        await Assert.That(presenter.CanSave).IsFalse();
        await Assert.That(presenter.Available(importing: true, closing: false, tooSmall: false)).IsFalse();
        await Assert.That(presenter.Available(importing: false, closing: true, tooSmall: false)).IsFalse();
        await Assert.That(presenter.Available(importing: false, closing: false, tooSmall: true)).IsFalse();
        Task<TerminalPreparationOutcome> prepare = presenter.PrepareAsync(CancellationToken.None);
        await Assert.That(presenter.Available(importing: false, closing: false, tooSmall: false)).IsFalse();
        presenter.Adopt(await prepare.ConfigureAwait(continueOnCapturedContext: true));
        await Assert.That(presenter.CanSave).IsTrue();
        await presenter.SaveAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        presenter.Refresh();
        var receipt = operation.PublicationHistory.Single();
        await Assert.That(((ProtectedArtifactPublicationReceipt)workspace.Result!).AttemptId).IsEqualTo(receipt.AttemptId);
        await Assert.That(presenter.CanSave).IsFalse();
        presenter.Select(new(Guid.NewGuid(), [], isSettled: false));
        await Assert.That(presenter.ExitCode(receipt)).IsEqualTo(0);
        await Assert.That(presenter.ExitCode(presenter.Receipt)).IsEqualTo(4);
    }

    [Test]
    public async Task ClosingReceiptDistinguishesUnconfirmedCommitFromUntouchedSuffix()
    {
        var receipt = new ProtectedArtifactPublicationReceipt(Guid.NewGuid(),
            [new("first", ProtectedArtifactCommitResult.InstalledVerified()),
             new("second", null) { IsUnknown = true }, new("third", null)],
            isSettled: true, ProtectedArtifactBundleCompletionCode.ObserverFailed);
        string status = TerminalStrings.FormatClosingReceipt(receipt);
        await Assert.That(status).Contains("first: " + TerminalStrings.Get("OutputWritten"));
        await Assert.That(status).Contains("second: " + TerminalStrings.Get("PublicationUnknown"));
        await Assert.That(status).Contains("third: " + TerminalStrings.Get("NotAttempted"));
    }

    [Test]
    public async Task PreparedWorkRequiresOwnerAdoptionAndRejectsRetiredSelection()
    {
        using var form = TerminalDefinitionFixture.Form();
        using var operation = new TerminalArtifactOperation(form, new ProtectedArtifactWriter(), Path.GetTempPath());
        TerminalPreparationOutcome outcome = await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(outcome.Code).IsEqualTo(TerminalPreparationCode.Ready);
        await Assert.That(operation.IsPrepared).IsFalse();
        operation.ToggleCurrentArtifact();
        operation.ToggleCurrentArtifact();
        await Assert.That(form.InputRevision).IsEqualTo(outcome.InputRevision);
        await Assert.That(operation.AdoptPreparation(outcome)).IsEqualTo(TerminalPreparationCode.Retired);
        await Assert.That(operation.IsPrepared).IsFalse();
        TerminalPreparationOutcome current = await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(operation.AdoptPreparation(current)).IsEqualTo(TerminalPreparationCode.Ready);
        await Assert.That(operation.AdoptPreparation(current)).IsEqualTo(TerminalPreparationCode.Retired);
        await Assert.That(operation.IsPrepared).IsTrue();
    }

    [Test]
    public async Task CancellationBetweenWorkerSettlementAndOwnerAdoptionRejectsReadiness()
    {
        using var cancellation = new CancellationTokenSource();
        using var form = TerminalDefinitionFixture.Form();
        using var operation = new TerminalArtifactOperation(form, new ProtectedArtifactWriter(), Path.GetTempPath());
        TerminalPreparationOutcome outcome = await operation.PrepareAsync(cancellation.Token).ConfigureAwait(continueOnCapturedContext: true);
        await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(operation.AdoptPreparation(outcome)).IsEqualTo(TerminalPreparationCode.Cancelled);
        await Assert.That(operation.IsPrepared).IsFalse();
    }

    [Test]
    public async Task SaveConsumerRunsOutsideOwnerSynchronizationContext()
    {
        using var form = TerminalDefinitionFixture.Form();
        SynchronizationContext? consumerContext = null;
        using var operation = new TerminalArtifactOperation(form, new UnavailableWriter(available: true),
            Path.GetTempPath(), _ =>
            {
                consumerContext = SynchronizationContext.Current;
                return Task.CompletedTask;
            }, publishBundle: (artifacts, _, _, _) => Task.FromResult(new TerminalArtifactResult(
                artifacts.Select(artifact => new ProtectedArtifactBundleOutcome(artifact.ArtifactId,
                    ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.UnsupportedPlatform))))));
        await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
        SynchronizationContext? previous = SynchronizationContext.Current;
        var owner = new SynchronizationContext();
        Task execution;
        SynchronizationContext.SetSynchronizationContext(owner);
        try { execution = operation.ExecuteAsync(CancellationToken.None); }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        await execution.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(consumerContext).IsNull();
        await Assert.That(operation.PublicationHistory.Single().IsSettled).IsTrue();
    }

    [Test]
    public async Task CancelledSuspendedPreparationDoesNotPublishReadinessOrEraseAnswers()
    {
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var form = TerminalDefinitionFixture.Form();
        long revision = form.InputRevision;
        using var operation = new TerminalArtifactOperation(form, new ProtectedArtifactWriter(), Path.GetTempPath(),
            beforePreparation: async token =>
            {
                entered.SetResult();
                await release.Task.WaitAsync(token).ConfigureAwait(continueOnCapturedContext: true);
            });
        Task<TerminalPreparationOutcome> preparing = operation.PrepareAsync(cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That((await preparing.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).Code).IsEqualTo(TerminalPreparationCode.Cancelled);
        await Assert.That(operation.IsPrepared).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.Snapshot().Values.ContainsKey("token")).IsTrue();
        await Assert.That(operation.PublicationHistory).IsEmpty();
    }

    [Test]
    public async Task ReceiptGuidanceUsesExplicitLocaleAndPreservesTypedFacts()
    {
        var receipt = new ProtectedArtifactPublicationReceipt(Guid.NewGuid(),
            [new("config", ProtectedArtifactCommitResult.InstalledUnverified())], isSettled: true,
            ProtectedArtifactBundleCompletionCode.Completed);
        string english = TerminalStrings.FormatReceipt(receipt, 0, "en");
        string arabic = TerminalStrings.FormatReceipt(receipt, 0, "ar");
        await Assert.That(arabic).IsNotEqualTo(english);
        await Assert.That(TerminalStrings.FormatReceipt(receipt, 0, "fr")).IsEqualTo(english);
        await Assert.That(arabic).DoesNotContain("TargetChanged");
        await Assert.That(arabic).DoesNotContain("installation-established");
        await Assert.That(receipt.Outcomes[0].Result!.InstallationEstablished).IsTrue();
        await Assert.That(receipt.Outcomes[0].Result!.VerificationSucceeded).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task InstalledUnverifiedReceiptSurvivesCancellationAndPrivateClear(bool cleanupFailed)
    {
        using var form = TerminalDefinitionFixture.Form();
        using var cancellation = new CancellationTokenSource();
        TerminalArtifactOperation? active = null;
        using var operation = new TerminalArtifactOperation(form, new UnavailableWriter(available: true),
            "/synthetic/private-output", outcomeObserver: _ =>
            {
                cancellation.Cancel();
                active!.ClearPrivateState();
            }, publishBundle: (_, _, observe, token) =>
            {
                ProtectedArtifactCommitResult installed = ProtectedArtifactCommitResult.InstalledUnverified();
                var outcome = new ProtectedArtifactBundleOutcome("config",
                    cleanupFailed ? installed.WithCleanupFailure() : installed);
                observe(outcome);
                token.ThrowIfCancellationRequested();
                return Task.FromResult(new TerminalArtifactResult([outcome]));
            });
        active = operation;
        operation.ArtifactId = "environment";
        operation.ToggleCurrentArtifact();
        await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
        await Assert.That(async () => await operation.ExecuteAsync(cancellation.Token).ConfigureAwait(continueOnCapturedContext: true)).Throws<OperationCanceledException>();
        ProtectedArtifactPublicationReceipt receipt = operation.PublicationHistory.Single();
        await Assert.That(receipt.CompletionCode).IsEqualTo(ProtectedArtifactBundleCompletionCode.Cancelled);
        await Assert.That(receipt.Outcomes[0].Result!.InstallationEstablished).IsTrue();
        await Assert.That(receipt.Outcomes[0].Result!.VerificationSucceeded).IsFalse();
        await Assert.That(receipt.CleanupFailed).IsEqualTo(cleanupFailed);
        await Assert.That(receipt.Outcomes[1].Result).IsNull();
        await Assert.That(operation.IsPrepared).IsFalse();
        await Assert.That(form.Snapshot().Values.ContainsKey("token")).IsFalse();
        string status = TerminalStrings.FormatReceipt(receipt, 0);
        await Assert.That(status).Contains(TerminalStrings.Get("InstallationEstablished"));
        await Assert.That(status).Contains(TerminalStrings.Get("VerificationFailed"));
        await Assert.That(status).Contains(TerminalStrings.Get("CurrentIntegrityNotGuaranteed"));
        await Assert.That(status).DoesNotContain(TerminalStrings.Get("ProtectedDraftSaved"));
        await Assert.That(status).DoesNotContain("privateValue");
        await Assert.That(status).DoesNotContain("/synthetic/private-output");
        await Assert.That(TerminalStrings.FormatReceipt(receipt, 1)).Contains(TerminalStrings.Get("NotAttempted"));
        await Assert.That(TerminalStrings.FormatClosingReceipt(receipt)).Contains(TerminalStrings.Get("InstallationEstablished"));
    }

    [Test]
    public async Task UnexpectedFailureRetainsAnUncertainValueFreeReceipt()
    {
        using var form = TerminalDefinitionFixture.Form();
        using var operation = new TerminalArtifactOperation(form, new UnavailableWriter(available: true), Path.GetTempPath(),
            _ => throw new InvalidOperationException("synthetic-private-path"));
        await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
        await Assert.That(async () => await operation.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true)).Throws<InvalidOperationException>();
        ProtectedArtifactPublicationReceipt receipt = operation.PublicationHistory.Single();
        await Assert.That(receipt.Failed).IsTrue();
        await Assert.That(receipt.IsUnknown).IsTrue();
        await Assert.That(receipt.IsSettled).IsTrue();
        await Assert.That(receipt.Outcomes[0].Result).IsNull();
        string status = TerminalStrings.FormatReceipt(receipt, 0);
        await Assert.That(status).Contains(TerminalStrings.Get("PublicationFailed"));
        await Assert.That(status).Contains(TerminalStrings.Get("PublicationUnknown"));
        await Assert.That(status).DoesNotContain("synthetic-private-path");
    }

    [Test]
    public async Task HistoryIsBoundedCopiedAndClearedOnlyOnFinalDisposal()
    {
        using var form = TerminalDefinitionFixture.Form();
        using var operation = new TerminalArtifactOperation(form, new UnavailableWriter(), Path.GetTempPath());
        var attempts = new List<Guid>();
        for (int attempt = 0; attempt < 18; attempt++)
        {
            await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
            await operation.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            attempts.Add(operation.PublicationHistory[^1].AttemptId);
        }
        IReadOnlyList<ProtectedArtifactPublicationReceipt> snapshot = operation.PublicationHistory;
        await Assert.That(operation.LatestPublication!.AttemptId).IsEqualTo(attempts[^1]);
        await Assert.That(snapshot).Count().IsEqualTo(16);
        await Assert.That(snapshot.Select(item => item.AttemptId).Distinct()).Count().IsEqualTo(16);
        await Assert.That(snapshot.Select(item => item.AttemptId).SequenceEqual(attempts.Skip(2))).IsTrue();
        await Assert.That(snapshot.All(item => item.IsSettled && item.Outcomes.Count == 1 &&
            item.Outcomes[0].Result?.Status == ProtectedArtifactStatus.UnsupportedPlatform)).IsTrue();
        operation.ClearPrivateState();
        await Assert.That(operation.PublicationHistory).Count().IsEqualTo(16);
        operation.Dispose();
        await Assert.That(operation.PublicationHistory).IsEmpty();
        await Assert.That(operation.LatestPublication).IsNull();
        await Assert.That(snapshot).Count().IsEqualTo(16);
        ProtectedArtifactBundleOutcome[] callerOwned = [new("declared", ProtectedArtifactCommitResult.InstalledVerified())];
        var receipt = new ProtectedArtifactPublicationReceipt(Guid.NewGuid(), callerOwned, isSettled: true);
        var result = new TerminalArtifactResult(callerOwned);
        callerOwned[0] = new("changed", null);
        await Assert.That(receipt.Outcomes[0].ArtifactId).IsEqualTo("declared");
        await Assert.That(result.Outcomes[0].Result!.Succeeded).IsTrue();
    }

    [Test]
    public async Task DrainingPublicationCannotRestartAndUnknownRemainsDistinctFromUnattempted()
    {
        using var form = TerminalDefinitionFixture.Form();
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var operation = new TerminalArtifactOperation(form, new UnavailableWriter(available: true), Path.GetTempPath(),
            async _ => { reached.TrySetResult(); await release.Task.ConfigureAwait(continueOnCapturedContext: true); });
        using var cancellation = new CancellationTokenSource();
        await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
        Task execution = operation.ExecuteAsync(cancellation.Token);
        try
        {
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
            operation.ClearPrivateState();
            await Assert.That(operation.IsPublishing).IsTrue();
            await Assert.That((await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)).Code).IsEqualTo(TerminalPreparationCode.Retired);
            await Assert.That(async () => { await operation.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true); }).Throws<InvalidOperationException>();
            operation.MarkPublicationUnknown();
            await Assert.That(operation.CurrentPublication!.IsUnknown).IsTrue();
            await Assert.That(ReferenceEquals(objA: operation.LatestPublication, objB: operation.CurrentPublication)).IsTrue();
            await Assert.That(operation.CurrentPublication.IsSettled).IsFalse();
        }
        finally { release.TrySetResult(); }
        await Assert.That(async () => await execution.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).Throws<OperationCanceledException>();
        await Assert.That(operation.CurrentPublication).IsNull();
        await Assert.That(ReferenceEquals(objA: operation.LatestPublication, objB: operation.PublicationHistory[0])).IsTrue();
        await Assert.That(operation.PublicationHistory[0].IsSettled).IsTrue();
        await Assert.That(operation.PublicationHistory[0].Outcomes[0].Result).IsNull();
        await Assert.That(operation.PublicationHistory[0].CompletionCode).IsEqualTo(ProtectedArtifactBundleCompletionCode.Cancelled);
    }

    [Test]
    public async Task ObserverFailurePreservesRealCommittedFileAndStopsFollowingCommits()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Directory.CreateTempSubdirectory("terminal-observer-").FullName;
        try
        {
            using var form = TerminalDefinitionFixture.Form();
            using var operation = new TerminalArtifactOperation(form, new ProtectedArtifactWriter(), directory,
                outcomeObserver: _ => throw new InvalidOperationException("synthetic-private-exception"));
            operation.ArtifactId = "environment";
            operation.ToggleCurrentArtifact();
            await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
            await operation.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            ProtectedArtifactPublicationReceipt receipt = operation.PublicationHistory.Single();
            await Assert.That(receipt.CompletionCode).IsEqualTo(ProtectedArtifactBundleCompletionCode.ObserverFailed);
            await Assert.That(receipt.Outcomes[0].Result!.InstallationEstablished).IsTrue();
            await Assert.That(receipt.Outcomes[0].Result!.VerificationSucceeded).IsTrue();
            await Assert.That(receipt.Outcomes[1].Result).IsNull();
            await Assert.That(receipt.ToString()).DoesNotContain("synthetic-private-exception");
            await Assert.That(Directory.GetFiles(directory)).Count().IsEqualTo(1);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    public async Task CancelledCommittedPrefixRemainsHistoricalWithoutRestoringPrivateState(int prefix)
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Directory.CreateTempSubdirectory("terminal-receipt-").FullName;
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using var form = TerminalDefinitionFixture.Form();
            int written = 0;
            using var operation = new TerminalArtifactOperation(form, new ProtectedArtifactWriter(), directory,
                async token =>
                {
                    if (prefix != 0) return;
                    reached.TrySetResult();
                    await release.Task.WaitAsync(token).ConfigureAwait(continueOnCapturedContext: true);
                }, outcome =>
                {
                    if (outcome.Result is not { InstallationEstablished: true } || ++written != prefix) return;
                    reached.TrySetResult();
                    release.Task.GetAwaiter().GetResult();
                });
            operation.ArtifactId = "environment";
            operation.ToggleCurrentArtifact();
            using var session = new PresentationSession(new StrongReferenceMessenger());
            WorkspaceId.TryCreate("definition", out var id);
            using var workspace = session.CreateWorkspace(id, operation);
            workspace.Activate();
            await Assert.That(operation.AdoptPreparation(await operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
            Task execution = Task.Run(() => workspace.ExecuteAsync(Guid.NewGuid()));
            try
            {
                await reached.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
                workspace.Cancel();
                operation.ClearPrivateState();
            }
            finally { release.TrySetResult(); }
            await execution.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await workspace.WaitForPendingOperationsAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(operation.PublicationHistory).Count().IsEqualTo(1);
            ProtectedArtifactPublicationReceipt receipt = operation.PublicationHistory[0];
            await Assert.That(receipt.IsSettled).IsTrue();
            await Assert.That(receipt.Outcomes.Count(item => item.Result is { InstallationEstablished: true })).IsEqualTo(prefix);
            await Assert.That(workspace.Output).IsEmpty();
            await Assert.That(workspace.Result).IsNull();
            await Assert.That(operation.IsPrepared).IsFalse();
            await Assert.That(form.Snapshot().Values.ContainsKey("token")).IsFalse();
            await Assert.That(receipt.ToString()).DoesNotContain("privateValue");
            await Assert.That(receipt.ToString()).DoesNotContain(directory);
            await Assert.That(Directory.GetFiles(directory)).Count().IsEqualTo(prefix);
            if (prefix > 0)
            {
                string path = Path.Combine(path1: directory, path2: "config.json");
                await Assert.That(await File.ReadAllTextAsync(path).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("""{"name":"sample","token":"privateValue"}""");
                await Assert.That(File.GetUnixFileMode(path)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            release.TrySetResult();
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class UnavailableWriter(bool available = false) : IProtectedArtifactWriter
    {
        public bool IsAvailable => available;
        public Task<ProtectedArtifactPreparation> PrepareAsync(Configurator.Core.ArtifactKind kind, string targetPath,
            ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
