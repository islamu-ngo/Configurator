namespace Configurator.Terminal.Views.Dialogs;

using System.Text;
using Configurator.Presentation;
using Configurator.Terminal.Resources;
using Configurator.Terminal.Views.Controls;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

/// <summary>Retains only candidate identities and deliberate choices; previews are read when displayed.</summary>
internal sealed class TerminalTransferReviewDialog : Dialog
{
    private readonly DefinitionFormModel _form;
    private readonly DefinitionTransitionTransferPlan _review;
    private readonly global::Terminal.Gui.App.IApplication? _application;
    private readonly HashSet<int> _selected;
    private Label Detail { get; }
    private Button Toggle { get; }
    private int _index;

    internal TerminalTransferReviewDialog(DefinitionFormModel form, DefinitionTransitionTransferPlan review,
        global::Terminal.Gui.App.IApplication? application = null)
    {
        _form = form;
        _review = review;
        _application = application;
        _selected = review.Candidates.Where(candidate => candidate.SelectedByDefault && !candidate.DestinationProvided)
            .Select(candidate => candidate.Id).ToHashSet();
        Title = ReviewText("TransferReviewTitle");
        Width = Dim.Percent(90);
        Height = 17;
        Detail = this.AddChild(new Label
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = 7,
            HotKeySpecifier = (Rune)0xffff
        });
        this.AddAction(8, TerminalStrings.Get(key: "TransferNextCandidate", locale: form.Locale), MoveCandidate);
        Toggle = this.AddChild(new Button
        {
            X = 0,
            Y = 9,
            Height = 1,
            ShadowStyle = null,
            Text = TerminalStrings.Get(key: "TransferSelect", locale: form.Locale)
        });
        Toggle.Accepting += (_, args) => { args.Handled = true; ToggleCandidate(); };
        this.AddAction(10, ReviewText(review.TargetOption is null ? "TransferApply" : "TransferApplyAndSwitch"),
            () => Apply(switchWithoutCopy: false), Dim.Fill(), review.TargetOption is not null || review.Candidates.Count > 0);
        if (review.TargetOption is not null)
            this.AddAction(11, ReviewText("TransferSwitchWithoutCopy"), () => Apply(switchWithoutCopy: true), Dim.Fill());
        this.AddAction(review.TargetOption is null ? 11 : 12, ReviewText("TransferCancel"), () =>
        {
            ClearPreview();
            application?.RequestStop(this);
        }, Dim.Fill());
        form.InputChanged += InputChanged;
        ShowCandidate();
    }

    internal DefinitionTransferResult? TransferResult { get; private set; }
    private string ReviewText(string key) => PresentationStrings.Get(key: key, locale: _form.Locale);

    internal void MoveCandidate()
    {
        if (_review.Candidates.Count == 0) return;
        _index = (_index + 1) % _review.Candidates.Count;
        ShowCandidate();
    }

    internal void ToggleCandidate()
    {
        if (_review.Candidates.Count == 0) return;
        int id = _review.Candidates[_index].Id;
        if (!_selected.Add(id)) _selected.Remove(id);
        ShowCandidate();
    }

    internal void Apply(bool switchWithoutCopy)
    {
        TransferResult = _form.ApplyTransfer(_review, switchWithoutCopy ? [] : _selected);
        ClearPreview();
        if (TransferResult.Succeeded) _application?.RequestStop(this);
        else Detail.Text = ReviewText("TransferStale");
    }

    private void ShowCandidate()
    {
        Toggle.Enabled = _review.Candidates.Count > 0;
        if (_review.Candidates.Count == 0) { Detail.Text = ReviewText("TransferUnavailable"); return; }
        var candidate = _review.Candidates[_index];
        string preview = candidate.RequiresMasking ? ReviewText("TransferMasked")
            : _form.ReadTransferPreview(_review, candidate.Id)?.ToString() ?? ReviewText("TransferUnavailable");
        Detail.Text = new string(($"{_index + 1}/{_review.Candidates.Count} "
            + $"{candidate.SourceTitle} -> {candidate.TargetTitle}\n{preview}\n"
            + (candidate.DestinationProvided ? ReviewText("TransferOverwrite") + "\n" : string.Empty)
            + TerminalStrings.Get(key: _selected.Contains(candidate.Id) ? "Selected" : "NotSelected", locale: _form.Locale))
            .Select(character => char.IsControl(character) && character != '\n' ? ' ' : character).ToArray());
    }

    private void ClearPreview() => Detail.Text = string.Empty;
    internal void Retire()
    {
        ClearPreview();
        _application?.RequestStop(this);
    }
    private void InputChanged(object? sender, EventArgs args)
    {
        Retire();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _form.InputChanged -= InputChanged; ClearPreview(); _selected.Clear(); }
        base.Dispose(disposing);
    }
}
