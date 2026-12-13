namespace Configurator.Desktop.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Artifacts;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.ViewModels.Items;
using Configurator.Desktop.Views.Panels;
using Configurator.Desktop.Views.Windows;

internal sealed class DesktopOutputReviewTests
{
    public static Avalonia.AppBuilder BuildAvaloniaApp() => DesktopApplicationTests.BuildAvaloniaApp();

    [Test]
    [NotInParallel]
    public async Task ReviewShowsPendingPublicationUntilTheWriterSettles()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var shell = DesktopTestContext.Root(async (_, _, _) =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
                return ProtectedArtifactCommitResult.InstalledVerified();
            }, protectedOutputAvailable: true);
            using var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
                shell.Navigation.Layout.ReviewCommand.Execute(null);
                var review = window.GetVisualDescendants().OfType<ArtifactPublicationView>().Single();
                var cancel = review.FindNamedControl<Button>("CancelReviewWork");
                var discard = review.FindNamedControl<Button>("DiscardReviewPreparation");
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Background);
                bool initiallyQuiet = cancel is { IsEffectivelyVisible: false } &&
                    discard is { IsEffectivelyVisible: false };
                await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Background);
                bool discarded = false;
                if (discard is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true, Command: { } discardCommand })
                {
                    discardCommand.Execute(null);
                    discarded = !shell.Publisher.CanSaveSelection && shell.Status == "review-preparation-discarded";
                    await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
                }
                var save = window.GetNamedControl<Button>("SaveSelection");
                var receipt = window.GetNamedControl<TextBlock>("PublicationReceipt");
                var history = window.GetNamedControl<ItemsControl>("PublicationHistory");
                string unknown = shell.Workspace.Strings["PublicationUnknown"];
                string settled = shell.Workspace.Strings["PublicationSettled"];
                string verified = shell.Workspace.Strings["PublicationVerified"];
                var saving = shell.Publisher.SaveSelectionCommand.ExecuteAsync(null);
                bool busy, disabled, receiptPending, canCancelWhileHeld, cancellationStillPending;
                try
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                    await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Background);
                    var pending = window.FindNamedControl<SukiUI.Controls.BusyArea>("PublicationPending");

                    busy = pending is { IsBusy: true, IsEffectivelyVisible: true };
                    disabled = !save.IsEffectivelyEnabled;
                    receiptPending = receipt.Text is { } pendingText &&
                        pendingText.Contains(unknown, StringComparison.Ordinal) &&
                        !pendingText.Contains(settled, StringComparison.Ordinal) &&
                        !pendingText.Contains(verified, StringComparison.Ordinal);
                    canCancelWhileHeld = cancel is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } &&
                        discard is { IsEffectivelyVisible: false };
                    if (canCancelWhileHeld)
                        cancel!.Command!.Execute(null);
                    await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Background);
                    cancellationStillPending = cancel is { IsEffectivelyVisible: false } &&
                        pending is { IsBusy: true } && !save.IsEffectivelyEnabled &&
                        shell.Status == "review-cancellation-requested";
                }
                finally
                {
                    release.TrySetResult();
                    await saving.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                }
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Background);
                string firstAttempt = shell.Publisher.LatestPublication!.AttemptId.ToString("N");
                bool noDuplicateFirstReceipt = history.Items.Count == 0;
                bool receiptSettled = receipt.Text is { } settledText &&
                    settledText.Contains(settled, StringComparison.Ordinal) &&
                    settledText.Contains(verified, StringComparison.Ordinal);
                await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
                await shell.Publisher.SaveSelectionCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Background);
                string secondAttempt = shell.Publisher.LatestPublication!.AttemptId.ToString("N");
                var historyItems = history.Items.OfType<string>().ToArray();
                return (busy, disabled, receiptPending, initiallyQuiet, discarded, canCancelWhileHeld, cancellationStillPending,
                    noLongerBusy: window.FindNamedControl<SukiUI.Controls.BusyArea>("PublicationPending") is { IsBusy: false },
                    receiptSettled,
                    noDuplicateFirstReceipt,
                    previousAttemptOnly: historyItems is [var previous] &&
                        previous.Contains(firstAttempt, StringComparison.Ordinal),
                    currentAttemptOnly: receipt.Text is { } current &&
                        current.Contains(secondAttempt, StringComparison.Ordinal) &&
                        !current.Contains(firstAttempt, StringComparison.Ordinal));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(observed.busy).IsTrue();
        await Assert.That(observed.disabled).IsTrue();
        await Assert.That(observed.receiptPending).IsTrue();
        await Assert.That(observed.initiallyQuiet).IsTrue();
        await Assert.That(observed.discarded).IsTrue();
        await Assert.That(observed.canCancelWhileHeld).IsTrue();
        await Assert.That(observed.cancellationStillPending).IsTrue();
        await Assert.That(observed.noLongerBusy).IsTrue();
        await Assert.That(observed.receiptSettled).IsTrue();
        await Assert.That(observed.noDuplicateFirstReceipt).IsTrue();
        await Assert.That(observed.previousAttemptOnly).IsTrue();
        await Assert.That(observed.currentAttemptOnly).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task ReviewExplainsUnavailableProtectedSaveWithoutOfferingAnOrdinaryWrite()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root(protectedOutputAvailable: false);
            using var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The Review fixture did not load.");
                shell.Navigation.Layout.ReviewCommand.Execute(null);
                var outcome = await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Background);
                var save = window.GetNamedControl<Button>("SaveSelection");
                var card = window.GetNamedControl<SukiUI.Controls.GlassCard>("CreateOnlySaveCard");
                var visible = card.GetVisualDescendants().OfType<TextBlock>()
                    .Where(text => text.IsEffectivelyVisible).Select(text => text.Text).ToArray();
                return (outcome, disabled: !save.IsEffectivelyEnabled,
                    reasonVisible: visible.Contains(shell.Workspace.Strings["ReviewSaveUnavailable"]),
                    ineligiblePromiseHidden: !visible.Contains(shell.Workspace.Strings["CreateOnlySaveCardDescription"]));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(observed.outcome).IsEqualTo(DesktopPreparationOutcome.Prepared);
        await Assert.That(observed.disabled).IsTrue();
        await Assert.That(observed.reasonVisible).IsTrue();
        await Assert.That(observed.ineligiblePromiseHidden).IsTrue();
    }

    [Test]
    public async Task MissingRequiredSecretCannotGrantCompletePreparedOutput()
    {
        JsonObject source = JsonNode.Parse(DesktopApplicationTests.Definition())!.AsObject();
        JsonObject metadata = source["configuration"]!["properties"]!["name"]!["x-configurator"]!.AsObject();
        metadata["sensitivity"] = "secret";
        metadata.Remove("initialValue");
        using var shell = DesktopTestContext.Root();
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Encoding.UTF8.GetBytes(source.ToJsonString())).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Invalid);
        await Assert.That(shell.Publisher.Preparation).IsNull();
        await Assert.That(shell.Publisher.CanSaveSelection).IsFalse();
        await Assert.That(await shell.Publisher.SaveSelectionAsync().ConfigureAwait(continueOnCapturedContext: true)).IsNull();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ImportSourceChangesPreserveExportsAndRetireCurrentOrPendingComparison(bool pending)
    {
        using var shell = DesktopTestContext.Root();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.FileName = "chosen.json";
        await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
        var preparation = shell.Publisher.Preparation;
        var supplied = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        byte[] bytes = """{"name":"synthetic-import"}"""u8.ToArray();
        Task<bool> comparison = shell.ImportReview.CompareAsync(_ => supplied.Task);
        if (!pending)
        {
            supplied.SetResult(bytes);
            await Assert.That(await comparison.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        }
        shell.Publisher.ArtifactId = "yaml";
        supplied.TrySetResult(bytes);
        bool accepted = await comparison.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(ReferenceEquals(objA: preparation, objB: shell.Publisher.Preparation)).IsTrue();
        await Assert.That(shell.Publisher.SelectedArtifactIds.Count).IsEqualTo(1);
        await Assert.That(shell.Publisher.SelectedArtifactIds[0]).IsEqualTo("config");
        await Assert.That(shell.Publisher.FileName).IsEqualTo("chosen.json");
        if (pending) await Assert.That(accepted).IsFalse();
        await Assert.That(shell.Workspace.Form!.ImportComparison).IsNull();
        await Assert.That(shell.ImportReview.CanFillImportFields).IsFalse();
        await Assert.That(bytes.All(value => value == 0)).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SelectionUsesSingleOverrideOrDeclaredBundleNamesAndConsumesReadiness(bool multiple)
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Directory.CreateTempSubdirectory("configurator-output-review-").FullName;
        try
        {
            using var shell = DesktopTestContext.Root(outputDirectory: directory);
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
            if (multiple) shell.Publisher.SelectArtifact("environment", selected: true);
            shell.Publisher.FileName = "chosen.json";
            shell.Publisher.ArtifactId = "yaml";
            await Assert.That(shell.Publisher.FileName).IsEqualTo("chosen.json");
            await Assert.That(shell.Publisher.SelectedArtifactIds[0]).IsEqualTo("config");
            string unevaluated = shell.Publisher.ArtifactSelections.Single(item => item.Id == "config").PreparationStatus;
            await Assert.That(await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
            await Assert.That(shell.Publisher.ArtifactSelections.Single(item => item.Id == "config").PreparationStatus)
                .IsNotEqualTo(unevaluated);
            await Assert.That(Directory.GetFiles(directory)).IsEmpty();
            ProtectedArtifactPublicationReceipt? receipt = await shell.Publisher.SaveSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(receipt).IsNotNull();
            await Assert.That(receipt!.IsSettled).IsTrue();
            await Assert.That(receipt.Outcomes.Count).IsEqualTo(multiple ? 2 : 1);
            await Assert.That(receipt.Outcomes.All(outcome => outcome.Result is { Succeeded: true })).IsTrue();
            await Assert.That(File.Exists(Path.Combine(path1: directory, path2: multiple ? "service.json" : "chosen.json"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(path1: directory, path2: "service.env"))).IsEqualTo(multiple);
            await Assert.That(shell.Publisher.CanSaveSelection).IsFalse();
            await Assert.That(shell.Publisher.ArtifactSelections.Single(item => item.Id == "config").PreparationStatus)
                .IsEqualTo(unevaluated);
            await Assert.That(await shell.Publisher.SaveSelectionAsync().ConfigureAwait(continueOnCapturedContext: true)).IsNull();
            await Assert.That(shell.Publisher.PublicationHistory.Count).IsEqualTo(1);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    public async Task EmptyExportSelectionCannotPrepareOrGrantSaveFromReviewStage()
    {
        using var shell = DesktopTestContext.Root();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.SelectArtifact("config", selected: false);
        shell.Navigation.Layout.ReviewCommand.Execute(null);
        await Assert.That(shell.Publisher.SelectedArtifactIds.Count).IsEqualTo(0);
        await Assert.That(shell.Publisher.CanPrepare).IsFalse();
        await Assert.That(shell.Publisher.CanSave).IsFalse();
        await Assert.That(shell.Publisher.ArtifactId).IsEqualTo("config");
    }

    [Test]
    [NotInParallel]
    public async Task ReviewExposesOnePreparationAndOneDeliberateSaveForSelectedOutputs()
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true);
                shell.Navigation.Layout.ReviewCommand.Execute(null);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                return (prepare: window.FindNamedControl<Button>("PrepareSelection") is { IsVisible: true },
                    save: window.FindNamedControl<Button>("SaveSelection") is { IsEffectivelyEnabled: false },
                    declaredName: window.GetLogicalDescendants().OfType<TextBlock>().Any(control =>
                        control.DataContext is ArtifactSelectionViewModel { Id: "config" } &&
                        control.Text == "service.json" && control.IsEffectivelyVisible),
                    format: window.GetLogicalDescendants().OfType<TextBlock>().Any(control =>
                        control.DataContext is ArtifactSelectionViewModel { Id: "config" } &&
                        control.Text == "json" && control.IsEffectivelyVisible),
                    selected: shell.Publisher.SelectedArtifactIds.ToArray());
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.prepare).IsTrue();
        await Assert.That(result.save).IsTrue();
        await Assert.That(result.declaredName).IsTrue();
        await Assert.That(result.format).IsTrue();
        await Assert.That(result.selected.Length).IsEqualTo(1);
        await Assert.That(result.selected[0]).IsEqualTo("config");
    }
}
