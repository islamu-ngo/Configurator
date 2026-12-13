namespace Configurator.Desktop.Platform.Dialogs;

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using Configurator.Desktop.Resources;
using Configurator.Desktop.Views.Dialogs;
using SukiUI.Controls;
using SukiUI.Dialogs;

/// <summary>Hosts local, non-secret information for one Desktop window.</summary>
internal sealed class DesktopInformationalDialogs
{
    private readonly SukiDialogManager _manager = new();
    private readonly SukiWindow _window;
    private bool _showing;
    private int _generation;

    public DesktopInformationalDialogs(SukiWindow window)
    {
        _window = window;
        window.Hosts.Add(new SukiDialogHost { Manager = _manager });
    }

    public bool ShowStoreDetails(StoreProjectDetailsContent details, Control? invoker, Action dismissed)
    {
        if (_showing) return false;
        var content = new StoreProjectDetailsView
        {
            DataContext = details,
            MaxWidth = Math.Max(val1: 0, val2: _window.ClientSize.Width - 48),
            MaxHeight = Math.Max(val1: 0, val2: _window.ClientSize.Height - 64)
        };
        var close = content.FindControl<Button>("CloseStoreDetailsButton");
        return Show(content: content, close: close, invoker: invoker, () =>
        {
            content.DataContext = null;
            dismissed();
        });
    }

    public bool ShowShortcuts(DesktopStrings strings, Control? invoker, Action dismissed, Func<Control?> fallbackFocus)
    {
        var close = new Button { Content = strings.Read("CloseShortcutsLabel"), Name = "CloseShortcutsButton" };
        AutomationProperties.SetName(close, strings.Read("CloseShortcutsLabel"));
        close.Click += (_, _) => Dismiss();
        var content = new StackPanel { Name = "ShortcutsSheetPanel", Spacing = 12, MaxWidth = 460 };
        content.Children.Add(new TextBlock { Text = strings.Read("ShortcutsDialogTitle"), FontWeight = Avalonia.Media.FontWeight.SemiBold });
        content.Children.Add(new TextBlock { Text = strings.Read("SettingsShortcutsHelp"), TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        content.Children.Add(close);
        var sheet = new Border { Classes = { "shortcut-sheet" }, Child = content };
        return Show(content: sheet, close: close, invoker: invoker, dismissed, fallbackFocus);
    }

    public async Task<bool> ConfirmWorkspaceDiscardAsync(DesktopStrings strings, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var keep = new Button { Content = strings.Read("KeepWorkspace") };
        var discard = new Button { Content = strings.Read("DiscardWorkspace") };
        var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { keep, discard } };
        var content = new StackPanel
        {
            Spacing = 12,
            MaxWidth = 440,
            Children =
            {
                new TextBlock { Text = strings.Read("DiscardWorkspaceQuestion"), TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                actions
            }
        };
        keep.Click += (_, _) => Dismiss();
        discard.Click += (_, _) =>
        {
            completion.TrySetResult(result: true);
            Dismiss();
        };
        var invoker = _window.FocusManager?.GetFocusedElement() as Control;
        if (!Show(content: content, close: keep, invoker: invoker, () => completion.TrySetResult(result: false))) return false;
        int generation = _generation;
        using CancellationTokenRegistration registration = token.Register(() => Dispatcher.UIThread.Post(() =>
        {
            if (generation == _generation && _showing) Dismiss();
            completion.TrySetResult(result: false);
        }));
        return await completion.Task.ConfigureAwait(continueOnCapturedContext: true);
    }

    private bool Show(Control content, Control? close, Control? invoker, Action dismissed, Func<Control?>? fallbackFocus = null)
    {
        if (_showing) return false;
        int generation = ++_generation;
        _showing = true;
        var result = _manager.CreateDialog().WithContent(content).OnDismissed(_ =>
        {
            _showing = false;
            dismissed();
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation || !_window.IsVisible) return;
                if (TryFocus(invoker)) return;
                TryFocus(fallbackFocus?.Invoke());
            }, DispatcherPriority.Loaded);
        }).TryShow();
        if (!result)
        {
            _showing = false;
            content.DataContext = null;
            return false;
        }

        if (close is not null)
        {
            close.Loaded += (_, _) => close.Focus();
            if (close.IsLoaded) close.Focus();
        }
        return true;
    }

    private static bool TryFocus(Control? control) =>
        control is { IsLoaded: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && control.Focus();

    public void Retire()
    {
        _generation++;
        Dismiss();
    }

    public bool IsShowing => _showing;

    public bool Dismiss()
    {
        if (!_showing) return false;
        _manager.DismissDialog();
        return true;
    }
}
