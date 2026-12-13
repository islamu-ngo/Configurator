namespace Configurator.Desktop.Tests;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Configurator.Artifacts;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.ViewModels.Shell;

internal sealed partial class DesktopApplicationTests
{
    [Test]
    public async Task PendingExistingFileImportCannotReplaceLaterEdit()
    {
        var pending = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = Shell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
        Task<bool> import = shell.ImportReview.ImportAsync(_ => pending.Task);
        shell.Workspace.Form!.GetFieldEditor("name").Input.Text = "Later edit";
        pending.SetResult(Encoding.UTF8.GetBytes("{\"name\":\"Example service\"}"));
        await Assert.That(await import.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Workspace.Form.GetFieldEditor("name").Input.Text).IsEqualTo("Later edit");
        await Assert.That(shell.Status).DoesNotContain("Example service", StringComparison.Ordinal);
    }

    [Test]
    public async Task ChangingExistingFilePathDiscardsPendingImportWithoutChangingAnswers()
    {
        var pending = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = Shell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.ImportReview.ExistingFilePath = "first.json";
        Task<bool> import = shell.ImportReview.ImportAsync(_ => pending.Task);
        shell.ImportReview.ExistingFilePath = "second.json";
        pending.SetResult(Encoding.UTF8.GetBytes("{\"owner\":{\"name\":\"Synthetic private\"}}"));
        await Assert.That(await import.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true)).IsFalse();
        await Assert.That(shell.Status).IsEqualTo("inputs-changed");
        await Assert.That(shell.Workspace.Form!.GetFieldEditor("owner").Input.Text).IsEmpty();
    }

    [Test]
    [NotInParallel]
    public async Task SourceChangeAfterImportCommitDoesNotReportStaleReadyStatus()
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            shell.Workspace.Form!.InputChanged += (_, _) => shell.ImportReview.ExistingFilePath = "next.json";
            bool committed = await shell.ImportReview.ImportAsync(_ => Task.FromResult<ReadOnlyMemory<byte>>(
                Encoding.UTF8.GetBytes("{\"owner\":{\"name\":\"Synthetic private\"}}"))).ConfigureAwait(continueOnCapturedContext: true);
            return (committed, shell.Status,
                owner: shell.Workspace.Form.GetFieldEditor("owner").Input.Text);
        }).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.committed).IsTrue();
        await Assert.That(result.Status).IsEqualTo("inputs-changed");
        await Assert.That(result.owner).Contains("Synthetic private");
    }

    [Test]
    public async Task ExistingFileImportAppliesSupportedValuesWithoutShowingPrivateAnswer()
    {
        using var directory = new TemporaryDirectory();
        string marker = "Synthetic-" + Guid.CreateVersion7().ToString("N");
        string path = Path.Combine(path1: directory.Path, path2: "existing.json");
        await File.WriteAllTextAsync(path: path, contents: JsonSerializer.Serialize(new { owner = new { name = marker } })).ConfigureAwait(continueOnCapturedContext: true);
        using var shell = Shell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.ImportReview.ImportPurposeIndex = 1;
        shell.ImportReview.ExistingFilePath = path;
        await Assert.That(await shell.ImportReview.ImportFileAsync().ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        await Assert.That(shell.Status).IsEqualTo("import-ready");
        await Assert.That(shell.Status).DoesNotContain(marker, StringComparison.Ordinal);
        await Assert.That(shell.Workspace.Form!.GetFieldEditor("owner").Input.Text).Contains(marker);
    }

    [Test]
    public async Task DeclaredBundleSelectionAndCapabilityHaveValueFreeStatus()
    {
        using var shell = Shell();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.SelectArtifact("environment", selected: true);
        await Assert.That(await shell.Publisher.PrepareBundleAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        await Assert.That(shell.Publisher.SelectedArtifactIds).Contains("environment");
        await Assert.That(shell.Publisher.CanSaveBundle).IsTrue();
        await Assert.That(shell.Status).DoesNotContain("Example service", StringComparison.Ordinal);
        shell.Workspace.Form!.GetFieldEditor("name").Input.Text = "Later edit";
        await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
        using var blocked = DesktopTestContext.Root((_, _, _) =>
            Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified()), Path.GetTempPath(), protectedOutputAvailable: false);
        await blocked.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(blocked.Publisher.ProtectedSaveAvailable).IsFalse();
        await Assert.That(blocked.Publisher.CanSaveBundle).IsFalse();
    }

    [Test]
    public async Task ExistingBundleDestinationBlocksAllFilesAndRecoveryCreatesSelectedOutputs()
    {
        using var directory = new TemporaryDirectory();
        string existing = Path.Combine(path1: directory.Path, path2: "service.env");
        await File.WriteAllTextAsync(path: existing, contents: "EXISTING=unchanged\n").ConfigureAwait(continueOnCapturedContext: true);
        using var shell = DesktopTestContext.Root();
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.OutputDirectory = directory.Path;
        shell.Publisher.SelectArtifact("environment", selected: true);
        await Assert.That(await shell.Publisher.PrepareBundleAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        var blocked = await shell.Publisher.SaveBundleAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(blocked!.Succeeded).IsFalse();
        await Assert.That(shell.Status).StartsWith("bundle-save-blocked:");
        await Assert.That(File.Exists(Path.Combine(path1: directory.Path, path2: "service.json"))).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(existing).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo("EXISTING=unchanged\n");
        await Assert.That(shell.Status).DoesNotContain(directory.Path, StringComparison.Ordinal);
        File.Delete(existing);
        await Assert.That(await shell.Publisher.PrepareBundleAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        var saved = await shell.Publisher.SaveBundleAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(saved!.Succeeded).IsTrue();
        await Assert.That(File.Exists(Path.Combine(path1: directory.Path, path2: "service.json"))).IsTrue();
        await Assert.That(File.Exists(existing)).IsTrue();
        await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
    }

    [Test]
    public async Task EditingDuringBundlePublicationCancelsAndFencesItsResult()
    {
        using var directory = new TemporaryDirectory();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = DesktopTestContext.Root((_, _, _) =>
            Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified()), directory.Path, protectedOutputAvailable: true,
            async (artifacts, output, observe, cancellation) =>
            {
                started.SetResult();
                await finish.Task.ConfigureAwait(continueOnCapturedContext: true);
                return await ProtectedArtifactBundlePublisher.PublishAsync(new ProtectedArtifactWriter(),
                    artifacts, output, observe, cancellation).ConfigureAwait(continueOnCapturedContext: true);
            });
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
        shell.Publisher.SelectArtifact("environment", selected: true);
        await Assert.That(await shell.Publisher.PrepareBundleAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        Task<ProtectedArtifactBundleResult?> pending = shell.Publisher.SaveBundleAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        shell.Workspace.Form!.GetFieldEditor("name").Input.Text = "Later edit";
        finish.SetResult();
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result!.Succeeded).IsFalse();
        await Assert.That(shell.Status).IsEqualTo("inputs-changed");
        await Assert.That(File.Exists(Path.Combine(path1: directory.Path, path2: "service.json"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(path1: directory.Path, path2: "service.env"))).IsFalse();
        await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
    }

    [Test]
    public async Task PublisherIoFailureClearsBusyStateWithoutShowingPrivatePath()
    {
        string privatePath = "/synthetic/private/output";
        using var shell = DesktopTestContext.Root((_, _, _) =>
            Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified()), Path.GetTempPath(), protectedOutputAvailable: true,
            (_, _, _, _) => throw new IOException(privatePath));
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(await shell.Publisher.PrepareBundleAsync().ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(DesktopPreparationOutcome.Prepared);
        await Assert.That(await shell.Publisher.SaveBundleAsync().ConfigureAwait(continueOnCapturedContext: true)).IsNull();
        await Assert.That(shell.Status).IsEqualTo("bundle-save-blocked:IoFailure");
        await Assert.That(shell.Status).DoesNotContain(privatePath, StringComparison.Ordinal);
        await Assert.That(shell.Publisher.IsSaving).IsFalse();
        await Assert.That(shell.Publisher.CanSaveBundle).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task GuidedControlsExposeImportBundleAndProtectedCapability()
    {
        var result = await InWindow(window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            EnterReview(window, import: true);
            return (import: window.GetNamedControl<Button>("Import").IsVisible,
                bundle: window.GetNamedControl<Button>("PrepareSelection").IsVisible,
                capability: window.GetNamedControl<TextBlock>("ProtectedCapability").Text,
                selections: window.GetNamedControl<ItemsControl>("ArtifactSelections").ItemCount,
                saveEnabled: window.GetNamedControl<Button>("SaveSelection").IsEffectivelyEnabled,
                available: shell.Publisher.ProtectedSaveAvailable);
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.import).IsTrue();
        await Assert.That(result.bundle).IsTrue();
        await Assert.That(result.capability).IsNotNull();
        await Assert.That(result.selections).IsGreaterThan(0);
        await Assert.That(result.saveEnabled).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task RenderedComparisonDefaultsToReviewAndExposesNamedDeliberateAdoption()
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            EnterReview(window, import: true);
            ComboBox? purpose = window.FindNamedControl<ComboBox>("ImportPurpose");
            bool compared = (await shell.Workspace.Form!.CompareAsync("config",
                _ => Task.FromResult<ReadOnlyMemory<byte>>("""{"name":"private-comparison-sentinel"}"""u8.ToArray())).ConfigureAwait(continueOnCapturedContext: true)
                ).Succeeded;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Control? review = window.FindNamedControl<Control>("ImportComparison");
            Button? fill = review?.GetLogicalDescendants().OfType<Button>().SingleOrDefault(button => button.Name == "FillImportFields");
            Button? discard = review?.GetLogicalDescendants().OfType<Button>().SingleOrDefault(button => button.Name == "ClearImportComparison");
            bool leaked = review?.GetLogicalDescendants().OfType<TextBlock>().Any(block =>
                block.Text?.Contains("private-comparison-sentinel", StringComparison.Ordinal) == true) == true;
            return (defaultCompare: purpose?.SelectedIndex == 0, compared,
                visible: review?.IsVisible == true, fillNamed: fill is not null &&
                    !string.IsNullOrWhiteSpace(AutomationProperties.GetName(fill)) && fill.Command is not null,
                discardNamed: discard is not null && !string.IsNullOrWhiteSpace(AutomationProperties.GetName(discard)) &&
                    discard.Command is not null, leaked);
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.defaultCompare).IsTrue();
        await Assert.That(result.compared).IsTrue();
        await Assert.That(result.visible).IsTrue();
        await Assert.That(result.fillNamed).IsTrue();
        await Assert.That(result.discardNamed).IsTrue();
        await Assert.That(result.leaked).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task RenderedComparisonPagesBlockingFindingsWithoutRenderingPrivateMapKeys()
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(ViewModels.DefinitionEditingTests.Definition().CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
            EnterReview(window, import: true);
            byte[] input = JsonSerializer.SerializeToUtf8Bytes(new
            {
                named = Enumerable.Range(start: 0, count: 70).ToDictionary(index => "private-entry-" + index, _ => 0)
            });
            bool compared = await shell.ImportReview.CompareAsync(_ => Task.FromResult<ReadOnlyMemory<byte>>(input)).ConfigureAwait(continueOnCapturedContext: true);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var review = window.GetNamedControl<StackPanel>("ImportComparison");
            var items = review.GetLogicalDescendants().OfType<ItemsControl>().Single();
            int firstPage = items.ItemCount;
            bool blocked = review.GetLogicalDescendants().OfType<TextBlock>().Any(block =>
                block.Classes.Contains("blocking") && block.Foreground is Avalonia.Media.ISolidColorBrush brush &&
                brush.Color.R > brush.Color.G);
            Button next = review.GetLogicalDescendants().OfType<Button>().Single(button =>
                ReferenceEquals(objA: button.Command, objB: shell.ImportReview.NextImportPageCommand));
            next.Command!.Execute(null);
            window.UpdateLayout();
            int secondPage = items.ItemCount;
            bool previousEnabled = shell.ImportReview.PreviousImportPageCommand.CanExecute(null);
            bool leaked = review.GetLogicalDescendants().OfType<TextBlock>().Any(block =>
                block.Text?.Contains("private-entry-", StringComparison.Ordinal) == true);
            shell.ImportReview.ClearImportComparisonCommand.Execute(null);
            window.UpdateLayout();
            return (compared, firstPage, secondPage, blocked, previousEnabled, leaked,
                retired: !review.IsVisible && items.ItemCount == 0);
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.compared).IsTrue();
        await Assert.That(result.firstPage).IsEqualTo(32);
        await Assert.That(result.secondPage).IsEqualTo(32);
        await Assert.That(result.blocked).IsTrue();
        await Assert.That(result.previousEnabled).IsTrue();
        await Assert.That(result.leaked).IsFalse();
        await Assert.That(result.retired).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task RenderedImportRefreshesMaskedFieldWithoutDisplayingPrivateAnswer()
    {
        string marker = "Synthetic-" + Guid.CreateVersion7().ToString("N");
        byte[] content = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { owner = new { name = marker } }));
        var result = await InWindow(window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            bool imported = shell.ImportReview.ImportAsync(_ => Task.FromResult<ReadOnlyMemory<byte>>(content))
                .GetAwaiter().GetResult();
            Dispatcher.UIThread.RunJobs();
            return (success: imported, masked: Input<TextBox>(window, "Owner name").PasswordChar != '\0',
                displayed: Input<TextBox>(window, "Owner name").Text == marker,
                machineStatus: shell.Status,
                statusText: window.GetNamedControl<TextBlock>("Status").Text ?? string.Empty);
        }).ConfigureAwait(continueOnCapturedContext: true);
        CryptographicOperations.ZeroMemory(content);
        await Assert.That(result.machineStatus).IsEqualTo("import-ready");
        await Assert.That(string.IsNullOrWhiteSpace(result.statusText)).IsFalse();
        await Assert.That(result.statusText).IsNotEqualTo("import-ready");
        await Assert.That(result.success).IsTrue();
        await Assert.That(result.masked).IsTrue();
        await Assert.That(result.displayed).IsTrue();
        await Assert.That(result.statusText).DoesNotContain(marker, StringComparison.Ordinal);
    }
}
