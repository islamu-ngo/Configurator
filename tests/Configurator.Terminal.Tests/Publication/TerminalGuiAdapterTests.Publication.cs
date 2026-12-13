namespace Configurator.Terminal.Tests;

using Configurator.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using global::Terminal.Gui.Input;
using global::Terminal.Gui.Views;

internal sealed partial class TerminalGuiAdapterTests
{
    [Test]
    [NotInParallel]
    public async Task CloseBeforeQueuedSaveDisplayRetainsOneVerifiedOutcomeAndSuccessfulExit()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Directory.CreateTempSubdirectory("terminal-queued-save-").FullName;
        try
        {
            using var harness = new Harness(initialize: true, directory: directory, manualDispatch: true);
            harness.Window.Prepare();
            await harness.Window.PreparationCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            harness.DrainCallbacks();
            harness.Window.Save();
            await harness.Window.SaveCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            harness.Window.RequestStopFromSignal();
            harness.DrainCallbacks();
            await harness.Window.ShutdownCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            harness.DrainCallbacks();

            var receipt = harness.Operation.PublicationHistory.Single();
            await Assert.That(receipt.Outcomes.Single().Result!.VerificationSucceeded).IsTrue();
            await Assert.That(harness.Window.StatusText).DoesNotContain("privateValue");
            await Assert.That(harness.Secret.Count).IsEqualTo(0);
            await Assert.That(harness.Operation.IsPrepared).IsFalse();
            await Assert.That(harness.Window.ExitCode).IsEqualTo(0);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    [NotInParallel]
    public async Task NativePrepareAndSaveButtonsUseTheSharedWorkspace()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-native-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            using var harness = new Harness(initialize: true, directory: directory, manualDispatch: true);
            var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            harness.Workspace.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(PresentationWorkspace.IsBusy) && !harness.Workspace.IsBusy)
                    settled.TrySetResult();
            };
            Button prepare = harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get("PreparePreview"));
            Button save = harness.Window.SubViews.OfType<Button>().Single(button => button.Text == TerminalStrings.Get("SaveProtected"));
            await Assert.That(prepare.InvokeCommand(Command.Accept)).IsTrue();
            await harness.Window.PreparationCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            harness.DrainCallbacks();
            await Assert.That(harness.Operation.IsPrepared).IsTrue();
            await Assert.That(harness.Window.StatusText).DoesNotContain("privateValue");
            await Assert.That(save.InvokeCommand(Command.Accept)).IsTrue();
            await settled.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(path1: directory, path2: "config.json")).ConfigureAwait(continueOnCapturedContext: true))
                .IsEqualTo("""{"name":"sample","token":"privateValue"}""");
            await Assert.That(harness.Secret.Count).IsEqualTo(0);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    [NotInParallel]
    [Arguments("2")]
    [Arguments("synthetic-invalid-draft")]
    public async Task CompareAndFindingControlsPreserveTheActualEditorAndPreparedState(string text)
    {
        string directory = Directory.CreateTempSubdirectory("terminal-comparison-").FullName;
        try
        {
            string input = Path.Combine(path1: directory, path2: "existing.json");
            await File.WriteAllTextAsync(path: input, contents: """{"count":"synthetic-private-import"}""").ConfigureAwait(continueOnCapturedContext: true);
            var source = EditingSource("""
                "count":{"title":"Count","type":"integer","x-configurator":{"sensitivity":"public","detail":"basic"}}
                """);
            source["outputs"]!["config.json"]!["projection"] = System.Text.Json.Nodes.JsonNode.Parse("""
                {"op":"object","members":{"count":{"op":"copy","reference":{"scope":"root","path":"/count"}}}}
                """);
            using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(
                System.Text.Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
            form.SetValue(["count"], System.Text.Json.JsonSerializer.SerializeToElement(1));
            using var harness = new Harness(initialize: true, form: form, directory: directory, manualDispatch: true);
            harness.Window.PublicInput.Text = text;
            AnswerSnapshot original = form.Snapshot();
            bool prepared = harness.Operation.AdoptPreparation(await harness.Operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true)) == TerminalPreparationCode.Ready;
            TextField path = harness.Window.ImportPathInput;
            path.Text = input;
            Button compare = harness.Window.SubViews.OfType<Button>()
                .Single(button => button.Text == TerminalStrings.Get("ImportSelected"));
            await Assert.That(compare.InvokeCommand(Command.Accept)).IsTrue();
            await harness.CompleteImport().ConfigureAwait(continueOnCapturedContext: true);

            await Assert.That(form.ImportComparison).IsNotNull();
            await Assert.That(form.InputRevision).IsEqualTo(original.InputRevision);
            await Assert.That(form.Snapshot().Values["count"].GetRawText()).IsEqualTo(original.Values["count"].GetRawText());
            await Assert.That(harness.Window.PublicInput.Text).IsEqualTo(text);
            await Assert.That(harness.Operation.IsPrepared).IsEqualTo(prepared);
            Button next = harness.Window.SubViews.OfType<Button>()
                .Single(button => button.Text == TerminalStrings.Get("NextFinding"));
            await Assert.That(next.InvokeCommand(Command.Accept)).IsTrue();
            await Assert.That(form.InputRevision).IsEqualTo(original.InputRevision);
            await Assert.That(harness.Window.PublicInput.Text).IsEqualTo(text);
            await Assert.That(harness.Window.StatusText).DoesNotContain("synthetic-private-import");
            await Assert.That(harness.Operation.IsPrepared).IsEqualTo(prepared);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    [NotInParallel]
    public async Task NativeImportAndOutputSelectionPrepareTheDeclaredBundleWithoutRenderingPrivateAnswers()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-guided-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            string source = Path.Combine(path1: directory, path2: "existing.json");
            await File.WriteAllTextAsync(path: source, contents: """{"name":"sample","token":"privateValue"}""").ConfigureAwait(continueOnCapturedContext: true);
            using var harness = new Harness(initialize: true, empty: true, directory, manualDispatch: true);
            TextField importPath = harness.Window.ImportPathInput;
            importPath.Text = source;
            Button import = harness.Window.SubViews.OfType<Button>()
                .Single(button => button.Text == TerminalStrings.Get("FillFields"));
            await Assert.That(import.InvokeCommand(Command.Accept)).IsTrue();
            await harness.CompleteImport().ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(harness.Form.Snapshot().Values["token"].GetString()).IsEqualTo("privateValue");
            Button cycle = harness.Window.SubViews.OfType<Button>()
                .Single(button => button.Text == TerminalStrings.Get("Artifact"));
            Button select = harness.Window.SubViews.OfType<Button>()
                .Single(button => button.Text == TerminalStrings.Get("SelectOutput"));
            await Assert.That(cycle.InvokeCommand(Command.Accept)).IsTrue();
            await Assert.That(select.InvokeCommand(Command.Accept)).IsTrue();
            await Assert.That(harness.Operation.AdoptPreparation(harness.Operation.PrepareAsync().GetAwaiter().GetResult())).IsEqualTo(TerminalPreparationCode.Ready);
            await Assert.That(harness.Window.StatusText).DoesNotContain("privateValue");
            await harness.Workspace.ExecuteAsync(Guid.NewGuid()).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(Directory.EnumerateFiles(directory).Select(Path.GetFileName))
                .Contains("config.json");
            await Assert.That(Directory.EnumerateFiles(directory).Select(Path.GetFileName))
                .Contains("config.env");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    [NotInParallel]
    public async Task ConflictingNativeImportLeavesAnswersAndStatusValueFree()
    {
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-import-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            string source = Path.Combine(path1: directory, path2: "existing.json");
            await File.WriteAllTextAsync(path: source, contents: """{"name":"sample","token":"differentPrivateValue"}""").ConfigureAwait(continueOnCapturedContext: true);
            using var harness = new Harness(initialize: true, directory: directory, manualDispatch: true);
            TextField importPath = harness.Window.ImportPathInput;
            importPath.Text = source;
            Button import = harness.Window.SubViews.OfType<Button>()
                .Single(button => button.Text == TerminalStrings.Get("FillFields"));
            await Assert.That(import.InvokeCommand(Command.Accept)).IsTrue();
            await harness.CompleteImport().ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(harness.Form.Snapshot().Values["token"].GetString()).IsEqualTo("privateValue");
            await Assert.That(harness.Window.StatusText).DoesNotContain("privateValue");
            await Assert.That(harness.Window.StatusText).DoesNotContain("differentPrivateValue");
            await Assert.That(harness.Window.StatusText).DoesNotContain(directory);
            await Assert.That(importPath.Text).IsEmpty();
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    [NotInParallel]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task ReceiptActionsRemainVisibleAndEnableOnlyForAvailableFacts(string locale)
    {
        using var form = TerminalDefinitionFixture.Form();
        form.SelectLocale(locale);
        using var harness = new Harness(initialize: true, form: form);
        Button outcome = harness.Window.SubViews.OfType<Button>()
            .Single(button => button.Text == TerminalStrings.Get(key: "NextOutcome", locale: locale));
        Button attempt = harness.Window.SubViews.OfType<Button>()
            .Single(button => button.Text == TerminalStrings.Get(key: "NextAttempt", locale: locale));
        await Assert.That(outcome.Visible && attempt.Visible).IsFalse();
        harness.Window.SubViews.OfType<Button>()
            .Single(button => button.Text == TerminalStrings.Get(key: "StageFiles", locale: locale)).InvokeCommand(Command.Accept);
        await Assert.That(outcome.Visible && attempt.Visible).IsTrue();
        await Assert.That(outcome.Enabled || attempt.Enabled).IsFalse();
        string initial = harness.Window.StatusText;
        outcome.InvokeCommand(Command.Accept);
        attempt.InvokeCommand(Command.Accept);
        await Assert.That(harness.Window.StatusText).IsEqualTo(initial);

        harness.Window.PresentReceipt(new(Guid.NewGuid(), [new("config", null)], isSettled: false));
        await Assert.That(outcome.Visible && attempt.Visible).IsTrue();
        await Assert.That(outcome.Enabled).IsFalse();
        await Assert.That(attempt.Enabled).IsTrue();
        harness.Window.PresentReceipt(new(Guid.NewGuid(),
            [new("config", ProtectedArtifactCommitResult.InstalledVerified()), new("yaml", null)], isSettled: true));
        await Assert.That(outcome.Visible && attempt.Visible && outcome.Enabled && attempt.Enabled).IsTrue();
        outcome.InvokeCommand(Command.Accept);
        await Assert.That(harness.Window.StatusText).Contains("yaml: " + TerminalStrings.Get(key: "NotAttempted", locale: locale));
    }

    [Test]
    [NotInParallel]
    public async Task PartialSaveStatusIdentifiesEachCommittedOutputAndManualRecovery()
    {
        using var harness = new Harness(initialize: true);
        harness.Window.SetStage(TerminalWorkbenchStage.FilesAndSave);
        var receipt = new ProtectedArtifactPublicationReceipt(Guid.NewGuid(),
        [
            new("config", ProtectedArtifactCommitResult.InstalledVerified()),
            new("environment", ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.TargetExists)),
            new("yaml", null)
        ], isSettled: true);
        harness.Window.PresentReceipt(receipt);
        Button next = harness.Window.SubViews.OfType<Button>()
            .Single(button => button.Text == TerminalStrings.Get("NextOutcome"));
        await Assert.That(next.Visible).IsTrue();
        string first = harness.Window.StatusText;
        await Assert.That(next.InvokeCommand(Command.Accept)).IsTrue();
        string second = harness.Window.StatusText;
        await Assert.That(next.InvokeCommand(Command.Accept)).IsTrue();
        string third = harness.Window.StatusText;
        await Assert.That(first).Contains("config: " + TerminalStrings.Get("OutputWritten"));
        await Assert.That(second).Contains("environment: " + TerminalStrings.Get("OutputTargetExists"));
        await Assert.That(third).Contains("yaml: " + TerminalStrings.Get("NotAttempted"));
        await Assert.That(first).Contains(TerminalStrings.Get("ManualRecovery"));
        await Assert.That(first).DoesNotContain("privateValue");
    }

    [Test]
    [NotInParallel]
    public async Task UnexpectedPublicationFaultAfterSuccessResetsExitCode()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Directory.CreateTempSubdirectory("terminal-fault-").FullName;
        int attempt = 0;
        try
        {
            using var harness = new Harness(initialize: true, directory: directory, manualDispatch: true,
                beforePublication: _ => ++attempt == 1 ? Task.CompletedTask
                    : throw new InvalidOperationException("synthetic-private-fault"));
            harness.Window.Prepare();
            await harness.Window.PreparationCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            harness.DrainCallbacks();
            harness.Window.Save();
            await harness.Window.SaveCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            harness.DrainCallbacks();
            await Assert.That(harness.Window.ExitCode).IsEqualTo(0);
            harness.Form.GetFieldEditor("token").Input.Text = "synthetic-retry";
            harness.Window.Prepare();
            await harness.Window.PreparationCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            harness.DrainCallbacks();
            harness.Window.Save();
            await harness.Window.SaveCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            harness.DrainCallbacks();
            await Assert.That(harness.Operation.PublicationHistory[^1].Failed).IsTrue();
            await Assert.That(harness.Window.StatusText).DoesNotContain("synthetic-private-fault");
            await Assert.That(harness.Window.ExitCode).IsEqualTo(4);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    [NotInParallel]
    public async Task SaveHistorySurvivesPrivateClearWithoutRestoringReadiness()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Directory.CreateTempSubdirectory("terminal-history-").FullName;
        try
        {
            using var harness = new Harness(initialize: true, directory: directory, manualDispatch: true);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                await Assert.That(harness.Operation.AdoptPreparation(await harness.Operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
                await harness.Operation.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
                harness.DrainCallbacks();
            }
            harness.Window.ClearPrivateState();
            harness.Window.SetStage(TerminalWorkbenchStage.FilesAndSave);
            Button history = harness.Window.SubViews.OfType<Button>()
                .Single(button => button.Text == TerminalStrings.Get("NextAttempt"));
            await Assert.That(history.Visible).IsTrue();
            await Assert.That(history.InvokeCommand(Command.Accept)).IsTrue();
            string first = harness.Window.StatusText;
            await Assert.That(history.InvokeCommand(Command.Accept)).IsTrue();
            string second = harness.Window.StatusText;
            await Assert.That(first + second).Contains("config: " + TerminalStrings.Get("OutputWritten"));
            await Assert.That(first + second).Contains("config: " + TerminalStrings.Get("OutputTargetExists"));
            await Assert.That(first + second).DoesNotContain("privateValue");
            await Assert.That(first + second).DoesNotContain(directory);
            await Assert.That(harness.Operation.IsPrepared).IsFalse();
            await Assert.That(harness.Workspace.Result).IsNull();
            await Assert.That(harness.Window.ExitCode).IsEqualTo(4);
            await Assert.That(harness.Window.SubViews.OfType<Button>()
                .Single(button => button.Text == TerminalStrings.Get("SaveProtected")).Enabled).IsFalse();
            await Assert.That(Directory.GetFiles(directory)).Count().IsEqualTo(1);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    [NotInParallel]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ClearOrSignalCancelsBeforeBundlePublication(bool signal)
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-cancel-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using var harness = new Harness(initialize: true, directory: directory,
                beforePublication: async token => { reached.TrySetResult(); await resume.Task.WaitAsync(token).ConfigureAwait(continueOnCapturedContext: true); },
                manualDispatch: true);
            await Assert.That(harness.Operation.AdoptPreparation(await harness.Operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
            Task execution = harness.Workspace.ExecuteAsync(Guid.NewGuid());
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            if (signal)
            {
                var cleared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                harness.Form.InputChanged += (_, _) =>
                {
                    if (harness.Form.GetFieldEditor("token").Input.Text.Length == 0)
                        cleared.TrySetResult();
                };
                harness.Window.RequestStopFromSignal();
                await harness.PumpUntil(cleared.Task).ConfigureAwait(continueOnCapturedContext: true);
            }
            else harness.Window.ClearPrivateState();
            await execution.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(harness.Workspace.IsBusy).IsFalse();
            await Assert.That(harness.Operation.IsPrepared).IsFalse();
            await Assert.That(harness.Form.GetFieldEditor("token").Input.Text).IsEmpty();
            await Assert.That(harness.Secret.Count).IsEqualTo(0);
            await Assert.That(Directory.EnumerateFiles(directory)).IsEmpty();
        }
        finally { Directory.Delete(directory); }
    }
}
