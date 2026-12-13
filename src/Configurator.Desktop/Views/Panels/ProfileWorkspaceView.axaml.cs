namespace Configurator.Desktop.Views.Panels;

using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using Configurator.Core;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Presentation;

internal sealed partial class ProfileWorkspaceView : UserControl
{
    private ProfileManagerViewModel? _subscribedProfiles;
    private DesktopShellViewModel? _subscribedShell;

    public ProfileWorkspaceView()
    {
        AvaloniaXamlLoader.Load(this);
        AttachedToVisualTree += (_, _) => BindProfiles();
        DataContextChanged += (_, _) => BindProfiles();
        DetachedFromVisualTree += (_, _) =>
        {
            UnbindProfiles();
            ClearCredentials();
        };
    }

    private void BindProfiles()
    {
        UnbindProfiles();
        ClearCredentials();
        if (this.IsAttachedToVisualTree() && DataContext is DesktopShellViewModel shell)
        {
            _subscribedShell = shell;
            _subscribedProfiles = shell.Profiles;
            _subscribedProfiles.PropertyChanged += OnProfileSelectionChanged;
            shell.PropertyChanged += OnProfileSurfaceChanged;
            shell.Navigation.Layout.PropertyChanged += OnProfileNavigationChanged;
            shell.Navigation.Layout.SettingsNavigation.PropertyChanged += OnProfileNavigationChanged;
        }
    }

    private void UnbindProfiles()
    {
        if (_subscribedProfiles is not null)
            _subscribedProfiles.PropertyChanged -= OnProfileSelectionChanged;
        if (_subscribedShell is { } shell)
        {
            shell.PropertyChanged -= OnProfileSurfaceChanged;
            shell.Navigation.Layout.PropertyChanged -= OnProfileNavigationChanged;
            shell.Navigation.Layout.SettingsNavigation.PropertyChanged -= OnProfileNavigationChanged;
        }
        _subscribedProfiles = null;
        _subscribedShell = null;
    }

    private void OnProfileSelectionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ProfileManagerViewModel.Directory)
            or nameof(ProfileManagerViewModel.SelectedRevision) or nameof(ProfileManagerViewModel.SelectedRecipient))
            ClearCredentials();
    }

    private void OnProfileSurfaceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_subscribedShell is not { } shell) return;
        if (args.PropertyName == nameof(DesktopShellViewModel.ProfileTaskExpanded) && !shell.ProfileTaskExpanded ||
            args.PropertyName == nameof(DesktopShellViewModel.ShowEntryProfile) &&
            shell.Navigation.Layout.IsOpen && !shell.ShowEntryProfile)
            ClearCredentials();
    }

    private void OnProfileNavigationChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(DesktopWorkspaceLayout.Stage) or nameof(DesktopSettingsNavigation.IsPrivacySettings))
            ClearCredentials();
    }

    private void ClearCredentials()
    {
        if (this.FindControl<TextBox>("ProfilePassphrase") is { } passphrase) passphrase.Text = string.Empty;
        if (this.FindControl<TextBox>("ProfileConfirmation") is { } confirmation) confirmation.Text = string.Empty;
    }

    private string Take(string name)
    {
        TextBox input = this.FindControl<TextBox>(name)!;
        string value = input.Text ?? string.Empty;
        input.Text = string.Empty;
        return value;
    }

    private void OpenProfile(object? sender, RoutedEventArgs args) => _ = RunProfileActionAsync(OpenProfileAsync);

    private void SaveProfile(object? sender, RoutedEventArgs args) => _ = RunProfileActionAsync(SaveProfileAsync);

    private void CompareProfile(object? sender, RoutedEventArgs args) =>
        _ = RunProfileActionAsync(shell => shell?.Profiles.CompareAsync() ?? Task.CompletedTask);

    private void CheckRecovery(object? sender, RoutedEventArgs args) => _ = RunProfileActionAsync(CheckRecoveryAsync);

    private async Task RunProfileActionAsync(Func<DesktopShellViewModel?, Task> action)
    {
        var shell = DataContext as DesktopShellViewModel;
        try { await action(shell).ConfigureAwait(continueOnCapturedContext: true); }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: report an unexpected profile-event fault without exposing credentials or updating a detached workspace.
            if (shell is not null && ReferenceEquals(objA: _subscribedShell, objB: shell))
                shell.Profiles.ReportActionFailure();
        }
    }

    private async Task OpenProfileAsync(DesktopShellViewModel? shell)
    {
        Take("ProfileConfirmation");
        if (shell is not null)
            await shell.Profiles.OpenAsync(Take("ProfilePassphrase")).ConfigureAwait(continueOnCapturedContext: true);
        this.FindControl<TextBox>("ProfilePassphrase")?.Focus();
    }

    private async Task SaveProfileAsync(DesktopShellViewModel? shell)
    {
        string material = Take("ProfilePassphrase");
        string confirmation = Take("ProfileConfirmation");
        if (shell is not null) await shell.Profiles.SaveAsync(passphrase: material, confirmation: confirmation).ConfigureAwait(continueOnCapturedContext: true);
        this.FindControl<TextBox>("ProfilePassphrase")?.Focus();
    }

    private async Task CheckRecoveryAsync(DesktopShellViewModel? shell)
    {
        Take("ProfileConfirmation");
        if (shell is not null)
            await shell.Profiles.CheckRecoveryAsync(Take("ProfilePassphrase")).ConfigureAwait(continueOnCapturedContext: true);
        this.FindControl<TextBox>("ProfilePassphrase")?.Focus();
    }

    private void ReplaceRetained(object? sender, RoutedEventArgs args)
    {
        CheckBox confirmation = this.FindControl<CheckBox>("ProfileConfirmReplacement")!;
        if (DataContext is DesktopShellViewModel shell)
            shell.Profiles.Replace((this.FindControl<ListBox>("ProfileRetainedSlots")?.SelectedItem
                as ProfileManagerViewModel.RetainedSlotRow)?.Slot,
                confirmation.IsChecked == true);
        confirmation.IsChecked = false;
        this.FindControl<ListBox>("ProfileRetainedSlots")?.Focus();
    }
}
