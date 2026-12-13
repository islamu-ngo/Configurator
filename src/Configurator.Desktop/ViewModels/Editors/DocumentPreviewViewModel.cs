namespace Configurator.Desktop.ViewModels.Editors;

using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Configurator.Core.Definitions;
using Configurator.Desktop.Resources;
using Configurator.Presentation;

/// <summary>Projected change line item shown prior to confirming document application.</summary>
internal sealed record DocumentChangePreviewItem(
    DefinitionPath Path,
    string PathText,
    DefinitionDocumentChangeKind Kind,
    string KindText);

/// <summary>Owns the disposable parse candidate and checks its workspace generation before application.</summary>
internal abstract partial class DocumentPreviewViewModel : ObservableObject
{
    private DefinitionDocumentParseResult? _activeParse;
    private long _previewGeneration;
    private long _previewInputRevision;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyPreviewCommand))]
    private bool _hasPreview;
    [ObservableProperty]
    private bool _isStale;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrorCode))]
    private string _lastErrorCode = string.Empty;
    [ObservableProperty]
    private IReadOnlyList<DocumentChangePreviewItem> _pendingChanges = [];
    [ObservableProperty]
    private int _setCount;
    [ObservableProperty]
    private int _resetCount;
    [ObservableProperty]
    private int _omitCount;
    [ObservableProperty]
    private IReadOnlyList<DefinitionDocumentDiagnostic> _diagnostics = [];

    public bool HasErrorCode => LastErrorCode.Length > 0 && !string.Equals(a: LastErrorCode, b: "document-applied", StringComparison.Ordinal);
    public bool HasDiagnostics => Diagnostics.Count > 0;
    public bool HasPendingChanges => PendingChanges.Count > 0;
    public string ChangesCountSummary => Strings.Format("DocumentChangesCounts", SetCount, ResetCount, OmitCount);
    public abstract DesktopStrings Strings { get; }
    public abstract IRelayCommand ApplyPreviewCommand { get; }
    protected bool HasCandidate => _activeParse?.Candidate is not null;

    protected bool Preview(DefinitionDocumentSession session, DefinitionFormModel form,
        long generation, string documentText, DefinitionDocumentApplyMode applyMode)
    {
        _previewGeneration = generation;
        _previewInputRevision = form.InputRevision;

        DefinitionDocumentParseResult parsed = Parse(session, documentText, applyMode);
        Diagnostics = parsed.Diagnostics;
        OnPropertyChanged(nameof(HasDiagnostics));

        if (!parsed.Succeeded || parsed.Candidate is null)
        {
            LastErrorCode = parsed.Diagnostics.Count > 0 ? parsed.Diagnostics[0].Code : "document-parse-failed";
            parsed.Dispose();
            return false;
        }

        _activeParse = parsed;
        DocumentChangePreviewItem[] items = parsed.Candidate.Changes
            .Select(change => new DocumentChangePreviewItem(
                change.Path,
                change.Path.Segments.Count == 0 ? "/" : "/" + string.Join("/", change.Path.Segments),
                change.Kind,
                change.Kind.ToString()))
            .ToArray();
        PendingChanges = Array.AsReadOnly(items);
        SetCount = items.Count(item => item.Kind == DefinitionDocumentChangeKind.Set);
        ResetCount = items.Count(item => item.Kind == DefinitionDocumentChangeKind.Reset);
        OmitCount = items.Count(item => item.Kind == DefinitionDocumentChangeKind.Omit);
        HasPreview = true;
        LastErrorCode = string.Empty;
        OnPropertyChanged(nameof(HasPendingChanges));
        OnPropertyChanged(nameof(ChangesCountSummary));
        ApplyPreviewCommand.NotifyCanExecuteChanged();
        return true;
    }

    private static DefinitionDocumentParseResult Parse(DefinitionDocumentSession session,
        string documentText, DefinitionDocumentApplyMode applyMode)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(documentText);
        try
        {
            return session.Parse(utf8, applyMode);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(utf8);
        }
    }

    protected DefinitionDocumentApplyResult? Apply(DefinitionDocumentSession? session,
        DefinitionFormModel? form, long generation)
    {
        if (form is null || session is null || _activeParse?.Candidate is not { } candidate)
        {
            LastErrorCode = "document-stale";
            IsStale = true;
            ClearPreview();
            return null;
        }

        if (IsStale || _previewGeneration != generation || form.InputRevision != _previewInputRevision)
        {
            IsStale = true;
            LastErrorCode = "document-stale";
            ClearPreview();
            return null;
        }

        DefinitionDocumentApplyResult result = session.Apply(candidate);
        ClearPreview();
        return result;
    }

    protected void CheckGeneration(long generation)
    {
        if (_activeParse is not null && _previewGeneration != generation)
            IsStale = true;
    }

    protected void CheckRevision(DefinitionFormModel form)
    {
        if (_activeParse is not null && form.InputRevision != _previewInputRevision)
            IsStale = true;
    }

    protected void ClearPreview()
    {
        _activeParse?.Dispose();
        _activeParse = null;
        PendingChanges = [];
        SetCount = 0;
        ResetCount = 0;
        OmitCount = 0;
        HasPreview = false;
        OnPropertyChanged(nameof(HasPendingChanges));
        OnPropertyChanged(nameof(ChangesCountSummary));
        ApplyPreviewCommand.NotifyCanExecuteChanged();
    }
}
