namespace Configurator.Terminal.Views.Dialogs;

using System.Drawing;
using System.Text;
using Configurator.Terminal.Resources;
using Configurator.Terminal.Views.Controls;
using global::Terminal.Gui.App;
using global::Terminal.Gui.Input;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

/// <summary>Modal keyboard shortcut reference accessible via '?' or 'F1'.</summary>
internal sealed class TerminalShortcutsDialog : Dialog
{
    private View Body { get; }
    private Label ReferenceText { get; }

    internal TerminalShortcutsDialog(string locale, IApplication? application = null)
    {
        Title = TerminalStrings.Get(key: "ShortcutsTitle", locale: locale);
        X = Pos.Center();
        Y = Pos.Center();
        Width = Dim.Percent(85);
        Height = Dim.Percent(85);

        string reference = TerminalStrings.Get(key: "ShortcutsReference", locale: locale);

        Body = this.AddChild(new View
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(2),
            CanFocus = true
        });
        Body.ViewportSettings |= ViewportSettingsFlags.HasVerticalScrollBar;

        ReferenceText = Body.AddChild(new Label
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Auto(DimAutoStyle.Text, 1),
            Text = reference,
            HotKeySpecifier = (Rune)0xffff
        });

        int lineCount = Math.Max(val1: 1, val2: ReferenceText.Text.Split('\n').Length);
        Body.SetContentSize(new Size(width: 68, height: lineCount + 1));
        Body.KeyDown += (_, key) =>
        {
            if (key == Key.CursorDown || key == new Key('j')) { Body.ScrollVertical(1); key.Handled = true; }
            else if (key == Key.CursorUp || key == new Key('k')) { Body.ScrollVertical(-1); key.Handled = true; }
            else if (key == Key.PageDown) { Body.ScrollVertical(Math.Max(val1: 1, val2: Body.Viewport.Height - 1)); key.Handled = true; }
            else if (key == Key.PageUp) { Body.ScrollVertical(-Math.Max(val1: 1, val2: Body.Viewport.Height - 1)); key.Handled = true; }
        };

        this.AddDialogAction(TerminalStrings.Get(key: "Close", locale: locale),
            () => application?.RequestStop(this), isDefault: true);
    }
}
