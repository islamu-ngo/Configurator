namespace Configurator.Desktop.NativeHost;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Configurator.Artifacts.Profiles;
using Configurator.Core.Profiles;
using Configurator.Desktop.ViewModels;
using Configurator.Desktop.Views;

internal static partial class Program
{
    private static async Task VerifySavedProfileRecoveryAsync(ProfileWorkspaceView view, DesktopShellViewModel shell,
        string directory, string passphrase)
    {
        var profiles = shell.Profiles;
        view.GetNamedControl<TextBox>("ProfileDirectory").Text = directory;
        await FlushAsync();
        Require(profiles.Directory == directory, "profile-recovery-directory-not-bound");
        await VerifyProfileFolderCancellationAsync(view, shell, directory);
        var password = view.GetNamedControl<TextBox>("ProfilePassphrase");
        var confirmation = view.GetNamedControl<TextBox>("ProfileConfirmation");
        password.Text = passphrase;
        confirmation.Text = passphrase;
        await ProfileActionAsync(view, shell, "ProfileSave", () => profiles.HasRecoveryReference);
        Require(profiles.RecoveryReference is { State: ProfileRecoveryState.ConfiguredUnverified },
            "profile-save-did-not-create-unverified-reference");
        Require(string.IsNullOrEmpty(password.Text) && string.IsNullOrEmpty(confirmation.Text),
            "profile-save-retained-credentials");

        await profiles.RefreshCommand.ExecuteAsync(null);
        Require(profiles.Revisions.Count == 1 && profiles.Revisions[0].Kind == ProfileFileKind.Encrypted,
            "profile-recovery-revision-not-listed");
        view.GetNamedControl<ListBox>("ProfileRevisions").SelectedIndex = 0;
        await profiles.RecipientRosterCompletion.WaitAsync(TimeSpan.FromSeconds(15));
        Require(profiles.RecipientOptions.Count == 1 &&
            profiles.RecipientOptions[0].Label == shell.Workspace.Strings["ProfilePortableRecipient"],
            "profile-recovery-portable-choice-not-named");
        view.GetNamedControl<ComboBox>("ProfileRecipient").SelectedIndex = 0;
        await FlushAsync();
        password.Text = passphrase;
        await ProfileActionAsync(view, shell, "ProfileRecoveryCheck",
            () => profiles.Status.StartsWith("profile-recovery-", StringComparison.Ordinal));
        Require(profiles.RecoveryStatus == nameof(ProfileRecoveryState.VerifiedForSnapshot) &&
            view.GetVisualDescendants().OfType<TextBlock>().Any(text =>
                text.IsEffectivelyVisible && text.Text == nameof(ProfileRecoveryState.VerifiedForSnapshot)),
            "profile-settings-exact-copy-not-verified");
        Require(string.IsNullOrEmpty(password.Text) && password.IsFocused,
            "profile-recovery-credential-or-focus-not-restored");
    }

    private static async Task VerifyProfileFolderCancellationAsync(ProfileWorkspaceView view, DesktopShellViewModel shell,
        string expectedDirectory)
    {
        _currentStep = "profile-folder-chooser-cancellation";
        var browse = shell.Profiles.BrowseDirectoryCommand;
        var choose = view.GetLogicalDescendants().OfType<Button>().Single(button =>
            ReferenceEquals(button.Command, browse) && button.IsEffectivelyVisible);
        Click(choose);
        Task completion = browse.ExecutionTask ?? throw new QualificationException("profile-folder-command-not-started");
        Require(!completion.IsCompleted, "profile-folder-chooser-did-not-open");

        var lifetime = Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime
            ?? throw new QualificationException("profile-folder-lifetime-not-found");
        await FlushAsync();
        var dialog = lifetime.Windows.SingleOrDefault(window => window.IsVisible &&
            window.Title == shell.Workspace.Strings["ChooseFolder"])
            ?? throw new QualificationException("profile-folder-window-not-owned-by-app");
        dialog.UpdateLayout();
        await FlushAsync();
        var cancel = dialog.GetVisualDescendants().OfType<Button>().SingleOrDefault(button =>
            button.IsEffectivelyVisible && (button.IsCancel || Equals(button.Content, "Cancel")))
            ?? throw new QualificationException("profile-folder-cancel-control-not-found");
        Click(cancel);
        await completion.WaitAsync(TimeSpan.FromSeconds(10));
        await FlushAsync();
        Require(!dialog.IsVisible, "profile-folder-cancellation-left-dialog-open");
        Require(shell.Profiles.Directory == expectedDirectory
            && view.GetNamedControl<TextBox>("ProfileDirectory").Text == expectedDirectory,
            "profile-folder-cancellation-changed-directory");
        _currentStep = "profile-settings-recovery";
    }
}
