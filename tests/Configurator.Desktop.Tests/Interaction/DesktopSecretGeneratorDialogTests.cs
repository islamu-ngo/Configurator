namespace Configurator.Desktop.Tests;

using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Core.Definitions;
using Configurator.Core.Secrets;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Platform.Dialogs;
using Configurator.Desktop.Resources;
using Configurator.Desktop.ViewModels.Dialogs;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.Views.Dialogs;
using Configurator.Desktop.Views.Windows;
using Configurator.Presentation;

internal sealed class DesktopSecretGeneratorDialogTests
{
    public static AppBuilder BuildAvaloniaApp() => DesktopApplicationTests.BuildAvaloniaApp();

    [Test]
    [NotInParallel]
    public async Task ConfigureShowsAuthoredSecretLengthOnceWithTheCorrectUnit()
    {
        var hints = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            using var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                if (!await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(SecretOptionsDefinitionBytes()).ConfigureAwait(continueOnCapturedContext: true))
                    throw new InvalidOperationException("The secret guidance fixture did not load.");
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                return window.GetVisualDescendants().OfType<TextBlock>()
                    .Where(block => block.IsEffectivelyVisible && block.Text is not null)
                    .Select(block => block.Text!).ToArray();
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(hints.Count(text => text.Contains("At least 12", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(hints.Any(text => text.Contains("At least 12 Unicode characters", StringComparison.Ordinal))).IsTrue();
        await Assert.That(hints.Any(text => text.Contains("16–64 bytes", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task SecretGeneratorDialogViewModelEnforcesPasswordPolicyAndOnlyWritesSnapshotOnApply()
    {
        using var form = new DefinitionFormModel(SecretOptionsDefinition().Preparation, DefinitionSessionPrivacy.NativeComplete);
        DefinitionPath passwordPath = DefinitionPath.FromSegments(["password"]);
        using DefinitionSecretGeneratorSession? session = form.CreateSecretGeneratorSession(passwordPath);
        await Assert.That(session).IsNotNull();

        var clipboard = new RecordingClipboard();
        using var viewModel = new SecretGeneratorDialogViewModel(form, session!, new DesktopStrings("en"), clipboard);

        await Assert.That(viewModel.IsPasswordBased).IsTrue();
        await Assert.That(viewModel.IsByteTokenBased).IsFalse();
        await Assert.That(viewModel.CanGenerate).IsTrue();
        await Assert.That(viewModel.Bounds.MinLength).IsEqualTo(30);
        await Assert.That(viewModel.Bounds.MaxLength).IsEqualTo(64);
        await Assert.That(viewModel.Session.EstimatedEntropyBits >= 128).IsTrue();

        // Dropping length below the 128-bit floor must block generation without throwing.
        viewModel.LengthText = "20";
        await Assert.That(viewModel.Session.MeetsEntropyFloor).IsFalse();
        await Assert.That(viewModel.CanGenerate).IsFalse();
        await Assert.That(string.IsNullOrWhiteSpace(viewModel.ErrorText)).IsFalse();

        // Restoring valid bounds + adding an excluded character applies to generated preview cleanly.
        viewModel.LengthText = "36";
        viewModel.AdditionalForbiddenCharacters = "@#";
        await Assert.That(viewModel.CanGenerate).IsTrue();
        await Assert.That(viewModel.ErrorText).IsNull();

        DefinitionSecretOperationResult previewResult = await viewModel.GeneratePreviewAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(previewResult.Succeeded).IsTrue();
        await Assert.That(viewModel.HasPreview).IsTrue();
        await Assert.That(viewModel.CanApply).IsTrue();
        await Assert.That(viewModel.PreviewText.Length).IsEqualTo(36);
        await Assert.That(viewModel.PreviewText.Contains('@', StringComparison.Ordinal)).IsFalse();
        await Assert.That(viewModel.PreviewText.Contains('#', StringComparison.Ordinal)).IsFalse();

        // Preview must not leak into form answers or diagnostics prior to explicit Apply.
        await Assert.That(form.Snapshot().Values.ContainsKey("password")).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(0);

        await viewModel.CopyPreviewCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(clipboard.LastSecret).IsEqualTo(viewModel.PreviewText);
        await Assert.That(string.IsNullOrWhiteSpace(viewModel.ClipboardNotice)).IsFalse();
        await Assert.That(viewModel.ClipboardNotice!.Contains(viewModel.PreviewText, StringComparison.Ordinal)).IsFalse();

        string generatedPreview = viewModel.PreviewText;
        bool? requestedCloseResult = null;
        viewModel.RequestClose += (_, closedResult) => requestedCloseResult = closedResult;

        DefinitionSecretOperationResult applyResult = await viewModel.ApplyAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(applyResult.Succeeded).IsTrue();
        await Assert.That(requestedCloseResult).IsTrue();
        await Assert.That(form.Snapshot().Values["password"].GetString()).IsEqualTo(generatedPreview);
        await Assert.That(form.AnswerOrigin(["password"])).IsEqualTo(DefinitionAnswerOrigin.Generated);
        await Assert.That(viewModel.HasPreview).IsFalse();
        await Assert.That(viewModel.PreviewText).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task SecretGeneratorDialogViewModelSupportsVariableByteTokensAndClearsPreviewOnCancel()
    {
        using var form = new DefinitionFormModel(SecretOptionsDefinition().Preparation, DefinitionSessionPrivacy.NativeComplete);
        DefinitionPath tokenPath = DefinitionPath.FromSegments(["token"]);
        using DefinitionSecretGeneratorSession? session = form.CreateSecretGeneratorSession(tokenPath);
        await Assert.That(session).IsNotNull();

        using var viewModel = new SecretGeneratorDialogViewModel(form, session!, new DesktopStrings("en"));
        await Assert.That(viewModel.IsPasswordBased).IsFalse();
        await Assert.That(viewModel.IsByteTokenBased).IsTrue();
        await Assert.That(viewModel.ShowsByteLengthInput).IsTrue();

        viewModel.LengthText = "32";
        DefinitionSecretOperationResult previewResult = await viewModel.GeneratePreviewAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(previewResult.Succeeded).IsTrue();
        await Assert.That(viewModel.HasPreview).IsTrue();
        viewModel.ToggleRevealPreviewCommand.Execute(null);
        await Assert.That(viewModel.IsPreviewRevealed).IsTrue();

        bool? closedResult = null;
        viewModel.RequestClose += (_, result) => closedResult = result;
        viewModel.CancelCommand.Execute(null);

        await Assert.That(closedResult).IsFalse();
        await Assert.That(viewModel.HasPreview).IsFalse();
        await Assert.That(viewModel.PreviewText).IsEqualTo(string.Empty);
        await Assert.That(viewModel.IsPreviewRevealed).IsFalse();
        await Assert.That(form.Snapshot().Values.ContainsKey("token")).IsFalse();
    }

    [Test]
    public async Task SecretGeneratorDialogViewModelCancelsAndClearsWhenWorkspaceBecomesStale()
    {
        using var form = new DefinitionFormModel(SecretOptionsDefinition().Preparation, DefinitionSessionPrivacy.NativeComplete);
        DefinitionPath passwordPath = DefinitionPath.FromSegments(["password"]);
        using DefinitionSecretGeneratorSession session = form.CreateSecretGeneratorSession(passwordPath)!;

        using var viewModel = new SecretGeneratorDialogViewModel(form, session, new DesktopStrings("en"));
        await Assert.That((await viewModel.GeneratePreviewAsync().ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsTrue();
        await Assert.That(viewModel.HasPreview).IsTrue();

        bool? closedResult = null;
        viewModel.RequestClose += (_, result) => closedResult = result;

        // An unrelated edit invalidates the generation session revision.
        form.EditValue(["note"], "concurrent-edit");

        await Assert.That(closedResult).IsFalse();
        await Assert.That(viewModel.HasPreview).IsFalse();
        await Assert.That(viewModel.CanApply).IsFalse();
        await Assert.That(viewModel.PreviewText).IsEqualTo(string.Empty);
        await Assert.That(form.Snapshot().Values.ContainsKey("password")).IsFalse();
    }

    [Test]
    public async Task RevokingConsentRetiresTheVisibleGeneratorPreviewAndBlocksCopyAndApply()
    {
        using var form = new DefinitionFormModel(SecretOptionsDefinition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        using var session = form.CreateSecretGeneratorSession(["password"])!;
        var clipboard = new RecordingClipboard();
        using var dialog = new SecretGeneratorDialogViewModel(form, session, new DesktopStrings("en"), clipboard);
        await Assert.That((await dialog.GeneratePreviewAsync().ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsTrue();
        dialog.ToggleRevealPreviewCommand.Execute(null);
        await Assert.That(dialog.IsPreviewRevealed).IsTrue();
        await Assert.That(dialog.CopyPreviewCommand.CanExecute(null)).IsTrue();

        bool? closeResult = null;
        dialog.RequestClose += (_, result) => closeResult = result;
        form.SetSecretEntryEnabled(enabled: false);

        await Assert.That(closeResult).IsFalse();
        await Assert.That(dialog.IsPreviewRevealed).IsFalse();
        await Assert.That(dialog.HasPreview).IsFalse();
        await Assert.That(dialog.CopyPreviewCommand.CanExecute(null)).IsFalse();
        await dialog.CopyPreviewCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(clipboard.LastSecret).IsNull();
        await Assert.That((await dialog.ApplyAsync().ConfigureAwait(continueOnCapturedContext: true)).Succeeded).IsFalse();
        await Assert.That(form.Snapshot().Values.ContainsKey("password")).IsFalse();
    }

    [Test]
    public async Task StringFieldViewModelOpensInjectedSecretGeneratorDialogService()
    {
        var dialogService = new RecordingSecretGeneratorDialogService();
        using var shell = DesktopTestContext.Root(secretGeneratorDialog: dialogService);
        await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(SecretOptionsDefinitionBytes()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.Workspace.Form).IsNotNull();

        StringFieldViewModel passwordField = shell.Workspace.Fields
            .OfType<StringFieldViewModel>()
            .Single(field => field.Id == "password");

        await Assert.That(passwordField.HasSecretGeneration).IsTrue();
        await passwordField.OpenGeneratorCommand.ExecuteAsync(null).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(dialogService.OpenedPaths.Count).IsEqualTo(1);
        await Assert.That(dialogService.OpenedPaths[0].ToPointer()).IsEqualTo("/password");
    }

    [Test]
    [NotInParallel]
    public async Task CancelledSecretRequestDoesNotOpenOrChangeTheOwnerWorkspace()
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var form = new DefinitionFormModel(SecretOptionsDefinition().Preparation, DefinitionSessionPrivacy.NativeComplete);
            using var source = new CancellationTokenSource();
            await source.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
            int ownerRequests = 0;
            var service = new AvaloniaSecretGeneratorDialogService(() =>
            {
                ownerRequests++;
                return null;
            });

            var outcome = await service.OpenAsync(form, DefinitionPath.FromSegments(["password"]),
                new DesktopStrings("en"), cancellationToken: source.Token).ConfigureAwait(continueOnCapturedContext: true);
            return (outcome, ownerRequests, committed: form.Snapshot().Values.ContainsKey("password"));
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.outcome).IsNull();
        await Assert.That(result.ownerRequests).IsEqualTo(0);
        await Assert.That(result.committed).IsFalse();
    }

    [Test]
    [NotInParallel]
    [Arguments("background-cancel")]
    [Arguments("cancel-button")]
    [Arguments("dialog-close")]
    [Arguments("owner-close")]
    public async Task DismissalClosesOwnedWindowAndRetiresItsPreview(string dismissal)
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var form = new DefinitionFormModel(SecretOptionsDefinition().Preparation, DefinitionSessionPrivacy.NativeComplete);
            using var source = new CancellationTokenSource();
            var owner = new Window();
            owner.Show();
            try
            {
                var service = new AvaloniaSecretGeneratorDialogService(() => owner);
                var completion = service.OpenAsync(form, DefinitionPath.FromSegments(["password"]),
                    new DesktopStrings("en"), cancellationToken: source.Token);
                var dialog = owner.OwnedWindows.OfType<SecretGeneratorDialog>().Single();
                var model = (SecretGeneratorDialogViewModel)dialog.DataContext!;
                var preview = await model.GeneratePreviewAsync().ConfigureAwait(continueOnCapturedContext: true);
                Dispatcher.UIThread.RunJobs();
                var editor = dialog.GetNamedControl<TextBox>("GeneratedPreviewBox");
                bool ownModal = dialog.IsVisible && !completion.IsCompleted && preview.Succeeded && model.HasPreview;
                bool masked = editor.IsEffectivelyVisible && editor.PasswordChar != '\0' && dialog.Hosts.Count == 0;
                switch (dismissal)
                {
                    case "background-cancel": await Task.Run(source.Cancel).ConfigureAwait(continueOnCapturedContext: true); break;
                    case "cancel-button": dialog.GetNamedControl<Button>("CancelSecretGeneratorButton").Command!.Execute(null); break;
                    case "dialog-close": dialog.Close(); break;
                    case "owner-close": owner.Close(); break;
                    default: throw new ArgumentOutOfRangeException(nameof(dismissal));
                }
                var result = await completion.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                return (ownModal, masked, dismissed: result is null && owner.OwnedWindows.Count == 0,
                    retired: dialog.DataContext is null && !model.HasPreview && model.PreviewText.Length == 0,
                    unchanged: !form.Snapshot().Values.ContainsKey("password"));
            }
            finally { owner.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(observed.ownModal).IsTrue();
        await Assert.That(observed.masked).IsTrue();
        await Assert.That(observed.dismissed).IsTrue();
        await Assert.That(observed.retired).IsTrue();
        await Assert.That(observed.unchanged).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task CancellationAlreadyRequestedOnAnotherThreadWinsBeforeApply()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var form = new DefinitionFormModel(SecretOptionsDefinition().Preparation, DefinitionSessionPrivacy.NativeComplete);
            using var source = new CancellationTokenSource();
            var owner = new Window();
            owner.Show();
            try
            {
                var service = new AvaloniaSecretGeneratorDialogService(() => owner);
                var completion = service.OpenAsync(form, DefinitionPath.FromSegments(["password"]),
                    new DesktopStrings("en"), cancellationToken: source.Token);
                var dialog = owner.OwnedWindows.OfType<SecretGeneratorDialog>().Single();
                var model = (SecretGeneratorDialogViewModel)dialog.DataContext!;
                if (!(await model.GeneratePreviewAsync().ConfigureAwait(continueOnCapturedContext: true)).Succeeded)
                    throw new InvalidOperationException("The fixture did not generate a secret preview.");

                // Keep the dispatcher occupied until cancellation has been requested,
                // so its posted dialog callback cannot run before the Apply attempt.
                var cancel = new Thread(source.Cancel);
                cancel.Start();
                if (!cancel.Join(TimeSpan.FromSeconds(5)))
                    throw new TimeoutException("The cancellation thread did not finish.");

                var applied = await model.ApplyAsync().ConfigureAwait(continueOnCapturedContext: true);
                var result = await completion.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                return (applied.Succeeded, cancelled: result is null,
                    cleared: dialog.DataContext is null && !model.HasPreview && model.PreviewText.Length == 0,
                    unchanged: !form.Snapshot().Values.ContainsKey("password"));
            }
            finally { owner.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(observed.Succeeded).IsFalse();
        await Assert.That(observed.cancelled).IsTrue();
        await Assert.That(observed.cleared).IsTrue();
        await Assert.That(observed.unchanged).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task RealSecretGeneratorDialogGeneratesAppliesAndCancelsOnEscape()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var form = new DefinitionFormModel(SecretOptionsDefinition().Preparation, DefinitionSessionPrivacy.NativeComplete);
            DefinitionPath passwordPath = DefinitionPath.FromSegments(["password"]);
            using DefinitionSecretGeneratorSession generatorSession = form.CreateSecretGeneratorSession(passwordPath)!;

            using var viewModel = new SecretGeneratorDialogViewModel(form, generatorSession, new DesktopStrings("en"));
            var dialog = new SecretGeneratorDialog { DataContext = viewModel };
            var owner = new Window { Width = 900, Height = 700 };
            owner.Show();
            Dispatcher.UIThread.RunJobs();

            Task<bool> dialogTask = dialog.ShowDialog<bool>(owner);
            Dispatcher.UIThread.RunJobs();

            await viewModel.GeneratePreviewAsync().ConfigureAwait(continueOnCapturedContext: true);
            Dispatcher.UIThread.RunJobs();
            bool previewGeneratedBeforeCommit = viewModel.HasPreview && !form.Snapshot().Values.ContainsKey("password");

            // Escape closes and clears generated candidate without committing to form.
            dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, "\x1b");
            Dispatcher.UIThread.RunJobs();
            bool escapeResult = await dialogTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            bool snapshotCleanAfterEscape = !form.Snapshot().Values.ContainsKey("password") && !viewModel.HasPreview;

            owner.Close();
            Dispatcher.UIThread.RunJobs();
            return (previewGeneratedBeforeCommit, escapeResult, snapshotCleanAfterEscape);
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(observed.previewGeneratedBeforeCommit).IsTrue();
        await Assert.That(observed.escapeResult).IsFalse();
        await Assert.That(observed.snapshotCleanAfterEscape).IsTrue();
    }

    private sealed class RecordingClipboard : ISecretClipboardService
    {
        public string? LastSecret { get; private set; }

        public Task<bool> CopyAsync(string value)
        {
            LastSecret = value;
            return Task.FromResult(result: true);
        }
    }

    private sealed class RecordingSecretGeneratorDialogService : ISecretGeneratorDialogService
    {
        public List<DefinitionPath> OpenedPaths { get; } = [];

        public Task<DefinitionSecretOperationResult?> OpenAsync(
            DefinitionFormModel form,
            DefinitionPath path,
            DesktopStrings strings,
            ISecretClipboardService? clipboard = null,
            CancellationToken cancellationToken = default)
        {
            OpenedPaths.Add(path);
            return Task.FromResult<DefinitionSecretOperationResult?>(null);
        }
    }

    private static byte[] SecretOptionsDefinitionBytes() => Encoding.UTF8.GetBytes("""
    {
      "schemaVersion": "0.0.1",
      "profile": "bounded-v0.0.1",
      "familyId": "7d1a4c9f-4e11-45fa-92c0-18f71a6f7e33",
      "revision": 1,
      "project": {"id": "example", "name": "Example", "publisher": "example"},
      "applicationVersions": ["1"],
      "entryPoints": ["setup"],
      "locales": ["en"],
      "localization": {"defaultLocale": "en", "translations": {}},
      "requiredCapabilities": ["projection.copy", "projection.object", "schema.bounds", "schema.object", "schema.secret", "schema.string"],
      "presentation": {
        "defaultJourney": "setup",
        "sections": [{"id": "general", "title": "General", "pointers": ["/note", "/password", "/token"]}],
        "journeys": [{"id": "setup", "title": "Setup", "sections": ["general"]}]
      },
      "configuration": {
        "type": "object",
        "additionalProperties": false,
        "x-configurator": {"sensitivity": "public"},
        "properties": {
          "note": {
            "type": "string",
            "title": "Note",
            "x-configurator": {"sensitivity": "public", "detail": "basic"}
          },
          "password": {
            "type": "string",
            "title": "Password",
            "minLength": 12,
            "maxLength": 64,
            "x-configurator": {
              "sensitivity": "secret",
              "detail": "basic",
              "secret": {
                "kind": "password",
                "acquisition": "local",
                "constraints": {
                  "characterSet": "ascii-printable",
                  "allowWhitespace": false,
                  "minLowercase": 2,
                  "minUppercase": 2,
                  "minDigits": 2,
                  "minSymbols": 2,
                  "allowedSymbols": "!@#$",
                  "forbiddenCharacters": "0O"
                },
                "generation": {"length": 32}
              }
            }
          },
          "token": {
            "type": "string",
            "title": "Token",
            "x-configurator": {
              "sensitivity": "secret",
              "detail": "basic",
              "secret": {
                "kind": "opaque-token",
                "acquisition": "local",
                "encoding": "hex",
                "constraints": {"minBytes": 16, "maxBytes": 64},
                "generation": {"bytes": 32}
              }
            }
          }
        }
      },
      "artifacts": [{
        "id": "config",
        "format": "json",
        "fileName": "config.json",
        "targetUpdateMode": "create",
        "restartRequirement": "process",
        "projection": {"op": "object", "members": {"note": {"op": "copy", "reference": {"scope": "root", "path": "/note"}}}}
      }]
    }
    """);

    private static Definition SecretOptionsDefinition() => DefinitionCodec.ParseJson(SecretOptionsDefinitionBytes());
}
