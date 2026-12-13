namespace Configurator.Terminal.Views.Windows;

using Configurator.Terminal.Views.Layout;
using global::Terminal.Gui.Drawing;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

/// <summary>Tracks only persistent workbench controls for relabeling, never transient dialog buttons.</summary>
internal sealed class TerminalWorkbenchButtons(TerminalWindow window, Action<string, Action> execute)
{
    private readonly Dictionary<View, string> _localizedControls = [];
    internal string? RenderedLocale { get; private set; }

    internal void RegisterLabels(TerminalWorkbenchControls controls)
    {
        _localizedControls.Remove(controls.Header.Naming);
        _localizedControls.Add(controls.Review.FileLabel, "ImportFile");
        _localizedControls.Add(controls.Files.Summary, "FilesStageSummary");
    }

    internal void Refresh(string locale, TerminalWorkbenchControls controls)
    {
        RenderedLocale = locale;
        window.Title = window.LocalizedText("WindowTitle");
        foreach ((View control, string key) in _localizedControls) control.Text = window.LocalizedText(key);
        controls.Footer.RefreshLocale(window.LocalizedText);
    }

    internal Button Create(string key, int x, int y, Action action)
    {
        var button = new Button
        {
            X = x,
            Y = y,
            Width = TerminalWorkbenchLayout.MeasureButtonWidth(window.LocalizedText(key), 30),
            Height = 1,
            Text = window.LocalizedText(key),
            BorderStyle = LineStyle.None,
            ShadowStyle = null
        };
        button.Accepting += (_, args) =>
        {
            args.Handled = true;
            execute(key, action);
        };
        if (RenderedLocale is null) _localizedControls.Add(button, key);
        return button;
    }
}
