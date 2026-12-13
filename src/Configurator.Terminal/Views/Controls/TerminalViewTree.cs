namespace Configurator.Terminal.Views.Controls;

using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

/// <summary>Transfers new controls to the Terminal.Gui disposal tree. Retained references are borrowed.</summary>
internal static class TerminalViewTree
{
    internal static T AddChild<T>(this View owner, T child) where T : View
    {
        try
        {
            owner.Add(child);
            if (child.SuperView != owner)
                throw new InvalidOperationException("The terminal parent did not accept its child view.");
            return child;
        }
        finally
        {
            // A cancelled SubViewAdding event leaves the child outside the parent's disposal tree.
            if (child.SuperView is null) child.Dispose();
        }
    }

    internal static void AddDialogAction(this Dialog dialog, string title, Action run, bool isDefault = false)
    {
        Button? button = new() { Text = title, IsDefault = isDefault };
        try
        {
            BindAction(button, run);
            dialog.AddButton(button);
            button = null;
        }
        finally { button?.Dispose(); }
    }

    internal static void AddAction(this View owner, int row, string title, Action run, Dim? width = null, bool enabled = true)
    {
        Button? button = new()
        {
            X = 0,
            Y = row,
            Height = 1,
            Text = title,
            ShadowStyle = null,
            Enabled = enabled
        };
        try
        {
            if (width is not null) button.Width = width;
            BindAction(button, run);
            owner.Add(button);
            if (button.SuperView == owner) button = null;
        }
        finally { button?.Dispose(); }
    }

    internal static Pos AddCaption(this View owner, int x, Pos y, Dim width, string text, bool visible = true,
        Dim? height = null)
    {
        Label? label = new() { X = x, Y = y, Width = width, Height = height ?? 1, Text = text, Visible = visible };
        try
        {
            owner.Add(label);
            if (label.SuperView != owner)
                throw new InvalidOperationException("The terminal parent did not accept its caption.");
            Label attached = label;
            label = null;
            return Pos.Bottom(attached);
        }
        finally { label?.Dispose(); }
    }

    private static void BindAction(Button button, Action run)
    {
        button.Accepting += (_, args) =>
        {
            args.Handled = true;
            run();
        };
    }
}
