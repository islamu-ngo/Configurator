namespace Configurator.Desktop.Platform.Dialogs;

using Avalonia.Controls;
using Avalonia.Threading;
using Configurator.Core.Definitions;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Resources;
using Configurator.Desktop.ViewModels.Dialogs;
using Configurator.Desktop.Views.Dialogs;
using Configurator.Presentation;

/// <summary>Hosts <see cref="SecretGeneratorDialog"/> over the Desktop window for bounded local secret configuration.</summary>
internal sealed class AvaloniaSecretGeneratorDialogService(
    Func<Window?> ownerWindow,
    ISecretClipboardService? defaultClipboard = null) : ISecretGeneratorDialogService
{
    public async Task<DefinitionSecretOperationResult?> OpenAsync(
        DefinitionFormModel form,
        DefinitionPath path,
        DesktopStrings strings,
        ISecretClipboardService? clipboard = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(strings);
        Dispatcher.UIThread.VerifyAccess();
        if (cancellationToken.IsCancellationRequested) return null;

        Window? owner = ownerWindow();
        if (owner is not { IsVisible: true }) return null;

        using DefinitionSecretGeneratorSession? session = form.CreateSecretGeneratorSession(path);
        if (session is null)
            return null;

        using var viewModel = new SecretGeneratorDialogViewModel(
            form,
            session,
            strings,
            clipboard ?? defaultClipboard,
            cancellationToken);
        using var dialog = new SecretGeneratorDialog { DataContext = viewModel };
        if (cancellationToken.IsCancellationRequested) return null;
        Task<bool> completion = dialog.ShowDialog<bool>(owner);
        using CancellationTokenRegistration cancelRegistration = cancellationToken.Register(() =>
            Dispatcher.UIThread.Post(() =>
            {
                if (!completion.IsCompleted && ReferenceEquals(objA: dialog.DataContext, objB: viewModel))
                    viewModel.CancelCommand.Execute(null);
            }));
        return await completion.ConfigureAwait(continueOnCapturedContext: true) ? viewModel.LastResult : null;
    }
}
