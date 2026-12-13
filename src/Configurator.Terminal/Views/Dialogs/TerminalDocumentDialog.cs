namespace Configurator.Terminal.Views.Dialogs;

using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using Configurator.Presentation;
using Configurator.Terminal.Resources;
using Configurator.Terminal.Views.Controls;
using global::Terminal.Gui.App;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

/// <summary>
/// Revision-bound public-scope document dialog enforcing the 256 KiB interactive limit,
/// pre-apply diff preview, stale-revision rejection and explicit buffer zeroization.
/// </summary>
internal sealed class TerminalDocumentDialog : Dialog
{
    internal const int MaximumDocumentUtf8Bytes = 256 * 1024;
    private readonly DefinitionFormModel _form;
    private readonly DefinitionDocumentSession _session;
    private ListView DocumentPreview { get; }
    private TextField LineEditor { get; }
    private Label DiffLabel { get; }
    private Label StatusLabel { get; }
    private string[] _lines = [];
    private int _selectedLine;
    private byte[] _workingBytes = [];
    private DefinitionDocumentParseResult? _lastParse;
    private DefinitionDocumentCandidate? _candidate;

    internal TerminalDocumentDialog(DefinitionFormModel form,
        DefinitionDocumentRepresentation representation = DefinitionDocumentRepresentation.Canonical,
        string? artifactId = null, IApplication? application = null)
    {
        _form = form;
        _session = form.OpenDocument(representation, artifactId);
        Title = TerminalStrings.Get(key: "DocumentTitle", locale: form.Locale);
        X = Pos.Center();
        Y = Pos.Center();
        Width = 72;
        Height = 18;

        DiffLabel = this.AddChild(new Label { X = 0, Y = 0, Width = Dim.Fill(), Height = 2 });
        DocumentPreview = this.AddChild(new ListView
        {
            X = 0,
            Y = 2,
            Width = Dim.Fill(),
            Height = Dim.Fill(5),
            CanFocus = true
        });
        LineEditor = this.AddChild(new TextField
        {
            X = 0,
            Y = Pos.Bottom(DocumentPreview),
            Width = Dim.Fill(),
            Height = 1
        });
        StatusLabel = this.AddChild(new Label { X = 0, Y = Pos.Bottom(LineEditor), Width = Dim.Fill(), Height = 1 });

        LoadInitialSource();
        BindActions(application);
    }

    private void BindActions(IApplication? application)
    {
        DocumentPreview.ValueChanged += (_, _) =>
        {
            if (DocumentPreview.SelectedItem is { } selected && selected >= 0 && selected < _lines.Length)
            {
                _selectedLine = selected;
                LineEditor.Text = _lines[_selectedLine];
            }
        };
        LineEditor.ValueChanged += (_, _) =>
        {
            if (_selectedLine >= 0 && _selectedLine < _lines.Length)
                _lines[_selectedLine] = LineEditor.Text;
            _session.InvalidateText();
            DisposeCandidate();
            DocumentPreview.SetSource(new ObservableCollection<string>(_lines));
        };

        this.AddDialogAction(TerminalStrings.Get(key: "DialogPreview", locale: _form.Locale), () =>
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(string.Join('\n', _lines));
            try { TryPreparePreview(utf8); }
            finally { CryptographicOperations.ZeroMemory(utf8); }
        });
        this.AddDialogAction(TerminalStrings.Get(key: "DialogApply", locale: _form.Locale), () =>
        {
            DefinitionDocumentApplyResult result = ApplyPrepared();
            if (result.Succeeded) application?.RequestStop(this);
        }, isDefault: true);
        this.AddDialogAction(TerminalStrings.Get(key: "DialogCancel", locale: _form.Locale), () =>
        {
            ClearSensitiveBuffers();
            application?.RequestStop(this);
        });
    }

    internal IReadOnlyList<DefinitionDocumentChange> PreviewChanges => _candidate?.Changes ?? [];
    internal int BufferByteLength => _workingBytes.Length;

    internal DefinitionDocumentParseResult TryPreparePreview(ReadOnlyMemory<byte> utf8,
        DefinitionDocumentApplyMode mode = DefinitionDocumentApplyMode.Merge)
    {
        DisposeCandidate();
        ZeroWorkingBytes();
        if (utf8.Length > MaximumDocumentUtf8Bytes)
        {
            StatusLabel.Text = TerminalStrings.Get(key: "DocumentTooLarge", locale: _form.Locale);
            return DefinitionDocumentParseResult.Reject("document-limit");
        }

        _workingBytes = utf8.ToArray();
        _lastParse = _session.Parse(_workingBytes, mode);
        _candidate = _lastParse.Candidate;
        if (_lastParse.Succeeded && _candidate is not null)
        {
            string count = string.Format(TerminalStrings.Culture(_form.Locale),
                TerminalStrings.Get(key: "DiffSummaryFormat", locale: _form.Locale), _candidate.Changes.Count);
            string paths = string.Join(", ", _candidate.Changes.Take(5)
                .Select(change => $"{change.Kind}:{change.Path.ToPointer()}"));
            DiffLabel.Text = TerminalDisplayText.SingleLine(paths.Length > 0 ? $"{count} ({paths})" : count);
            StatusLabel.Text = TerminalStrings.Get(key: "DocumentPreviewReady", locale: _form.Locale);
        }
        else
        {
            string codes = string.Join(", ", _lastParse.Diagnostics.Select(d => d.Code));
            DiffLabel.Text = string.Empty;
            StatusLabel.Text = TerminalDisplayText.SingleLine(codes);
        }
        return _lastParse;
    }

    internal DefinitionDocumentApplyResult ApplyPrepared(DefinitionDocumentApplyMode mode = DefinitionDocumentApplyMode.Merge)
    {
        if (_candidate is null)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(string.Join('\n', _lines));
            try
            {
                DefinitionDocumentParseResult preview = TryPreparePreview(utf8, mode);
                if (!preview.Succeeded || _candidate is null)
                {
                    string code = preview.Diagnostics.Count > 0 ? preview.Diagnostics[0].Code : "document-invalid";
                    return new(Succeeded: false, code, _form.InputRevision);
                }
            }
            finally { CryptographicOperations.ZeroMemory(utf8); }
        }

        DefinitionDocumentApplyResult result = _session.Apply(_candidate);
        if (result.Succeeded)
        {
            ClearSensitiveBuffers();
            StatusLabel.Text = TerminalStrings.Get(key: "DialogApply", locale: _form.Locale);
            return result;
        }
        StatusLabel.Text = result.Code == "document-stale"
            ? TerminalStrings.Get(key: "DocumentStale", locale: _form.Locale)
            : TerminalDisplayText.SingleLine(result.Code);
        return result;
    }

    internal string ExportAllVisibleText() =>
        string.Join("\n", [Title, DiffLabel.Text, LineEditor.Text, StatusLabel.Text]);

    private void LoadInitialSource()
    {
        if (_form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets)
        {
            StatusLabel.Text = TerminalStrings.Get(key: "DocumentStale", locale: _form.Locale);
            return;
        }
        byte[] source = _session.ReadSource();
        try
        {
            if (source.Length > MaximumDocumentUtf8Bytes)
            {
                StatusLabel.Text = TerminalStrings.Get(key: "DocumentTooLarge", locale: _form.Locale);
                return;
            }
            _workingBytes = source;
            source = [];
            string initial = Encoding.UTF8.GetString(_workingBytes).Replace(oldValue: "\r\n", newValue: "\n", StringComparison.Ordinal);
            _lines = initial.Split('\n');
            _selectedLine = 0;
            DocumentPreview.SetSource(new ObservableCollection<string>(_lines.Select(TerminalDisplayText.SingleLine).ToArray()));
            if (_lines.Length > 0)
            {
                DocumentPreview.SelectedItem = 0;
                LineEditor.Text = _lines[0];
            }
        }
        finally
        {
            if (source.Length > 0) CryptographicOperations.ZeroMemory(source);
        }
    }

    private void ClearSensitiveBuffers()
    {
        ZeroWorkingBytes();
        DisposeCandidate();
        Array.Clear(_lines);
        _lines = [];
        LineEditor.Text = string.Empty;
        LineEditor.ClearHistoryChanges();
        DocumentPreview.SetSource(new ObservableCollection<string>());
        DiffLabel.Text = string.Empty;
    }

    private void DisposeCandidate()
    {
        _candidate = null;
        _lastParse?.Dispose();
        _lastParse = null;
    }

    private void ZeroWorkingBytes()
    {
        if (_workingBytes.Length == 0) return;
        CryptographicOperations.ZeroMemory(_workingBytes);
        _workingBytes = [];
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ClearSensitiveBuffers();
            _session.Dispose();
        }
        base.Dispose(disposing);
    }

}
