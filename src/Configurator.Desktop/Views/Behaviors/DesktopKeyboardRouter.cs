namespace Configurator.Desktop.Views.Behaviors;

using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Configurator.Desktop.Platform.Dialogs;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Windows;

internal sealed class DesktopKeyboardRouter(MainWindow window, DesktopInformationalDialogs dialogs)
{
    internal void OnUnhandledKeyDown(object? sender, KeyEventArgs args)
    {
        if (window.DataContext is not DesktopShellViewModel shell) return;
        var modifiers = Avalonia.Application.Current!.PlatformSettings!.HotkeyConfiguration.CommandModifiers;
        if (args.Key == Key.Escape && args.KeyModifiers == KeyModifiers.None)
        {
            Escape(shell);
            args.Handled = true;
            return;
        }
        if (dialogs.IsShowing)
        {
            args.Handled = IsReservedShortcut(args, modifiers);
            return;
        }
        if (IsHelpShortcut(args) &&
            window.FocusManager?.GetFocusedElement() is not TextBox)
        {
            shell.OpenShortcutsHelpCommand.Execute(null);
            args.Handled = true;
            return;
        }

        var command = Resolve(shell, args.Key, pressed: args.KeyModifiers, modifiers: modifiers);
        if (command?.CanExecute(null) != true) return;
        command.Execute(null);
        args.Handled = true;
    }

    private static bool IsHelpShortcut(KeyEventArgs args) =>
        args.Key == Key.OemQuestion && args.KeyModifiers == KeyModifiers.Shift;

    private static bool IsReservedShortcut(KeyEventArgs args, KeyModifiers modifiers) =>
        ((args.KeyModifiers & modifiers) == modifiers &&
            args.Key is Key.O or Key.K or Key.Enter or Key.Z or Key.Y or Key.E) ||
        (args.KeyModifiers == KeyModifiers.None && args.Key is Key.F2 or Key.F7 or Key.F8 or Key.F9) ||
        (args.KeyModifiers == KeyModifiers.Shift && args.Key == Key.OemQuestion);

    private static ICommand? Resolve(DesktopShellViewModel shell, Key key, KeyModifiers pressed, KeyModifiers modifiers)
    {
        if (pressed == KeyModifiers.None && FunctionKey(shell, key) is { } function)
            return function;
        if (pressed == (modifiers | KeyModifiers.Shift))
            return ShiftCommand(shell, key);
        if (pressed != modifiers) return null;
        return key switch
        {
            Key.O => shell.FocusDefinitionPathCommand,
            Key.K => shell.OpenCommandPaletteCommand,
            Key.Enter => shell.ReviewAndPrepareCommand,
            Key.Z => shell.Workspace.UndoCommand,
            Key.Y => shell.Workspace.RedoCommand,
            _ => null
        };
    }

    private static ICommand? FunctionKey(DesktopShellViewModel shell, Key key) => key switch
    {
        Key.F2 => shell.ToggleInspectorCommand,
        Key.F7 => shell.Navigation.JumpNextErrorCommand,
        Key.F8 => shell.Navigation.JumpNextRequiredCommand,
        Key.F9 => shell.Navigation.JumpNextUnvisitedCommand,
        _ => null
    };

    private static ICommand? ShiftCommand(DesktopShellViewModel shell, Key key) => key switch
    {
        Key.Z => shell.Workspace.RedoCommand,
        Key.K => shell.Workspace.ToggleNamingModeCommand,
        Key.E => shell.OpenDocumentModeCommand,
        _ => null
    };

    private void Escape(DesktopShellViewModel shell)
    {
        Popup? popup = window.OpenedPopups.Count > 0 ? window.OpenedPopups[^1] : null;
        if (popup is not null)
        {
            while (popup.OpenedPopups.Count > 0) popup = popup.OpenedPopups[^1];
            popup.Close();
        }
        else if (dialogs.IsShowing)
        {
            dialogs.Dismiss();
        }
        else if (shell.Navigation.Layout.IsDiscoveryOpen)
        {
            shell.Navigation.Layout.CloseCommandPaletteCommand.Execute(null);
        }
        else if (shell.Navigation.Layout.IsEndDockOpen)
        {
            shell.CloseEndDock();
        }
        else shell.CancelCommand.Execute(null);
    }
}
