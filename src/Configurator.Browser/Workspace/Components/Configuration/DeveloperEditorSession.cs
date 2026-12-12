namespace Configurator.Browser.Components.Configuration;

using Configurator.Presentation;
using Microsoft.JSInterop;

/// <summary>Owns document authority across form replacement, consent changes, and editor retirement.</summary>
internal sealed class DeveloperEditorSession : IAsyncDisposable
{
    internal DeveloperEditorSession(ConfigurationDeveloper view)
    {
        View = view;
        Interop = new(this);
        Operations = new(this);
    }

    private DefinitionFormModel? _observedForm;
    private string _observedWorkspaceLifetime = string.Empty;
    private DefinitionSessionPrivacy _privacy;
    private CancellationTokenSource _lifetime = new();

    internal ConfigurationDeveloper View { get; }
    internal DeveloperEditorBridge Interop { get; }
    internal DeveloperDocumentOperations Operations { get; }
    internal DefinitionFormModel Form => View.Form;
    internal DefinitionDocumentSession? Session { get; private set; }
    internal DefinitionDocumentRepresentation Representation { get; set; }
    internal DefinitionDocumentApplyMode Mode { get; set; }
    internal string? ArtifactId { get; set; }
    internal CancellationToken Token => _lifetime.Token;
    internal Task Retirement { get; private set; } = Task.CompletedTask;
    internal TaskCompletionSource<bool>? Resolution { get; set; }
    internal IReadOnlyList<DefinitionDocumentDiagnostic> Diagnostics { get; set; } = [];
    internal bool DiagnosticsTruncated { get; set; }
    internal bool ModelReady { get; set; }
    internal bool Retired { get; private set; }
    internal bool MountFailed { get; set; }
    internal bool Disposed { get; private set; }
    internal bool HistoryLimited { get; set; }
    internal bool FocusRetired { get; set; }
    internal long Generation { get; set; }
    internal long Version { get; set; }
    internal int CoveragePage { get; set; }
    internal string Status { get; private set; } = "Ready";
    internal string StatusCode { get; private set; } = "developer-ready";
    internal bool IsDirty { get; private set; }
    internal bool Permitted => Form.SessionPrivacy != DefinitionSessionPrivacy.BrowserNoSecrets;
    internal string RepresentationName => Representation == DefinitionDocumentRepresentation.Canonical ? "canonical" : "environment";

    internal void ObserveForm()
    {
        if (!ReferenceEquals(objA: _observedForm, objB: Form) || _observedWorkspaceLifetime != View.WorkspaceLifetime)
        {
            Unsubscribe();
            Retirement = RetireAsync();
            _observedForm = Form;
            _observedWorkspaceLifetime = View.WorkspaceLifetime;
            _privacy = Form.SessionPrivacy;
            ArtifactId = View.EnvironmentArtifactId;
            Representation = DefinitionDocumentRepresentation.Canonical;
            Mode = DefinitionDocumentApplyMode.Merge;
            Interop.Locale = Form.Locale;
            Retired = false;
            MountFailed = false;
            Form.InputChanged += InputChanged;
            Form.ViewChanged += ViewChanged;
            OpenMetadata();
            SetStatus(status: Permitted ? "Ready" : "ConsentPending",
                code: Permitted ? "developer-ready" : "developer-consent-required");
        }
        // A changed artifact is adopted only by an explicit representation transition.
        if (Representation == DefinitionDocumentRepresentation.Canonical) ArtifactId = View.EnvironmentArtifactId;
    }

    internal void OpenMetadata()
    {
        Session = Form.OpenDocument(Representation, Representation == DefinitionDocumentRepresentation.Environment ? ArtifactId : null);
        CoveragePage = 0;
    }

    internal bool LeaseCurrent(long generation, DefinitionDocumentSession session, CancellationToken token) =>
        !Disposed && !Retired && !token.IsCancellationRequested && generation == Generation
        && ReferenceEquals(objA: _observedForm, objB: Form) && ReferenceEquals(objA: Session, objB: session) && Permitted
        && _observedWorkspaceLifetime == View.WorkspaceLifetime
        && Form.InputRevision == session.InputRevision;
    internal bool ModelCurrent(long generation, DefinitionDocumentSession session, long version, CancellationToken token) =>
        ModelReady && version == Version && LeaseCurrent(generation, session, token);

    internal bool CanReopen(long generation, long inputRevision) =>
        !Disposed && generation == Generation && ReferenceEquals(objA: Form, objB: _observedForm)
        && Permitted && Form.InputRevision == inputRevision;

    internal async Task OnEditorChangedAsync(long generation, long version, bool dirty, bool historyLimited)
    {
        if (Disposed || Session is not { } session || !ModelReady || version < Version) return;
        CancellationToken token = Token;
        if (!LeaseCurrent(generation, session, token)) return;
        if (version == Version)
        {
            // markApplied and a rejected history-limited edit report metadata
            // without changing text. Neither may retire newly reopened authority.
            HistoryLimited |= historyLimited;
            await View.RefreshAsync().ConfigureAwait(continueOnCapturedContext: true);
            return;
        }
        session.InvalidateText();
        Operations.CancelOperation();
        Version = version;
        HistoryLimited |= historyLimited;
        Diagnostics = [];
        DiagnosticsTruncated = false;
        SetStatus(status: "Changed", code: "developer-changed");
        await SetDirtyAsync(dirty).ConfigureAwait(continueOnCapturedContext: true);
        if (!ModelCurrent(generation, session, version, token)) return;
        await View.RefreshAsync().ConfigureAwait(continueOnCapturedContext: true);
    }

    internal void OpenSelectedRepresentation()
    {
        ArtifactId = View.EnvironmentArtifactId;
        if (Representation == DefinitionDocumentRepresentation.Environment && ArtifactId is null)
            Representation = DefinitionDocumentRepresentation.Canonical;
        Retired = false;
        MountFailed = false;
        HistoryLimited = false;
        SetStatus(status: "Ready", code: "developer-ready");
        OpenMetadata();
    }

    private void InputChanged(object? sender, EventArgs args)
    {
        if (Disposed || !ReferenceEquals(objA: sender, objB: _observedForm) || !ReferenceEquals(objA: _observedForm, objB: Form)) return;
        if (Operations.IsApplying(Form.InputRevision)) return;
        bool consentEnabled = _privacy == DefinitionSessionPrivacy.BrowserNoSecrets && Permitted;
        _privacy = Form.SessionPrivacy;
        Retirement = RetireAsync();
        OpenMetadata();
        if (consentEnabled) Retired = false;
        SetStatus(status: Permitted ? "Retired" : "ConsentPending", code: Permitted ? "developer-retired" : "developer-consent-required");
        _ = View.RefreshAsync();
    }

    private void ViewChanged(object? sender, EventArgs args)
    {
        if (Disposed || !ReferenceEquals(objA: sender, objB: _observedForm)) return;
        _ = View.RefreshAsync();
    }

    internal async Task SetDirtyAsync(bool value)
    {
        if (IsDirty == value) return;
        IsDirty = value;
        await View.DirtyChanged.InvokeAsync(value).ConfigureAwait(continueOnCapturedContext: true);
    }

    internal void SetStatus(string status, string code) { Status = status; StatusCode = code; }

    private void RenewEditorLifetime()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        _lifetime = new();
    }

    /// <summary>Immediately invalidates managed authority, then destroys JS before releasing its callback.</summary>
    internal Task RetireAsync()
    {
        if (Disposed && _observedForm is null) return Retirement;
        long generation = ++Generation;
        FocusRetired = false;
        Interop.ClearSource();
        Retired = true;
        ModelReady = false;
        RenewEditorLifetime();
        if (Disposed) Operations.Dispose();
        else Operations.CancelOperation();
        Session?.Dispose();
        Session = null;
        Diagnostics = [];
        DiagnosticsTruncated = false;
        HistoryLimited = false;
        Resolution?.TrySetResult(result: false);
        Resolution = null;
        DotNetObjectReference<ConfigurationDeveloper>? callback = Interop.DetachCallback();
        bool wasDirty = IsDirty;
        IsDirty = false;
        SetStatus(status: "Retired", code: "developer-retired");
        return Retirement = FinishRetirementAsync(Retirement, Interop.Bridge, callback, generation, wasDirty);
    }

    private async Task FinishRetirementAsync(Task previous, IJSObjectReference? bridge,
        DotNetObjectReference<ConfigurationDeveloper>? callback, long generation, bool wasDirty)
    {
        try
        {
            // WASM's in-process invocation closes the DOM/model boundary synchronously.
            if (bridge is not null) ((IJSInProcessObjectReference)bridge).InvokeVoid("retire", generation);
        }
        catch (JSException) { if (!Disposed) SetStatus(status: "Unavailable", code: "developer-retire-failed"); }
        finally { callback?.Dispose(); }
        await previous.ConfigureAwait(continueOnCapturedContext: true);
        if (Disposed || generation != Generation) return;
        if (wasDirty) await View.DirtyChanged.InvokeAsync(arg: false).ConfigureAwait(continueOnCapturedContext: true);
        if (Disposed || generation != Generation) return;
        await View.RefreshAsync().ConfigureAwait(continueOnCapturedContext: true);
    }

    private void Unsubscribe()
    {
        if (_observedForm is null) return;
        _observedForm.InputChanged -= InputChanged;
        _observedForm.ViewChanged -= ViewChanged;
    }

    public async ValueTask DisposeAsync()
    {
        if (Disposed) return;
        Disposed = true;
        Unsubscribe();
        await RetireAsync().ConfigureAwait(continueOnCapturedContext: true);
        _lifetime.Dispose();
        await Interop.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
        _observedForm = null;
        GC.SuppressFinalize(this);
    }
}
