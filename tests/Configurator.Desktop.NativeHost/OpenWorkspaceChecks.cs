namespace Configurator.Desktop.NativeHost;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Desktop.Services;
using Configurator.Desktop.ViewModels;
using Configurator.Desktop.Views;

internal static partial class Program
{
    private static async Task CheckStandaloneEnvSchemaAsync()
    {
        _currentCheck = "standalone-env-schema";
        string directory = Directory.CreateTempSubdirectory("configurator-native-schema-").FullName;
        try
        {
            string path = Path.Combine(directory, "fixture.env.schema");
            string output = Path.Combine(directory, ".env");
            await File.WriteAllTextAsync(path, "# @public\nLABEL=\n");
            var messenger = new StrongReferenceMessenger();
            var dialogs = new SchemaDialogs(path);
            using var loader = new DefinitionLoaderViewModel(messenger, dialogs);
            using var workspace = new FormWorkspaceViewModel(messenger);
            using var publisher = new ArtifactPublisherViewModel(messenger, dialogs, new ProtectedArtifactWriter())
            {
                OutputDirectory = directory
            };
            using var import = new DesktopImportReviewViewModel(messenger, dialogs, publisher);
            using var shell = new DesktopShellViewModel(messenger, loader, workspace, publisher, import);
            using var window = new MainWindow { DataContext = shell };
            window.Show();
            try
            {
                _currentStep = "open-schema";
                await FrameAsync(window);
                var button = window.GetNamedControl<Button>("SelectEnvSchema");
                Require(button.Focus(NavigationMethod.Tab) && button.IsFocused, "schema-picker-focus");
                await ActionAsync(window, shell, "SelectEnvSchema", () => workspace.IsLocalWorkspace);
                Require(workspace.Form!.SelectLocale(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName),
                    "schema-locale");
                await FrameAsync(window);
                Require(window.GetNamedControl<TextBlock>("LocalWorkspaceDisclosure").IsEffectivelyVisible &&
                    !shell.OpenSavedProfileTaskCommand.CanExecute(null) && !shell.CopyWorkspaceDigestCommand.CanExecute(null),
                    "schema-disclosure-and-durable-actions");
                _currentStep = "answer-schema";
                Input<TextBox>(window, "Label").Text = "native-synthetic";
                await FlushAsync();
                shell.Navigation.Stage = DesktopWorkspaceStage.Review;
                await FrameAsync(window);
                Require(window.GetNamedControl<TextBlock>("LocalWorkspaceDisclosure").IsEffectivelyVisible,
                    "schema-review-disclosure");
                _currentStep = "prepare-schema";
                Require(await publisher.PrepareSelectionAsync() == DesktopPreparationOutcome.Prepared, "schema-prepare");
                _currentStep = "save-schema";
                var saved = await publisher.SaveSelectionAsync();
                Require(saved?.Outcomes.Single().Result?.VerificationSucceeded == true &&
                    await File.ReadAllTextAsync(output) == "LABEL=native-synthetic\n" &&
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
        shell.Navigation.OpenCommand.Execute(null);
        await FrameAsync(window);

        var open = window.GetVisualDescendants().OfType<DefinitionLoaderView>().Single(view => view.IsEffectivelyVisible);
        var scroll = window.GetNamedControl<ScrollViewer>("WorkspaceScroll");
        scroll.Offset = default;
        await FrameAsync(window);
        var viewport = scroll.GetVisualDescendants().OfType<ScrollContentPresenter>()
            .Single(presenter => ReferenceEquals(presenter.TemplatedParent, scroll));
        var card = open.GetVisualDescendants().OfType<Border>()
            .Single(border => border.IsEffectivelyVisible && border.Classes.Contains("workspace-card"));
        var copy = card.GetVisualDescendants().OfType<Button>()
            .Single(button => ReferenceEquals(button.Command, shell.CopyWorkspaceDigestCommand));
        var resume = card.GetVisualDescendants().OfType<Button>()
            .Single(button => ReferenceEquals(button.Command, shell.Navigation.ConfigureCommand));
        var digest = card.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Text == shell.Workspace.Profiles!.Target.Digest.Value[..12]);
        Require(Fits(card) && Fits(copy) && Fits(resume) && Fits(digest), "open-card-content-clipped");
        Require(copy.IsEffectivelyEnabled && !string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(copy)),
            "open-card-digest-action-unavailable");
        if (_framebufferDirectory is { } evidenceDirectory)
            await CaptureX11WindowAsync(window, Path.Combine(evidenceDirectory, "open-active-workspace.png"));
        Require(resume.Focus(NavigationMethod.Tab) && resume.IsFocused, "open-card-continue-focus");
        Click(resume);
        await FlushAsync();
        Require(shell.Navigation.IsConfigure && ReferenceEquals(shell.Workspace.Form, admitted),
            "open-card-continue-replaced-workspace");

        bool Fits(Control control) =>
            control.IsEffectivelyVisible && control.Bounds.Width > 0 && control.Bounds.Height > 0
            && control.TranslatePoint(default, viewport) is { } origin
            && new Rect(viewport.Bounds.Size).Inflate(1).Contains(new Rect(origin, control.Bounds.Size));
    }
}
