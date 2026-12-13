namespace Configurator.Desktop.Views.Behaviors;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Desktop.Platform.Dialogs;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Panels;
using Configurator.Desktop.Views.Windows;
using SukiUI.Controls;

internal sealed class DesktopWorkspaceFocus(MainWindow window, DesktopInformationalDialogs dialogs)
{
    private DesktopShellViewModel? _attachedShell;
    private Control? _diagnosticsInvoker;
    private bool _diagnosticsWasOpen;

    internal void Attach(DesktopShellViewModel shell)
    {
        _attachedShell = shell;
        shell.Navigation.AllSectionsScrollRequested += OnAllSectionsScrollRequested;
    }

    internal void Detach()
    {
        if (_attachedShell is null) return;
        _attachedShell.Navigation.AllSectionsScrollRequested -= OnAllSectionsScrollRequested;
        _attachedShell = null;
        _diagnosticsInvoker = null;
        _diagnosticsWasOpen = false;
    }

    internal void DockChanged(DesktopNavigationViewModel diagnostics)
    {
        if (diagnostics.Layout.IsEndDockOpen == _diagnosticsWasOpen) return;
        _diagnosticsWasOpen = diagnostics.Layout.IsEndDockOpen;
        if (_diagnosticsWasOpen)
        {
            _diagnosticsInvoker = window.FocusManager?.GetFocusedElement() as Control;
            Dispatcher.UIThread.Post(() => FocusDock(diagnostics), DispatcherPriority.Loaded);
        }
        else
        {
            var invoker = _diagnosticsInvoker;
            _diagnosticsInvoker = null;
            Dispatcher.UIThread.Post(() => RestoreInvoker(diagnostics, invoker), DispatcherPriority.Loaded);
        }
    }

    private void FocusDock(DesktopNavigationViewModel diagnostics)
    {
        if (_attachedShell?.Navigation != diagnostics || !diagnostics.Layout.IsEndDockOpen ||
            !diagnostics.Layout.IsOverlayEndDockVisible) return;
        string tab = diagnostics.Layout.ActiveEndDockTab switch
        {
            DesktopEndDockTab.Diff => "DiffDockTab",
            DesktopEndDockTab.Document => "DocumentDockTab",
            _ => "InspectorDockTab"
        };
        window.FindControl<Button>(tab)?.Focus();
    }

    private void RestoreInvoker(DesktopNavigationViewModel diagnostics, Control? invoker)
    {
        if (_attachedShell?.Navigation != diagnostics || diagnostics.Layout.IsEndDockOpen ||
            !diagnostics.Layout.IsConfigure || dialogs.IsShowing) return;
        if (invoker is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && invoker.Focus()) return;
        window.FindControl<Button>("ConfigureTools")?.Focus();
    }

    internal void StageChanged(DesktopShellViewModel shell)
    {
        var stage = shell.Navigation.Layout.Stage;
        int focusRequest = shell.FocusRequestGeneration;
        Dispatcher.UIThread.Post(() =>
        {
            if (!window.IsVisible || !ReferenceEquals(objA: shell, objB: _attachedShell) ||
                stage != shell.Navigation.Layout.Stage || focusRequest != shell.FocusRequestGeneration ||
                dialogs.IsShowing ||
                window.FocusManager?.GetFocusedElement() is Control { IsEffectivelyVisible: true, IsEffectivelyEnabled: true })
                return;

            if (window.FindControl<SukiSideMenu>("StageRail")?.SelectedItem is Control stageItem)
                stageItem.Focus();
        }, DispatcherPriority.Loaded);
    }

    private void OnAllSectionsScrollRequested(FieldViewModel field)
    {
        var shell = _attachedShell;
        Dispatcher.UIThread.Post(() =>
        {
            if (shell is null || !ReferenceEquals(objA: shell, objB: _attachedShell) ||
                !shell.Navigation.Layout.IsBoundedAllSections || !shell.Navigation.AllSectionsFields.Contains(field) ||
                window.FindControl<ListBox>("AllSectionsFieldsList") is not { } list)
                return;

            // Selection gives the virtualized list an anchor while it realizes the
            // requested row and the nested editor fulfills its own focus request.
            list.SelectedItem = field;
            list.ScrollIntoView(field);
        });
    }

    internal void OnWorkspaceGotFocus(object? sender, FocusChangedEventArgs args)
    {
        if (_attachedShell is not { } shell) return;
        if (args.Source is Visual visual && visual.GetVisualAncestors().OfType<DesktopInspectorView>().Any())
            return;
        if ((args.Source as StyledElement)?.DataContext is FieldViewModel field)
        {
            shell.Inspector.InspectField(field);
            if (shell.Navigation.Layout.IsSectionBySectionMode && args.Source is Control editor)
                KeepFocusedEditorInView(editor);
        }
    }

    internal void OnWorkspaceViewportChanged(object? sender, ScrollChangedEventArgs args)
    {
        if ((args.ViewportDelta.Y != 0 || args.ExtentDelta.Y != 0) &&
            _attachedShell is { Navigation.Layout.IsSectionBySectionMode: true } &&
            window.FocusManager?.GetFocusedElement() is Control { DataContext: FieldViewModel } editor &&
            editor.GetVisualAncestors().Any(ancestor => ReferenceEquals(objA: ancestor, objB: sender)))
            KeepFocusedEditorInView(editor);
    }

    internal void OnWorkspaceBringIntoView(object? sender, RoutedEventArgs args)
    {
        if (_attachedShell is { Navigation.Layout.IsSectionBySectionMode: true } &&
            args.Source is Control { IsFocused: true, DataContext: FieldViewModel } editor)
            KeepFocusedEditorInView(editor);
    }

    internal void KeepFocusedEditorInView(Control editor)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_attachedShell is not null && editor.IsFocused && editor.IsEffectivelyVisible)
                RevealEditor(editor);
        }, DispatcherPriority.Loaded);
    }

    private static void RevealEditor(Control editor)
    {
        if (editor.GetVisualAncestors().OfType<ScrollViewer>()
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
    }
}
