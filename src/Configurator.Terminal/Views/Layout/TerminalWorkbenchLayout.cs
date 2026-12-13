namespace Configurator.Terminal.Views.Layout;

using System.Drawing;
using System.Globalization;
using System.Text;
using Configurator.Terminal.Views.Controls;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

/// <summary>Places one frame of the workbench. Visible buttons wrap within the current
/// column and the docked navigator reserves space only below the full-width header.</summary>
internal sealed class TerminalWorkbenchLayout
{
    private readonly int _height;
    private readonly int _footer;
    private int _left;
    private int _width;
    private int _row;

    internal TerminalWorkbenchLayout(Size viewport, Size fallback)
    {
        _width = Math.Max(val1: 1, val2: viewport.Width > 0 ? viewport.Width : fallback.Width);
        _height = Math.Max(val1: 1, val2: viewport.Height > 0 ? viewport.Height : fallback.Height);
        _footer = Math.Max(val1: 2, val2: _height - 2);
    }

    internal int ContentHeight => Math.Max(val1: 25, val2: _height);

    internal static int MeasureButtonWidth(string text, int maxWidth)
    {
        int columns = 0;
        foreach (Rune rune in text.Replace(oldValue: "_", newValue: string.Empty, StringComparison.Ordinal).EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) != UnicodeCategory.NonSpacingMark)
                columns += 1;
        }
        return Math.Min(val1: maxWidth, val2: Math.Max(val1: 6, val2: columns + 4));
    }

    internal void Buttons(params Button[] buttons)
    {
        int x = _left;
        foreach (Button button in buttons)
        {
            if (!button.Visible) continue;
            int width = MeasureButtonWidth(button.Text, _width);
            if (x > _left && x + width > _left + _width)
            {
                x = _left;
                _row++;
            }
            Place(button, x: x, y: _row, width: width, height: 1);
            x += width + 1;
        }
        if (x != _left) _row++;
    }

    internal void Disclosure(Label disclosure)
    {
        if (!disclosure.Visible) return;
        disclosure.Y = _row;
        _row += disclosure.Text.Count(character => character == '\n') + 1;
    }

    internal void Footer(TextField status, StatusBar bar)
    {
        status.Visible = true;
        Place(status, x: 0, y: _footer, width: _width, height: 1);
        bar.Visible = true;
        Place(bar, x: 0, y: _footer + 1, width: _width, height: 1);
    }

    internal void Dock(TerminalSectionNavigator navigator)
    {
        if (_width <= 40) return;
        Place(navigator, x: 0, y: _row, width: 32, height: Math.Max(val1: 4, val2: _footer - _row));
        _left = 33;
        _width = Math.Max(val1: 20, val2: _width - _left);
    }

    internal void Row(View view, int height = 1)
    {
        Place(view, x: _left, y: _row, width: _width, height: height);
        _row += height;
    }

    internal void Gap() => _row++;

    internal void FieldEditor(View helpPane, Label help, TextField input, SecretTextField masked)
    {
        Row(helpPane, _height < 22 ? 3 : 4);
        help.X = 0;
        help.Y = 0;
        help.Width = Dim.Fill();
        Place(input, x: _left, y: _row, width: _width, height: 1);
        Row(masked);
    }

    internal void ImportComparison(Label comparison, Label fileLabel, TextField path)
    {
        int remaining = Math.Max(val1: 4, val2: _footer - _row);
        Row(comparison, Math.Clamp(value: remaining - 3, min: 1, max: 3));

        int labelWidth = Math.Min(val1: 18, val2: Math.Max(val1: 8, val2: fileLabel.Text.Length + 1));
        if (_width - labelWidth < 18)
        {
            Row(fileLabel);
            Row(path);
            return;
        }
        Place(fileLabel, x: _left, y: _row, width: labelWidth, height: 1);
        Place(path, x: _left + labelWidth, y: _row, width: _width - labelWidth, height: 1);
        _row++;
    }

    internal void Receipt(Label actions, Label receipt)
    {
        Place(actions, x: _left, y: _row, width: _width, height: 2);
        if (actions.Visible) _row += 2;
        Row(receipt, Math.Max(val1: 2, val2: _footer - _row));
    }

    private static void Place(View view, int x, int y, int width, int height)
    {
        view.X = x;
        view.Y = y;
        view.Width = width;
        view.Height = height;
    }
}
