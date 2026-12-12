namespace Configurator.Presentation;

using CommunityToolkit.Mvvm.Messaging;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Core.Dotenv;

public abstract class EnvSchemaWorkspaceOutcome
{
    internal EnvSchemaWorkspaceOutcome() { }
}

public sealed class EnvSchemaWorkspaceOpened : EnvSchemaWorkspaceOutcome
{
    internal EnvSchemaWorkspaceOpened(LocalEnvWorkspace workspace) => Workspace = workspace;
    public LocalEnvWorkspace Workspace { get; }
}

public sealed class EnvSchemaWorkspaceRefused : EnvSchemaWorkspaceOutcome
{
    internal EnvSchemaWorkspaceRefused(IReadOnlyList<string> codes) => DiagnosticCodes = codes;
    public IReadOnlyList<string> DiagnosticCodes { get; }
}

/// <summary>One local selection slot. Starting another open retires the previous selection, even on refusal.</summary>
public sealed class EnvSchemaWorkspaceAdmission : IDisposable
{
    private readonly object _gate = new();
    private LocalEnvWorkspace? _current;
    private long _selection;
    private bool _disposed;

    public EnvSchemaWorkspaceOutcome Open(ReadOnlyMemory<byte> source, EnvironmentDestinationDialect dialect,
        DefinitionSessionPrivacy privacy, IReadOnlySet<string> supportedCapabilities, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(supportedCapabilities);
        LocalEnvWorkspace? prior;
        long mark;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            prior = _current;
            _current = null;
            mark = checked(++_selection);
        }
        prior?.Dispose();
        if (privacy is not (DefinitionSessionPrivacy.NativeComplete or DefinitionSessionPrivacy.BrowserNoSecrets))
            return new EnvSchemaWorkspaceRefused(["local-opening-privacy"]);
        var result = EnvSchemaLocalPreparation.Admit(source, dialect, cancellationToken);
        if (result.Definition is not { } definition) return new EnvSchemaWorkspaceRefused(result.DiagnosticCodes);
        if (definition.RequiredCapabilities.Any(c => !supportedCapabilities.Contains(c)))
            return new EnvSchemaWorkspaceRefused(["consumer-capability-unsupported"]);
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_disposed || mark != _selection) return new EnvSchemaWorkspaceRefused(["local-selection-retired"]);
            _current = new LocalEnvWorkspace(new DefinitionFormModel(definition, privacy, supportedCapabilities), result.Origin);
            return new EnvSchemaWorkspaceOpened(_current);
        }
    }

    public void Dispose()
    {
        LocalEnvWorkspace? prior;
        lock (_gate) { _disposed = true; prior = _current; _current = null; }
        prior?.Dispose();
    }
}

public sealed class LocalPreparationReceipt
{
    internal LocalPreparationReceipt(DefinitionPreparationResult result, EnvSchemaLocalOrigin origin)
    {
        Origin = origin;
        Succeeded = result.Succeeded;
        IsDraft = result.IsDraft;
        DraftRequested = result.IsDraftMode;
        DiagnosticCodes = Array.AsReadOnly(result.Diagnostics.Select(d => d.Code).Distinct().ToArray());
        ArtifactIds = Array.AsReadOnly(result.Artifacts.Select(a => a.ArtifactId).ToArray());
    }
    public EnvSchemaLocalOrigin Origin { get; }
    public bool Succeeded { get; }
    public bool IsDraft { get; }
    public bool DraftRequested { get; }
    public IReadOnlyList<string> DiagnosticCodes { get; }
    public IReadOnlyList<string> ArtifactIds { get; }
}

/// <summary>Owns local editing and one current, restricted preparation. No arbitrary staged result can be adopted.</summary>
public sealed class LocalEnvWorkspace : IDisposable
{
    private readonly PresentationSession _session = new(new StrongReferenceMessenger());
    private OperationGeneration _generation;
    private OperationCancellation? _authority;
    private DefinitionPreparationResult? _prepared;
    private OperationCancellation? _delivering;
    private DefinitionPreparationResult? _inFlight;
    private LocalPreparationReceipt? _receipt;
    private long _revision;
    private DefinitionSessionPrivacy _privacy;
    private bool _disposed;

    internal LocalEnvWorkspace(DefinitionFormModel form, EnvSchemaLocalOrigin origin)
    {
        WorkspaceId.TryCreate(Guid.NewGuid().ToString("N"), out var id);
        WorkspaceId = id;
        Form = form;
        Origin = origin;
        Form.InputChanged += InputChanged;
    }
    public DefinitionFormModel Form { get; }
    public EnvSchemaLocalOrigin Origin { get; }
    public WorkspaceId WorkspaceId { get; }
    public Guid SessionId => _session.SessionId;

    public async ValueTask<LocalPreparationReceipt?> PrepareAsync(IReadOnlyList<string> artifactIds, bool draft,
        Func<CancellationToken, ValueTask>? cooperativeYield = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(artifactIds);
        AnswerSnapshot answers;
        OperationGeneration generation;
        CancellationToken token;
        string[] ids;
        using (Form.BeginMutation())
        {
            Retire();
            if (!CanPrepare(draft, cancellationToken) || !_session.TryAllocate(out generation)) return null;
            ids = artifactIds.Take(Form.Definition.Artifacts.Count + 1).ToArray();
            answers = Form.Snapshot();
            _revision = answers.InputRevision;
            _privacy = Form.SessionPrivacy;
            _generation = generation;
            _authority = new(cancellationToken);
            token = _authority.Token;
        }
        DefinitionPreparationResult? staged = null;
        try
        {
            staged = await DefinitionPreparationSession.PrepareAsync(Form.Definition, ids, answers, draft, cooperativeYield, token)
                .ConfigureAwait(continueOnCapturedContext: true);
            // A host can cooperatively yield even for small inputs. Publication follows, never precedes, that yield.
            if (cooperativeYield is not null) await cooperativeYield(token).ConfigureAwait(continueOnCapturedContext: true);
            using (Form.BeginMutation())
            {
                if (!Current(generation)) return null;
                _receipt = new(staged, Origin);
                _prepared = staged;
                staged = null;
                return _receipt;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        finally { staged?.Dispose(); }
    }

    public async ValueTask<bool> ExportAsync(LocalPreparationReceipt receipt,
        Func<IReadOnlyList<DefinitionArtifact>, CancellationToken, ValueTask> deliver,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentNullException.ThrowIfNull(deliver);
        OperationGeneration generation;
        DefinitionPreparationResult? owned = null;
        OperationCancellation? linked = null;
        try
        {
            ValueTask delivery;
            using (Form.BeginMutation())
            {
                generation = _generation;
                if (!CanExport(receipt, generation, cancellationToken) || _prepared is null) return false;
                owned = _prepared;
                _prepared = null;
                _receipt = null;
                linked = new(caller: cancellationToken, authority: _authority!.Token);
                _delivering = linked;
                _inFlight = owned;
                delivery = deliver(owned.Artifacts, linked.Token);
            }
            await delivery.ConfigureAwait(continueOnCapturedContext: true);
            using (Form.BeginMutation()) return Current(generation) && !linked.IsCancellationRequested;
        }
        catch (OperationCanceledException) when (linked?.IsCancellationRequested == true) { return false; }
        finally
        {
            using (Form.BeginMutation())
            {
                if (ReferenceEquals(objA: linked, objB: _delivering))
                {
                    _delivering = null;
                    _inFlight = null;
                    linked?.Complete();
                }
                owned?.Dispose();
            }
        }
    }

    private bool CanPrepare(bool draft, CancellationToken cancellationToken) =>
        !_disposed && !Form.IsRetired && !cancellationToken.IsCancellationRequested && !Form.HasInputErrors &&
        (draft || Form.SessionPrivacy != DefinitionSessionPrivacy.BrowserNoSecrets);

    private bool CanExport(LocalPreparationReceipt receipt, OperationGeneration generation, CancellationToken cancellationToken) =>
        !cancellationToken.IsCancellationRequested && Current(generation) && receipt.Succeeded &&
        ReferenceEquals(objA: receipt, objB: _receipt);

    private bool Current(OperationGeneration generation) => !_disposed && !Form.IsRetired &&
        generation == _generation && _authority is { IsCancellationRequested: false } &&
        _privacy == Form.SessionPrivacy && _revision == Form.InputRevision;

    private void InputChanged(object? sender, EventArgs args)
    {
        using (Form.BeginMutation()) { if (_revision != Form.InputRevision) Retire(); }
    }
    private void Retire()
    {
        _receipt = null;
        _prepared?.Dispose();
        _prepared = null;
        // Mark the exact token held by the final sink before returning from revocation.
        // A linked token alone can lag its parent's asynchronous cancellation callbacks.
        _delivering?.Dispose();
        _delivering = null;
        _inFlight?.Dispose();
        _inFlight = null;
        _authority?.Dispose();
        _authority = null;
    }
    public void Dispose()
    {
        using (Form.BeginMutation())
        {
            if (_disposed) return;
            _disposed = true;
            Form.InputChanged -= InputChanged;
            Retire();
            _session.Dispose();
            Form.Dispose();
        }
    }

    /// <summary>Completion releases the link normally. Revocation cancels now and releases it after callbacks settle.</summary>
    private sealed class OperationCancellation(CancellationToken caller, CancellationToken authority = default) : IDisposable
    {
        private readonly CancellationTokenSource _source = authority.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(token1: authority, token2: caller)
            : CancellationTokenSource.CreateLinkedTokenSource(caller);

        internal CancellationToken Token => _source.Token;
        internal bool IsCancellationRequested => _source.IsCancellationRequested;
        internal void Complete() => _source.Dispose();

        public void Dispose()
        {
            Task cancellation = _source.CancelAsync();
            if (cancellation.IsCompletedSuccessfully) _source.Dispose();
            else _ = DisposeAfterCancellationAsync(cancellation);
        }

        private async Task DisposeAfterCancellationAsync(Task cancellation)
        {
            try { await cancellation.ConfigureAwait(continueOnCapturedContext: false); }
            finally { _source.Dispose(); }
        }
    }
}
