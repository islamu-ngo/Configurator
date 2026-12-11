namespace Configurator.Desktop.Views;

using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Desktop.Services;
using Configurator.Desktop.ViewModels;
using Configurator.Desktop.ViewModels.Fields;
using SukiUI.Controls;

public sealed partial class MainWindow : SukiWindow
{
    protected override Type StyleKeyOverride => typeof(SukiWindow);

    private bool _allowClose;
    private bool _closed;
    private DesktopShellViewModel? _attachedShell;
    private Control? _diagnosticsInvoker;
    private bool _diagnosticsWasOpen;
    private readonly DesktopInformationalDialogs _informationalDialogs;
    private readonly DesktopNotificationPresenter _notifications;

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        _informationalDialogs = new DesktopInformationalDialogs(this);
        _notifications = new DesktopNotificationPresenter(this);
        AddHandler(InputElement.KeyDownEvent, OnUnhandledKeyDown, RoutingStrategies.Bubble, handledEventsToo: false);
        AddHandler(InputElement.GotFocusEvent, OnWorkspaceGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(RequestBringIntoViewEvent, OnWorkspaceBringIntoView, RoutingStrategies.Bubble, handledEventsToo: true);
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
            double width = Bounds.Width > 0 ? Bounds.Width : Width;
            if (!double.IsNaN(width) && width > 0)
                shell.Navigation.UpdateViewportWidth(width);
            if (change.Property == BoundsProperty && shell.Navigation.IsSectionBySectionMode &&
                FocusManager?.GetFocusedElement() is Control { DataContext: FieldViewModel } editor)
                KeepFocusedEditorInView(editor);
        }
    }

    private void BindNavigationViewport()
    {
        DetachNavigation();
        _attachedShell = DataContext as DesktopShellViewModel;
        if (_attachedShell is null) return;
        _attachedShell.ConfirmWorkspaceDiscard = token =>
            _informationalDialogs.ConfirmWorkspaceDiscardAsync(_attachedShell.Workspace.Strings, token);
        _attachedShell.Navigation.AllSectionsScrollRequested += OnAllSectionsScrollRequested;
        _attachedShell.Navigation.PropertyChanged += OnNavigationChanged;
        _attachedShell.Loader.PropertyChanged += OnLoaderChanged;
        _attachedShell.PropertyChanged += OnShellChanged;
        SyncStageSelection();
        double width = Bounds.Width > 0 ? Bounds.Width : Width;
        if (!double.IsNaN(width) && width > 0)
            _attachedShell.Navigation.UpdateViewportWidth(width);
    }

    private void DetachNavigation()
    {
        if (_attachedShell is null) return;
        _attachedShell.ConfirmWorkspaceDiscard = null;
        _attachedShell.Loader.PropertyChanged -= OnLoaderChanged;
        _attachedShell.PropertyChanged -= OnShellChanged;
        _informationalDialogs.Retire();
        _notifications.Clear();
        _attachedShell.Navigation.AllSectionsScrollRequested -= OnAllSectionsScrollRequested;
        _attachedShell.Navigation.PropertyChanged -= OnNavigationChanged;
        _diagnosticsInvoker = null;
        _diagnosticsWasOpen = false;
        _attachedShell = null;
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!ReferenceEquals(objA: sender, objB: _attachedShell) || _attachedShell is not { } shell)
            return;

        if (args.PropertyName == nameof(DesktopShellViewModel.Status))
        {
            _notifications.Clear();
            DesktopNotification? outcome = shell.Status switch
            {
                "definition-loaded" => DesktopNotification.DefinitionLoaded,
                "validation-ready" => DesktopNotification.ValidationPassed,
                "import-comparison-ready" => DesktopNotification.ComparisonReady,
                _ => null
            };
            if (IsVisible && shell.Navigation.IsWideViewport && outcome is { } notice)
                _notifications.Show(notice, shell.Workspace.Strings);
        }

        if (args.PropertyName != nameof(DesktopShellViewModel.ShortcutsDialogOpen) ||
            !shell.ShortcutsDialogOpen) return;

        if (!_informationalDialogs.ShowShortcuts(shell.Workspace.Strings,
                FocusManager?.GetFocusedElement() as Control, shell.CloseShortcutsHelp, () =>
                    this.GetVisualDescendants().OfType<Button>().FirstOrDefault(button =>
                        button.Name == "SettingsShortcutsButton" && button.IsEffectivelyVisible)))
            shell.CloseShortcutsHelp();
    }

    private void OnLoaderChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(DefinitionLoaderViewModel.SelectedStoreDetails) ||
            _attachedShell is not { } shell || !ReferenceEquals(objA: sender, objB: shell.Loader)) return;
        var loader = shell.Loader;
        if (loader.SelectedStoreDetails is { } card)
            _informationalDialogs.ShowStoreDetails(
                new StoreProjectDetailsContent(card, shell.Workspace.Strings, CloseCommand: loader.CloseStoreDetailsCommand,
                    InspectCommand: loader.InspectStoreProjectCommand, ConfigureCommand: loader.ConfigureStoreProjectCommand),
                FocusManager?.GetFocusedElement() as Control, loader.CloseStoreDetails);
        else
            _informationalDialogs.Dismiss();
    }

    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DesktopNavigationViewModel.IsEndDockOpen) &&
            _attachedShell is { Navigation: var diagnostics } && diagnostics.IsEndDockOpen != _diagnosticsWasOpen)
        {
            _diagnosticsWasOpen = diagnostics.IsEndDockOpen;
            if (_diagnosticsWasOpen)
            {
                _diagnosticsInvoker = FocusManager?.GetFocusedElement() as Control;
                Dispatcher.UIThread.Post(() =>
                {
                    if (_closed || _attachedShell?.Navigation != diagnostics || !diagnostics.IsEndDockOpen ||
                        !diagnostics.IsOverlayEndDockVisible) return;
                    string tab = diagnostics.ActiveEndDockTab switch
                    {
                        DesktopEndDockTab.Diff => "DiffDockTab",
                        DesktopEndDockTab.Document => "DocumentDockTab",
                        _ => "InspectorDockTab"
                    };
                    this.FindControl<Button>(tab)?.Focus();
                }, DispatcherPriority.Loaded);
            }
            else
            {
                var invoker = _diagnosticsInvoker;
                _diagnosticsInvoker = null;
                Dispatcher.UIThread.Post(() =>
                {
                    if (_closed || _attachedShell?.Navigation != diagnostics || diagnostics.IsEndDockOpen ||
                        !diagnostics.IsConfigure || _informationalDialogs.IsShowing) return;
                    if (invoker is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && invoker.Focus()) return;
                    this.FindControl<Button>("ConfigureTools")?.Focus();
                }, DispatcherPriority.Loaded);
            }
        }
        else if (args.PropertyName == nameof(DesktopNavigationViewModel.Stage))
        {
            SyncStageSelection();
            _informationalDialogs.Retire();
            if (_attachedShell is { } shell && ReferenceEquals(objA: sender, objB: shell.Navigation))
            {
                var stage = shell.Navigation.Stage;
                int focusRequest = shell.FocusRequestGeneration;
                Dispatcher.UIThread.Post(() =>
                {
                    if (_closed || !IsVisible || !ReferenceEquals(objA: shell, objB: _attachedShell) ||
                        stage != shell.Navigation.Stage || focusRequest != shell.FocusRequestGeneration ||
                        _informationalDialogs.IsShowing ||
                        FocusManager?.GetFocusedElement() is Control { IsEffectivelyVisible: true, IsEffectivelyEnabled: true })
                        return;

                    if (this.FindControl<SukiSideMenu>("StageRail")?.SelectedItem is Control stageItem)
                        stageItem.Focus();
                }, DispatcherPriority.Loaded);
            }
        }
        else if (args.PropertyName == nameof(DesktopNavigationViewModel.IsWideViewport) &&
            _attachedShell is { Navigation.IsWideViewport: false })
            _notifications.Clear();
    }

    private void SyncStageSelection()
    {
        if (_attachedShell is not { Navigation: var navigation }) return;
        var rail = this.FindControl<SukiSideMenu>("StageRail");
        if (rail is null) return;
        var item = rail.Items[(int)navigation.Stage];
        if (!ReferenceEquals(objA: rail.SelectedItem, objB: item))
            rail.SelectedItem = item;
    }

    private void OnStageSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (_attachedShell is not { Navigation: var navigation } ||
            sender is not SukiSideMenu rail || !ReferenceEquals(objA: args.Source, objB: rail))
            return;

        var selection = rail.Items.IndexOf(rail.SelectedItem);
        if (selection != (int)navigation.Stage)
        {
            switch ((DesktopWorkspaceStage)selection)
            {
                case DesktopWorkspaceStage.Open: navigation.OpenCommand.Execute(null); break;
                case DesktopWorkspaceStage.Configure when navigation.HasWorkspace: navigation.ConfigureCommand.Execute(null); break;
                case DesktopWorkspaceStage.Review when navigation.HasWorkspace: navigation.ReviewCommand.Execute(null); break;
                case DesktopWorkspaceStage.Settings: navigation.SettingsCommand.Execute(null); break;
            }
        }
        SyncStageSelection();
    }

    private void OnStartDockDragDelta(object? sender, VectorEventArgs args)
    {
        if (DataContext is not DesktopShellViewModel shell) return;
        bool isRtl = FlowDirection == Avalonia.Media.FlowDirection.RightToLeft;
        shell.Navigation.ResizeStartPane(args.Vector.X, isRtl);
    }

    private void OnStartDockKeyDown(object? sender, KeyEventArgs args)
    {
        if (DataContext is not DesktopShellViewModel shell) return;
        bool isRtl = FlowDirection == Avalonia.Media.FlowDirection.RightToLeft;
        if (args.Key == Key.Left)
        {
            shell.Navigation.ResizeStartPane(-16, isRtl);
            args.Handled = true;
        }
        else if (args.Key == Key.Right)
        {
            shell.Navigation.ResizeStartPane(16, isRtl);
            args.Handled = true;
        }
        else if (args.Key == Key.Home)
        {
            shell.Navigation.ResetStartPaneWidth();
            args.Handled = true;
        }
    }

    private void OnStartDockDoubleTapped(object? sender, TappedEventArgs args)
    {
        if (DataContext is DesktopShellViewModel shell)
            shell.Navigation.ResetStartPaneWidth();
    }

    private void OnEndDockKeyDown(object? sender, KeyEventArgs args)
    {
        if (DataContext is not DesktopShellViewModel shell) return;
        bool isRtl = FlowDirection == Avalonia.Media.FlowDirection.RightToLeft;
        if (args.Key == Key.Left)
        {
            shell.Navigation.ResizeEndPane(-16, isRtl);
            args.Handled = true;
        }
        else if (args.Key == Key.Right)
        {
            shell.Navigation.ResizeEndPane(16, isRtl);
            args.Handled = true;
        }
        else if (args.Key == Key.Home)
        {
            shell.Navigation.ResetEndPaneWidth();
            args.Handled = true;
        }
    }

    private void OnEndDockDoubleTapped(object? sender, TappedEventArgs args)
    {
        if (DataContext is DesktopShellViewModel shell)
            shell.Navigation.ResetEndPaneWidth();
    }

    private void OnAllSectionsScrollRequested(FieldViewModel field)
    {
        var shell = _attachedShell;
        Dispatcher.UIThread.Post(() =>
        {
            if (_closed || shell is null || !ReferenceEquals(objA: shell, objB: _attachedShell) ||
                !shell.Navigation.IsBoundedAllSections || !shell.Navigation.AllSectionsFields.Contains(field) ||
                this.FindControl<ListBox>("AllSectionsFieldsList") is not { } list)
                return;

            // Selection gives the virtualized list an anchor while it realizes the
            // requested row and the nested editor fulfills its own focus request.
            list.SelectedItem = field;
            list.ScrollIntoView(field);
        });
    }

    private void OnWorkspaceGotFocus(object? sender, FocusChangedEventArgs args)
    {
        if (_closed || DataContext is not DesktopShellViewModel shell) return;
        if (args.Source is Visual visual && visual.GetVisualAncestors().OfType<DesktopInspectorView>().Any())
            return;
        if ((args.Source as StyledElement)?.DataContext is FieldViewModel field)
        {
            shell.Inspector.InspectField(field);
            if (shell.Navigation.IsSectionBySectionMode && args.Source is Control editor)
                KeepFocusedEditorInView(editor);
        }
    }

    private void OnWorkspaceViewportChanged(object? sender, ScrollChangedEventArgs args)
    {
        if ((args.ViewportDelta.Y != 0 || args.ExtentDelta.Y != 0) &&
            _attachedShell is { Navigation.IsSectionBySectionMode: true } &&
            FocusManager?.GetFocusedElement() is Control { DataContext: FieldViewModel } editor &&
            editor.GetVisualAncestors().Any(ancestor => ReferenceEquals(objA: ancestor, objB: sender)))
            KeepFocusedEditorInView(editor);
    }

    private void OnWorkspaceBringIntoView(object? sender, RoutedEventArgs args)
    {
        if (_attachedShell is { Navigation.IsSectionBySectionMode: true } &&
            args.Source is Control { IsFocused: true, DataContext: FieldViewModel } editor)
            KeepFocusedEditorInView(editor);
    }

    private void KeepFocusedEditorInView(Control editor)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_closed || !editor.IsFocused || !editor.IsEffectivelyVisible ||
                editor.GetVisualAncestors().OfType<ScrollViewer>()
                    .FirstOrDefault(viewport => viewport.Name == "WorkspaceScroll") is not { } scroll ||
                scroll.GetVisualDescendants().OfType<ScrollContentPresenter>()
                    .FirstOrDefault(presenter => ReferenceEquals(objA: presenter.TemplatedParent, objB: scroll)) is not { } viewport ||
                editor.TranslatePoint(default, viewport) is not { } origin)
                return;

            double height = viewport.Bounds.Height;
            if (height <= 0 || editor.Bounds.Height > height) return;
            double delta = origin.Y < 0 ? origin.Y : Math.Max(val1: 0, val2: origin.Y + editor.Bounds.Height - height);
            if (Math.Abs(delta) >= 1)
                scroll.Offset = new Vector(x: scroll.Offset.X,
                    y: Math.Clamp(value: scroll.Offset.Y + delta, min: 0, max: Math.Max(val1: 0, val2: scroll.Extent.Height - height)));
        }, DispatcherPriority.Loaded);
    }

    private void OnUnhandledKeyDown(object? sender, KeyEventArgs args)
    {
        if (DataContext is not DesktopShellViewModel shell) return;
        var modifiers = Avalonia.Application.Current!.PlatformSettings!.HotkeyConfiguration.CommandModifiers;
        if (_informationalDialogs.IsShowing &&
            (args.Key != Key.Escape || args.KeyModifiers != KeyModifiers.None))
        {
            args.Handled = ((args.KeyModifiers & modifiers) == modifiers &&
                args.Key is Key.O or Key.K or Key.Enter or Key.Z or Key.Y or Key.E) ||
                (args.KeyModifiers == KeyModifiers.None && args.Key is Key.F2 or Key.F7 or Key.F8 or Key.F9) ||
                (args.KeyModifiers == KeyModifiers.Shift && args.Key == Key.OemQuestion);
            return;
        }
        if (args.Key == Key.F2 && args.KeyModifiers == KeyModifiers.None)
        {
            if (shell.ToggleInspectorCommand.CanExecute(null))
            {
                shell.ToggleInspectorCommand.Execute(null);
                args.Handled = true;
            }
            return;
        }
        if (args.Key == Key.F7 && args.KeyModifiers == KeyModifiers.None)
        {
            if (shell.Navigation.JumpNextErrorCommand.CanExecute(null))
            {
                shell.Navigation.JumpNextErrorCommand.Execute(null);
                args.Handled = true;
            }
            return;
        }
        if (args.Key == Key.F8 && args.KeyModifiers == KeyModifiers.None)
        {
            if (shell.Navigation.JumpNextRequiredCommand.CanExecute(null))
            {
                shell.Navigation.JumpNextRequiredCommand.Execute(null);
                args.Handled = true;
            }
            return;
        }
        if (args.Key == Key.F9 && args.KeyModifiers == KeyModifiers.None)
        {
            if (shell.Navigation.JumpNextUnvisitedCommand.CanExecute(null))
            {
                shell.Navigation.JumpNextUnvisitedCommand.Execute(null);
                args.Handled = true;
            }
            return;
        }
        if (args.Key == Key.Escape && args.KeyModifiers == KeyModifiers.None)
        {
            Popup? popup = OpenedPopups.Count > 0 ? OpenedPopups[^1] : null;
            if (popup is not null)
            {
                while (popup.OpenedPopups.Count > 0) popup = popup.OpenedPopups[^1];
                popup.Close();
            }
            else if (_informationalDialogs.IsShowing)
            {
                _informationalDialogs.Dismiss();
            }
            else if (shell.Navigation.IsDiscoveryOpen)
            {
                shell.Navigation.CloseCommandPaletteCommand.Execute(null);
            }
            else if (shell.Navigation.IsEndDockOpen)
            {
                shell.CloseEndDock();
            }
            else shell.CancelCommand.Execute(null);
            args.Handled = true;
            return;
        }
        if (args.Key == Key.OemQuestion && args.KeyModifiers == KeyModifiers.Shift &&
            FocusManager?.GetFocusedElement() is not TextBox)
        {
            shell.OpenShortcutsHelpCommand.Execute(null);
            args.Handled = true;
            return;
        }
        if (args.KeyModifiers == (modifiers | KeyModifiers.Shift))
        {
            if (args.Key == Key.Z && shell.Workspace.RedoCommand.CanExecute(null))
            {
                shell.Workspace.RedoCommand.Execute(null);
                args.Handled = true;
            }
            else if (args.Key == Key.K && shell.Workspace.ToggleNamingModeCommand.CanExecute(null))
            {
                shell.Workspace.ToggleNamingModeCommand.Execute(null);
                args.Handled = true;
            }
            else if (args.Key == Key.E && shell.OpenDocumentModeCommand.CanExecute(null))
            {
                shell.OpenDocumentModeCommand.Execute(null);
                args.Handled = true;
            }
            return;
        }
        if (args.KeyModifiers != modifiers) return;
        var command = args.Key switch
        {
            Key.O => (System.Windows.Input.ICommand)shell.FocusDefinitionPathCommand,
            Key.K => shell.OpenCommandPaletteCommand,
            Key.Enter => shell.ReviewAndPrepareCommand,
            Key.Z => shell.Workspace.UndoCommand,
            Key.Y => shell.Workspace.RedoCommand,
            _ => null
        };
        if (command?.CanExecute(null) != true) return;
        command.Execute(null);
        args.Handled = true;
    }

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
            if (shell.Navigation.IsOverlayEndDockVisible)
                shell.CloseEndDock(); // Reveal any pending-write close decision without retiring the draft.
            bool close = await shell.RequestCloseAsync();
            if (!close || _closed || !ReferenceEquals(objA: DataContext, objB: shell)) return;
            _allowClose = true;
            Close();
        }
        catch (Exception)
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
        RemoveHandler(InputElement.KeyDownEvent, OnUnhandledKeyDown);
        RemoveHandler(InputElement.GotFocusEvent, OnWorkspaceGotFocus);
        DetachNavigation();
        _notifications.Dispose();
        var shell = DataContext as DesktopShellViewModel;
        DataContext = null;
        shell?.Dispose();
    }
}
