namespace Configurator.Desktop.NativeHost;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Platform.Storage;
using Configurator.Desktop.Platform.Threading;
using Configurator.Desktop.ViewModels.Editors;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Panels;
using Configurator.Desktop.Views.Windows;

internal static partial class Program
{
    private static async Task CheckStandaloneEnvSchemaAsync()
    {
        _currentCheck = "standalone-env-schema";
        string directory = Directory.CreateTempSubdirectory("configurator-native-schema-").FullName;
        try
        {
            string path = Path.Combine(path1: directory, path2: "fixture.env.schema");
            string output = Path.Combine(path1: directory, path2: ".env");
            await File.WriteAllTextAsync(path: path, contents: "# @public\nLABEL=\n").ConfigureAwait(continueOnCapturedContext: true);
            var messenger = new StrongReferenceMessenger();
            var dialogs = new SchemaDialogs(path);
            using var loader = LocalDefinitionLoader(messenger, dialogs);
            using var workspace = new FormWorkspaceViewModel(messenger);
            using var publisher = new ArtifactPublisherViewModel(messenger, dialogs, new ProtectedArtifactWriter())
            {
                OutputDirectory = directory
            };
            using var import = new DesktopImportReviewViewModel(messenger, dialogs, publisher, DesktopLocalFiles.OpenRead, DesktopDispatcher.YieldDispatcherAsync, DesktopDispatcher.Deliver);
            using var shell = new DesktopShellViewModel(messenger, loader, workspace, publisher, import);
            using var window = new MainWindow { DataContext = shell };
            window.Show();
            try
            {
                _currentStep = "open-schema";
                await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
                var button = window.GetNamedControl<Button>("SelectEnvSchema");
                Require(button.Focus(NavigationMethod.Tab) && button.IsFocused, "schema-picker-focus");
                await ActionAsync(window, shell, "SelectEnvSchema", () => workspace.IsLocalWorkspace).ConfigureAwait(continueOnCapturedContext: true);
                Require(workspace.Form!.SelectLocale(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName),
                    "schema-locale");
                await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
                Require(window.GetNamedControl<TextBlock>("LocalWorkspaceDisclosure").IsEffectivelyVisible &&
                    !shell.OpenSavedProfileTaskCommand.CanExecute(null) && !shell.CopyWorkspaceDigestCommand.CanExecute(null),
                    "schema-disclosure-and-durable-actions");
                _currentStep = "answer-schema";
                Input<TextBox>(window, "Label").Text = "native-synthetic";
                await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
                shell.Navigation.Layout.Stage = DesktopWorkspaceStage.Review;
                await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
                Require(window.GetNamedControl<TextBlock>("LocalWorkspaceDisclosure").IsEffectivelyVisible,
                    "schema-review-disclosure");
                _currentStep = "prepare-schema";
                Require(await publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true) == DesktopPreparationOutcome.Prepared, "schema-prepare");
                _currentStep = "save-schema";
                var saved = await publisher.SaveSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
                Require(saved?.Outcomes.Single().Result?.VerificationSucceeded == true &&
                    await File.ReadAllTextAsync(output).ConfigureAwait(continueOnCapturedContext: true) == "LABEL=native-synthetic\n" &&
                    OperatingSystem.IsLinux() && File.GetUnixFileMode(output) == (UnixFileMode.UserRead | UnixFileMode.UserWrite),
                    "schema-protected-output");
                Pass();
            }
            finally { window.Close(); }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private sealed class SchemaDialogs(string path) : IStorageDialogService
    {
        public Task<StorageSelection<Uri>> SelectAsync(DesktopPathSelectionKind kind, CancellationToken cancellationToken = default) =>
            Task.FromResult(kind == DesktopPathSelectionKind.EnvSchema
                ? new StorageSelection<Uri>(StorageSelectionStatus.Selected, new Uri(path))
                : new StorageSelection<Uri>(StorageSelectionStatus.Cancelled));

        public Task<StorageSelection<BoundedFileInput>> ReadImportAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new StorageSelection<BoundedFileInput>(StorageSelectionStatus.Cancelled));
    }

    private static async Task CheckOpenWorkspaceCardAsync(MainWindow window, DesktopShellViewModel shell)
    {
        _currentStep = "open-active-workspace-card";
        var admitted = shell.Workspace.Form ?? throw new QualificationException("open-card-workspace-missing");
        shell.Navigation.Layout.OpenCommand.Execute(null);
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);

        var open = window.GetVisualDescendants().OfType<DefinitionLoaderView>().Single(view => view.IsEffectivelyVisible);
        var scroll = window.GetNamedControl<ScrollViewer>("WorkspaceScroll");
        scroll.Offset = default;
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        var viewport = scroll.GetVisualDescendants().OfType<ScrollContentPresenter>()
            .Single(presenter => ReferenceEquals(objA: presenter.TemplatedParent, objB: scroll));
        var card = open.GetVisualDescendants().OfType<Border>()
            .Single(border => border.IsEffectivelyVisible && border.Classes.Contains("workspace-card"));
        var copy = card.GetVisualDescendants().OfType<Button>()
            .Single(button => ReferenceEquals(objA: button.Command, objB: shell.CopyWorkspaceDigestCommand));
        var resume = card.GetVisualDescendants().OfType<Button>()
            .Single(button => ReferenceEquals(objA: button.Command, objB: shell.Navigation.Layout.ConfigureCommand));
        var digest = card.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Text == shell.Workspace.Profiles!.Target.Digest.Value[..12]);
        Require(Fits(card) && Fits(copy) && Fits(resume) && Fits(digest), "open-card-content-clipped");
        Require(copy.IsEffectivelyEnabled && !string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(copy)),
            "open-card-digest-action-unavailable");
        if (_framebufferDirectory is { } evidenceDirectory)
            await CaptureX11WindowAsync(window, Path.Combine(path1: evidenceDirectory, path2: "open-active-workspace.png")).ConfigureAwait(continueOnCapturedContext: true);
        Require(resume.Focus(NavigationMethod.Tab) && resume.IsFocused, "open-card-continue-focus");
        Click(resume);
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(shell.Navigation.Layout.IsConfigure && ReferenceEquals(objA: shell.Workspace.Form, objB: admitted),
            "open-card-continue-replaced-workspace");

        bool Fits(Control control) =>
            control.IsEffectivelyVisible && control.Bounds.Width > 0 && control.Bounds.Height > 0
            && control.TranslatePoint(default, viewport) is { } origin
            && new Rect(viewport.Bounds.Size).Inflate(1).Contains(new Rect(origin, control.Bounds.Size));
    }
}
