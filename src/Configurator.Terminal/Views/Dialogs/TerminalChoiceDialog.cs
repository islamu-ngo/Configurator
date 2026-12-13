namespace Configurator.Terminal.Views.Dialogs;

using System.Collections.ObjectModel;
using Configurator.Presentation;
using Configurator.Terminal.Resources;
using Configurator.Terminal.Views.Controls;
using global::Terminal.Gui.App;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

/// <summary>Centered keyboard-navigable choice selector surfacing display labels, wire tokens, explanations and deprecations.</summary>
internal sealed class TerminalChoiceDialog : Dialog
{
    private readonly IReadOnlyList<DefinitionChoicePresentation> _choices;
    private readonly string _locale;
    private ListView Options { get; }
    private Label Detail { get; }
    private int _highlightedIndex;

    internal TerminalChoiceDialog(IReadOnlyList<DefinitionChoicePresentation> choices, string locale,
        string? currentWireToken = null, IApplication? application = null,
        Func<DefinitionChoicePresentation, bool>? isChecked = null)
    {
        _choices = choices;
        _locale = locale;
        Title = TerminalStrings.Get(key: "ChoiceDialogTitle", locale: locale);
        X = Pos.Center();
        Y = Pos.Center();
        Width = 68;
        Height = 16;

        Options = this.AddChild(new ListView
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(4),
            CanFocus = true
        });
        string[] lines = choices.Select(choice =>
            (isChecked is null ? "" : isChecked(choice) ? "[x] " : "[ ] ") + FormatOptionLine(choice, locale)).ToArray();
        Options.SetSource(new ObservableCollection<string>(lines));

        Detail = this.AddChild(new Label
        {
            X = 0,
            Y = Pos.Bottom(Options),
            Width = Dim.Fill(),
            Height = 2
        });

        InitializeSelection(currentWireToken);
        BindActions(application);
    }

    private void InitializeSelection(string? currentWireToken)
    {
        int initialIndex = currentWireToken is null
            ? 0
            : Math.Max(val1: 0, val2: _choices.ToList().FindIndex(choice =>
                string.Equals(a: choice.WireToken, b: currentWireToken, StringComparison.Ordinal)));
        if (_choices.Count > 0)
        {
            Options.SelectedItem = initialIndex;
            _highlightedIndex = initialIndex;
        }
        UpdateDetail();
    }

    private void BindActions(IApplication? application)
    {
        Options.ValueChanged += (_, _) =>
        {
            if (Options.SelectedItem is { } selected && selected >= 0 && selected < _choices.Count)
            {
                _highlightedIndex = selected;
                UpdateDetail();
            }
        };
        Options.Accepting += (_, args) =>
        {
            args.Handled = true;
            if (Options.SelectedItem is { } selected) SelectIndex(selected);
            if (ConfirmSelection()) application?.RequestStop(this);
        };

        this.AddDialogAction(TerminalStrings.Get(key: "DialogApply", locale: _locale), () =>
        {
            if (ConfirmSelection()) application?.RequestStop(this);
        }, isDefault: true);
        this.AddDialogAction(TerminalStrings.Get(key: "DialogCancel", locale: _locale), () =>
        {
            SelectedChoice = null;
            application?.RequestStop(this);
        });
    }

    internal DefinitionChoicePresentation? SelectedChoice { get; private set; }

    internal bool SelectIndex(int index)
    {
        if (index < 0 || index >= _choices.Count) return false;
        _highlightedIndex = index;
        Options.SelectedItem = index;
        UpdateDetail();
        return true;
    }

    internal bool ConfirmSelection()
    {
        if (_highlightedIndex < 0 || _highlightedIndex >= _choices.Count) return false;
        SelectedChoice = _choices[_highlightedIndex];
        return true;
    }

    private void UpdateDetail()
    {
        if (_highlightedIndex < 0 || _highlightedIndex >= _choices.Count)
        {
            Detail.Text = string.Empty;
            return;
        }
        DefinitionChoicePresentation item = _choices[_highlightedIndex];
        var parts = new List<string>();
        if (item.HasCopyableWireToken && !string.IsNullOrEmpty(item.WireToken) &&
            !string.Equals(a: item.WireToken, b: item.DisplayLabel, StringComparison.Ordinal))
            parts.Add($"[{item.WireToken}]");
        if (item.Explanation is { Length: > 0 } exp) parts.Add(exp);
        if (item.IsDeprecated)
            parts.Add(item.DeprecationGuidance is { Length: > 0 } dep
                ? TerminalStrings.Get(key: "DeprecatedBadge", locale: _locale) + ": " + dep
                : TerminalStrings.Get(key: "DeprecatedBadge", locale: _locale));
        Detail.Text = new string(string.Join(" — ", parts)
            .Select(ch => char.IsControl(ch) ? ' ' : ch).ToArray());
    }

    private static string FormatOptionLine(DefinitionChoicePresentation choice, string locale)
    {
        string text = choice.Label;
        if (choice.HasCopyableWireToken && !string.IsNullOrEmpty(choice.WireToken) &&
            !string.Equals(a: choice.WireToken, b: text, StringComparison.Ordinal))
            text += $" ({choice.WireToken})";
        if (choice.IsDeprecated)
            text += " [" + TerminalStrings.Get(key: "DeprecatedBadge", locale: locale) + "]";
        return new(text.Select(ch => char.IsControl(ch) ? ' ' : ch).ToArray());
    }
}
