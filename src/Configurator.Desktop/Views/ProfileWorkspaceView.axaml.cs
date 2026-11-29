namespace Configurator.Desktop.Views;

using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using Configurator.Desktop.ViewModels;
using Configurator.Presentation;

public sealed partial class ProfileWorkspaceView : UserControl
{
    private ProfileManagerViewModel? _subscribedProfiles;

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
            _subscribedProfiles = shell.Profiles;
            _subscribedProfiles.PropertyChanged += OnProfileSelectionChanged;
        }
    }

    private void UnbindProfiles()
    {
        if (_subscribedProfiles is not null)
            _subscribedProfiles.PropertyChanged -= OnProfileSelectionChanged;
        _subscribedProfiles = null;
    }

    private void OnProfileSelectionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ProfileManagerViewModel.Directory)
            or nameof(ProfileManagerViewModel.SelectedRevision) or nameof(ProfileManagerViewModel.SelectedRecipient))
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

    private async void OpenProfile(object? sender, RoutedEventArgs args)
    {
        Take("ProfileConfirmation");
        if (DataContext is DesktopShellViewModel shell)
            await shell.Profiles.OpenAsync(Take("ProfilePassphrase"));
        this.FindControl<TextBox>("ProfilePassphrase")?.Focus();
    }

    private async void SaveProfile(object? sender, RoutedEventArgs args)
    {
        string material = Take("ProfilePassphrase");
        string confirmation = Take("ProfileConfirmation");
        if (DataContext is DesktopShellViewModel shell) await shell.Profiles.SaveAsync(material, confirmation);
        this.FindControl<TextBox>("ProfilePassphrase")?.Focus();
    }

    private async void CompareProfile(object? sender, RoutedEventArgs args)
    {
        if (DataContext is DesktopShellViewModel shell) await shell.Profiles.CompareAsync();
    }

    private async void CheckRecovery(object? sender, RoutedEventArgs args)
    {
        Take("ProfileConfirmation");
        if (DataContext is DesktopShellViewModel shell)
            await shell.Profiles.CheckRecoveryAsync(Take("ProfilePassphrase"));
        this.FindControl<TextBox>("ProfilePassphrase")?.Focus();
    }

    private void ReplaceRetained(object? sender, RoutedEventArgs args)
    {
        CheckBox confirmation = this.FindControl<CheckBox>("ProfileConfirmReplacement")!;
        if (DataContext is DesktopShellViewModel shell)
            shell.Profiles.Replace(this.FindControl<ListBox>("ProfileRetainedSlots")?.SelectedItem as BlindSecretSlot,
                confirmation.IsChecked == true);
        confirmation.IsChecked = false;
        this.FindControl<ListBox>("ProfileRetainedSlots")?.Focus();
    }
}
