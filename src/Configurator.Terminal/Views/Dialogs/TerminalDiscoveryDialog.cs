namespace Configurator.Terminal.Views.Dialogs;

using System.Collections.ObjectModel;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal.Resources;
using Configurator.Terminal.Views.Controls;
using global::Terminal.Gui.App;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

/// <summary>Centered search and filter dialog backed by DefinitionDiscovery.Search without exposing answers.</summary>
internal sealed class TerminalDiscoveryDialog : Dialog
{
    private readonly DefinitionFormModel _form;
    private readonly IApplication? _application;
    private TextField QueryField { get; }
    private Button FilterButton { get; }
    private ListView ResultsList { get; }
    private Label OutputReach { get; }
    private DefinitionDiscoveryFilter _filter = DefinitionDiscoveryFilter.All;
    private IReadOnlyList<DefinitionDiscoveryMatch> _matches = [];

    internal TerminalDiscoveryDialog(DefinitionFormModel form, IApplication? application = null)
    {
        _form = form;
        _application = application;
        Title = TerminalStrings.Get(key: "DiscoveryTitle", locale: form.Locale);
        X = Pos.Center();
        Y = Pos.Center();
        Width = 70;
        Height = 18;

        QueryField = this.AddChild(new TextField
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(22),
            Height = 1
        });
        FilterButton = this.AddChild(new Button
        {
            X = Pos.Right(QueryField) + 1,
            Y = 0,
            Width = 20,
            Text = $"{TerminalStrings.Get(key: "DialogFilter", locale: form.Locale)}: {_filter}"
        });
        FilterButton.Accepting += (_, args) =>
        {
            args.Handled = true;
            CycleFilter();
        };
        ResultsList = this.AddChild(new ListView
        {
            X = 0,
            Y = 2,
            Width = Dim.Fill(),
            Height = Dim.Fill(4),
            CanFocus = true
        });
        OutputReach = this.AddChild(new Label
        {
            X = 0,
            Y = Pos.Bottom(ResultsList),
            Width = Dim.Fill(),
            Height = 1,
            CanFocus = false,
            TextAlignment = form.Direction == "rtl" ? Alignment.End : Alignment.Start
        });
        BindActions();
        SetSearch(string.Empty, DefinitionDiscoveryFilter.All);
    }

    private void BindActions()
    {
        ResultsList.ValueChanged += (_, _) => UpdateOutputReach();
        QueryField.ValueChanged += (_, _) => SetSearch(QueryField.Text, _filter);
        ResultsList.Accepting += (_, args) =>
        {
            args.Handled = true;
            if (ResultsList.SelectedItem is { } selected) ActivateMatch(selected);
        };

        this.AddDialogAction(TerminalStrings.Get(key: "DialogJump", locale: _form.Locale), () =>
        {
            ActivateMatch(ResultsList.SelectedItem ?? 0);
        }, isDefault: true);
        this.AddDialogAction(TerminalStrings.Get(key: "DialogCancel", locale: _form.Locale), () =>
        {
            SelectedPath = null;
            _application?.RequestStop(this);
        });
    }

    internal IReadOnlyList<DefinitionDiscoveryMatch> Matches => _matches;
    internal DefinitionPath? SelectedPath { get; private set; }

    internal void SetSearch(string query, DefinitionDiscoveryFilter filter = DefinitionDiscoveryFilter.All)
    {
        _filter = filter;
        FilterButton.Text = $"{TerminalStrings.Get(key: "DialogFilter", locale: _form.Locale)}: {_filter}";
        string bounded = query.Length > 256 ? query[..256] : query;
        DefinitionDiscoverySnapshot snapshot = DefinitionDiscovery.Search(
            _form.Projection.Entries,
            new DefinitionDiscoverySelection(bounded, includeInactive: false, filter: filter));
        _matches = snapshot.Matches;

        string[] items = _matches.Select(match =>
        {
            DefinitionDiscoveryEntry e = match.Entry;
            string flag = e.NeedsAttention ? "[!]" : e.IsRequired && !e.IsReady ? "[*]" : "[ ]";
            string raw = $"{flag} {e.SectionTitle} / {e.Title}";
            return new string(raw.Select(ch => char.IsControl(ch) ? ' ' : ch).ToArray());
        }).ToArray();
        ResultsList.SetSource(new ObservableCollection<string>(items));
        if (items.Length > 0) ResultsList.SelectedItem = 0;
        UpdateOutputReach();
    }

    private void UpdateOutputReach()
    {
        if (ResultsList.SelectedItem is not int index || index < 0 || index >= _matches.Count)
        {
            OutputReach.Text = string.Empty;
            return;
        }

        OutputReach.Text = TerminalStrings.Get(key: _matches[index].Entry.OutputReach switch
        {
            DefinitionOutputReach.Never => "OutputReachNever",
            DefinitionOutputReach.Conditional => "OutputReachConditional",
            DefinitionOutputReach.Always => "OutputReachAlways",
            _ => throw new InvalidOperationException("Unknown output reach.")
        }, locale: _form.Locale);
    }

    internal bool ActivateMatch(int index)
    {
        if (index < 0 || index >= _matches.Count) return false;
        DefinitionDiscoveryEntry entry = _matches[index].Entry;
        DefinitionPath literal = DefinitionPath.FromSegments([entry.FieldId, .. entry.RelativePath]);
        if (!_form.FocusEditor(literal, preserveDiscovery: true)) return false;
        SelectedPath = literal;
        _application?.RequestStop(this);
        return true;
    }

    private void CycleFilter()
    {
        DefinitionDiscoveryFilter[] all = Enum.GetValues<DefinitionDiscoveryFilter>();
        int next = (Array.IndexOf(all, _filter) + 1) % all.Length;
        SetSearch(QueryField.Text, all[next]);
    }
}
