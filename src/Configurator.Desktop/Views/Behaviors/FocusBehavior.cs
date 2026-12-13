namespace Configurator.Desktop.Views.Behaviors;

using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Configurator.Desktop.ViewModels.Fields;

/// <summary>Bridges declarative focus requests to native controls without exposing controls to viewmodels.</summary>
internal sealed class FocusBehavior : AvaloniaObject
{
    public static readonly AttachedProperty<int> RequestProperty =
        AvaloniaProperty.RegisterAttached<FocusBehavior, Control, int>("Request");

    public static readonly AttachedProperty<bool> OnOpenedProperty =
        AvaloniaProperty.RegisterAttached<FocusBehavior, Control, bool>("OnOpened");

    public static readonly AttachedProperty<string?> TargetProperty =
        AvaloniaProperty.RegisterAttached<FocusBehavior, Control, string?>("Target");

    private static readonly AttachedProperty<Action?> CancelPendingProperty =
        AvaloniaProperty.RegisterAttached<FocusBehavior, Control, Action?>("CancelPending");

    public static ICommand FocusCommand { get; } = new RelayCommand<Control>(control => control?.Focus());

    static FocusBehavior()
    {
        TargetProperty.Changed.AddClassHandler<Control>((control, _) =>
        {
            if (GetRequest(control) > 0) Focus(control);
        });
        RequestProperty.Changed.AddClassHandler<Control>((control, args) =>
        {
            if (args.NewValue is int request && request > 0)
                Focus(control);
        });
        OnOpenedProperty.Changed.AddClassHandler<Control>((control, args) =>
        {
            if (args.NewValue is true)
                control.AttachedToVisualTree += OnAttached;
            else
                control.AttachedToVisualTree -= OnAttached;
        });
    }

    public static int GetRequest(Control control) => control.GetValue(RequestProperty);
    public static void SetRequest(Control control, int value) => control.SetValue(RequestProperty, value);
    public static bool GetOnOpened(Control control) => control.GetValue(OnOpenedProperty);
    public static void SetOnOpened(Control control, bool value) => control.SetValue(OnOpenedProperty, value);
    public static string? GetTarget(Control control) => control.GetValue(TargetProperty);
    public static void SetTarget(Control control, string? value) => control.SetValue(TargetProperty, value);

    private static void OnAttached(object? sender, VisualTreeAttachmentEventArgs args)
    {
        if (sender is Control control)
            Focus(control);
    }

    private static void Focus(Control control)
    {
        control.GetValue(CancelPendingProperty)?.Invoke();
        if (control is Window)
        {
            if (GetTarget(control) is not { } name) return;
            // Stage selection and its template must settle before moving focus into the body.
            int request = GetRequest(control);
            Dispatcher.UIThread.Post(() =>
            {
                if (control.IsAttachedToVisualTree() && GetRequest(control) == request && GetTarget(control) == name)
                    FocusTarget(control);
            }, DispatcherPriority.Loaded);
            return;
        }
        FocusTarget(control);
    }

    private static Control Resolve(Control owner) => owner is Window window && GetTarget(owner) is { } name
        ? window.GetLogicalDescendants().OfType<Control>().FirstOrDefault(item => item.Name == name) ?? owner : owner;

    private static bool TryFocusVisible(Control target) =>
        target.IsLoaded && target.IsEffectivelyVisible && target.IsEffectivelyEnabled && target.Focus();

    private static void FocusTarget(Control control)
    {
        control.GetValue(CancelPendingProperty)?.Invoke();
        Control target = Resolve(control);
        bool Current() => target.DataContext is not FieldViewModel field || field.IsFocusRequestCurrent;
        if (!Current()) return;
        if (TryFocusVisible(target))
        {
            target.BringIntoView();
            return;
        }

        void Cancel()
        {
            target.PropertyChanged -= Ready;
            target.AttachedToVisualTree -= Attached;
            target.LayoutUpdated -= LayoutReady;
            control.DetachedFromVisualTree -= Detached;
            control.ClearValue(CancelPendingProperty);
        }
        void TryFocus()
        {
            if (!Current()) { Cancel(); return; }
            if (target.IsAttachedToVisualTree() && TryFocusVisible(target))
            {
                target.BringIntoView();
                Cancel();
            }
        }
        void Ready(object? sender, AvaloniaPropertyChangedEventArgs args) => TryFocus();
        void Attached(object? sender, VisualTreeAttachmentEventArgs args) => TryFocus();
        void LayoutReady(object? sender, EventArgs args) => TryFocus();
        void Detached(object? sender, VisualTreeAttachmentEventArgs args) => Cancel();
        target.PropertyChanged += Ready;
        target.AttachedToVisualTree += Attached;
        target.LayoutUpdated += LayoutReady;
        control.DetachedFromVisualTree += Detached;
        Action cancel = Cancel;
        control.SetValue(CancelPendingProperty, cancel);
        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(objA: control.GetValue(CancelPendingProperty), objB: cancel)) TryFocus();
        }, DispatcherPriority.Loaded);
    }
}
