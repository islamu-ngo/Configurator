namespace Configurator.Desktop.Views.Windows;

using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using Configurator.Core;
using Configurator.Desktop.Platform.Dialogs;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Behaviors;
using Configurator.Desktop.Views.Dialogs;
using SukiUI.Controls;

internal sealed partial class MainWindow : SukiWindow
{
    protected override Type StyleKeyOverride => typeof(SukiWindow);

    private bool _allowClose;
    private bool _closed;
    private DesktopShellViewModel? _attachedShell;
    private readonly DesktopKeyboardRouter _keyboard;
    private readonly DesktopWorkspaceFocus _workspaceFocus;
    private readonly DesktopInformationalDialogs _informationalDialogs;
    private readonly DesktopNotificationPresenter _notifications;

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        _informationalDialogs = new DesktopInformationalDialogs(this);
        _notifications = new DesktopNotificationPresenter(this);
        _keyboard = new DesktopKeyboardRouter(this, _informationalDialogs);
        _workspaceFocus = new DesktopWorkspaceFocus(this, _informationalDialogs);
        AddHandler(InputElement.KeyDownEvent, _keyboard.OnUnhandledKeyDown, RoutingStrategies.Bubble, handledEventsToo: false);
        AddHandler(InputElement.GotFocusEvent, _workspaceFocus.OnWorkspaceGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(RequestBringIntoViewEvent, _workspaceFocus.OnWorkspaceBringIntoView, RoutingStrategies.Bubble, handledEventsToo: true);
        Closing += OnClosing;
        Closed += OnClosed;
        DataContextChanged += (_, _) => BindNavigationViewport();
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Opened += (_, _) => Configurator.Engineering.MeasureNativeImportComparison.Attach(this);
#endif
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if ((change.Property == BoundsProperty || change.Property == WidthProperty) &&
            DataContext is DesktopShellViewModel shell)
        {
            UpdateViewportWidth(shell);
            if (change.Property == BoundsProperty && shell.Navigation.Layout.IsSectionBySectionMode &&
                FocusManager?.GetFocusedElement() is Control { DataContext: FieldViewModel } editor)
                _workspaceFocus?.KeepFocusedEditorInView(editor);
        }
    }

    private void UpdateViewportWidth(DesktopShellViewModel shell)
    {
        double width = Bounds.Width > 0 ? Bounds.Width : Width;
        if (!double.IsNaN(width) && width > 0)
            shell.Navigation.Layout.UpdateViewportWidth(width);
    }

    private void BindNavigationViewport()
    {
        DetachNavigation();
        _attachedShell = DataContext as DesktopShellViewModel;
        if (_attachedShell is null) return;
        _attachedShell.ConfirmWorkspaceDiscard = token =>
            _informationalDialogs.ConfirmWorkspaceDiscardAsync(_attachedShell.Workspace.Strings, token);
        _workspaceFocus.Attach(_attachedShell);
        _attachedShell.Navigation.Layout.PropertyChanged += OnNavigationChanged;
        _attachedShell.Loader.PropertyChanged += OnLoaderChanged;
        _attachedShell.PropertyChanged += OnShellChanged;
        SyncStageSelection();
        UpdateViewportWidth(_attachedShell);
    }

    private void DetachNavigation()
    {
        if (_attachedShell is null) return;
        _attachedShell.ConfirmWorkspaceDiscard = null;
        _attachedShell.Loader.PropertyChanged -= OnLoaderChanged;
        _attachedShell.PropertyChanged -= OnShellChanged;
        _informationalDialogs.Retire();
        _notifications.Clear();
        _workspaceFocus.Detach();
        _attachedShell.Navigation.Layout.PropertyChanged -= OnNavigationChanged;
        _attachedShell = null;
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!ReferenceEquals(objA: sender, objB: _attachedShell) || _attachedShell is not { } shell)
            return;

        if (args.PropertyName == nameof(DesktopShellViewModel.Status))
            ShowStatus(shell);

        if (args.PropertyName != nameof(DesktopShellViewModel.ShortcutsDialogOpen) ||
            !shell.ShortcutsDialogOpen) return;

        if (!_informationalDialogs.ShowShortcuts(shell.Workspace.Strings,
                FocusManager?.GetFocusedElement() as Control, shell.CloseShortcutsHelp, () =>
                    this.GetVisualDescendants().OfType<Button>().FirstOrDefault(button =>
                        button.Name == "SettingsShortcutsButton" && button.IsEffectivelyVisible)))
            shell.CloseShortcutsHelp();
    }

    private void ShowStatus(DesktopShellViewModel shell)
    {
        _notifications.Clear();
        DesktopNotification? outcome = shell.Status switch
        {
            "definition-loaded" => DesktopNotification.DefinitionLoaded,
            "validation-ready" => DesktopNotification.ValidationPassed,
            "import-comparison-ready" => DesktopNotification.ComparisonReady,
            _ => null
        };
        if (IsVisible && shell.Navigation.Layout.IsWideViewport && outcome is { } notice)
            _notifications.Show(notice, shell.Workspace.Strings);
    }

    private void OnLoaderChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(DefinitionLoaderViewModel.SelectedStoreDetails) ||
            _attachedShell is not { } shell || !ReferenceEquals(objA: sender, objB: shell.Loader)) return;
        var loader = shell.Loader;
        if (loader.SelectedStoreDetails is { } card)
            _informationalDialogs.ShowStoreDetails(
                new StoreProjectDetailsContent
                {
                    Card = card,
                    Strings = shell.Workspace.Strings,
                    CloseCommand = loader.CloseStoreDetailsCommand,
                    InspectCommand = loader.InspectStoreProjectCommand,
                    ConfigureCommand = loader.ConfigureStoreProjectCommand
                },
                FocusManager?.GetFocusedElement() as Control, loader.CloseStoreDetails);
        else
            _informationalDialogs.Dismiss();
    }

    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DesktopWorkspaceLayout.IsEndDockOpen) &&
            _attachedShell is { Navigation: var diagnostics })
        {
            _workspaceFocus.DockChanged(diagnostics);
        }
        else if (args.PropertyName == nameof(DesktopWorkspaceLayout.Stage))
        {
            SyncStageSelection();
            _informationalDialogs.Retire();
            if (_attachedShell is { } shell && ReferenceEquals(objA: sender, objB: shell.Navigation.Layout))
                _workspaceFocus.StageChanged(shell);
        }
        else if (args.PropertyName == nameof(DesktopWorkspaceLayout.IsWideViewport) &&
            _attachedShell is { Navigation.Layout.IsWideViewport: false })
            _notifications.Clear();
    }

    private void SyncStageSelection()
    {
        if (_attachedShell is not { Navigation: var navigation }) return;
        var rail = this.FindControl<SukiSideMenu>("StageRail");
        if (rail is null) return;
        var item = rail.Items[(int)navigation.Layout.Stage];
        if (!ReferenceEquals(objA: rail.SelectedItem, objB: item))
            rail.SelectedItem = item;
    }

    private void OnStageSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (_attachedShell is not { Navigation: var navigation } ||
            sender is not SukiSideMenu rail || !ReferenceEquals(objA: args.Source, objB: rail))
            return;

        var selection = rail.Items.IndexOf(rail.SelectedItem);
        if (selection != (int)navigation.Layout.Stage)
        {
            switch ((DesktopWorkspaceStage)selection)
            {
                case DesktopWorkspaceStage.Open: navigation.Layout.OpenCommand.Execute(null); break;
                case DesktopWorkspaceStage.Configure when navigation.Layout.HasWorkspace: navigation.Layout.ConfigureCommand.Execute(null); break;
                case DesktopWorkspaceStage.Review when navigation.Layout.HasWorkspace: navigation.Layout.ReviewCommand.Execute(null); break;
                case DesktopWorkspaceStage.Settings: navigation.Layout.SettingsCommand.Execute(null); break;
            }
        }
        SyncStageSelection();
    }

    private void OnStartDockDragDelta(object? sender, VectorEventArgs args)
    {
        if (DataContext is not DesktopShellViewModel shell) return;
        bool isRtl = FlowDirection == Avalonia.Media.FlowDirection.RightToLeft;
        shell.Navigation.Layout.ResizeStartPane(args.Vector.X, isRtl);
    }

    private void OnStartDockKeyDown(object? sender, KeyEventArgs args)
    {
        if (DataContext is not DesktopShellViewModel shell) return;
        bool isRtl = FlowDirection == Avalonia.Media.FlowDirection.RightToLeft;
        if (args.Key == Key.Left)
        {
            shell.Navigation.Layout.ResizeStartPane(-16, isRtl);
            args.Handled = true;
        }
        else if (args.Key == Key.Right)
        {
            shell.Navigation.Layout.ResizeStartPane(16, isRtl);
            args.Handled = true;
        }
        else if (args.Key == Key.Home)
        {
            shell.Navigation.Layout.ResetStartPaneWidth();
            args.Handled = true;
        }
    }

    private void OnStartDockDoubleTapped(object? sender, TappedEventArgs args)
    {
        if (DataContext is DesktopShellViewModel shell)
            shell.Navigation.Layout.ResetStartPaneWidth();
    }

    private void OnEndDockKeyDown(object? sender, KeyEventArgs args)
    {
        if (DataContext is not DesktopShellViewModel shell) return;
        bool isRtl = FlowDirection == Avalonia.Media.FlowDirection.RightToLeft;
        if (args.Key == Key.Left)
        {
            shell.Navigation.Layout.ResizeEndPane(-16, isRtl);
            args.Handled = true;
        }
        else if (args.Key == Key.Right)
        {
            shell.Navigation.Layout.ResizeEndPane(16, isRtl);
            args.Handled = true;
        }
        else if (args.Key == Key.Home)
        {
            shell.Navigation.Layout.ResetEndPaneWidth();
            args.Handled = true;
        }
    }

    private void OnEndDockDoubleTapped(object? sender, TappedEventArgs args)
    {
        if (DataContext is DesktopShellViewModel shell)
            shell.Navigation.Layout.ResetEndPaneWidth();
    }

    private void OnWorkspaceViewportChanged(object? sender, ScrollChangedEventArgs args) =>
        _workspaceFocus?.OnWorkspaceViewportChanged(sender, args);

    private void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (_allowClose || DataContext is not DesktopShellViewModel shell) return;
        args.Cancel = true;
        _ = CompleteCloseAsync(shell);
    }

    private async Task CompleteCloseAsync(DesktopShellViewModel shell)
    {
        try
        {
            if (shell.Navigation.Layout.IsOverlayEndDockVisible)
                shell.CloseEndDock(); // Reveal any pending-write close decision without retiring the draft.
            bool close = await shell.RequestCloseAsync().ConfigureAwait(continueOnCapturedContext: true);
            if (!close || _closed || !ReferenceEquals(objA: DataContext, objB: shell)) return;
            _allowClose = true;
            Close();
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: report a safe close failure without letting a retry bypass shell authorization.
            _allowClose = false;
            if (!_closed && ReferenceEquals(objA: DataContext, objB: shell))
                shell.ReportCloseFailure();
        }
    }

    private void OnClosed(object? sender, EventArgs args)
    {
        _closed = true;
        Closing -= OnClosing;
        Closed -= OnClosed;
        RemoveHandler(InputElement.KeyDownEvent, _keyboard.OnUnhandledKeyDown);
        RemoveHandler(InputElement.GotFocusEvent, _workspaceFocus.OnWorkspaceGotFocus);
        RemoveHandler(RequestBringIntoViewEvent, _workspaceFocus.OnWorkspaceBringIntoView);
        DetachNavigation();
        _notifications.Dispose();
        var shell = DataContext as DesktopShellViewModel;
        DataContext = null;
        shell?.Dispose();
    }
}
