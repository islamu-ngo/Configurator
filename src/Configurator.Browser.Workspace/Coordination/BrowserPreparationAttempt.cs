namespace Configurator.Browser.Coordination;

using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Presentation;

/// <summary>Retains the staged workspaces until the editor adopts the complete bundle.</summary>
internal sealed class BrowserPreparationAttempt(DefinitionFormModel form, bool draft, long generation, CancellationToken mount)
    : IDisposable
{
    private readonly CancellationTokenSource _cancellation = CancellationTokenSource.CreateLinkedTokenSource(mount);
    private readonly DefinitionSessionPrivacy _privacy = form.SessionPrivacy;
    private readonly long _revision = form.InputRevision;
    private readonly List<(DefinitionPreparationMetadata Metadata, PresentationWorkspace Workspace)> _staged = [];

    internal bool IsCurrent(DefinitionFormModel? current, long currentGeneration) =>
        !_cancellation.IsCancellationRequested && generation == currentGeneration && ReferenceEquals(objA: current, objB: form)
        && form.InputRevision == _revision && form.SessionPrivacy == _privacy;

    internal void Retire() => _cancellation.Cancel();

    internal async Task<DefinitionPreparationResult> PrepareAsync(AnswerSnapshot answers, Func<CancellationToken, ValueTask> yield) =>
        draft
            ? await DefinitionPreparationSession.PrepareActiveDraftAsync(form.Definition, answers, yield, _cancellation.Token)
                .ConfigureAwait(continueOnCapturedContext: true)
            : await DefinitionPreparationSession.PrepareActiveAsync(form.Definition, answers, yield, _cancellation.Token)
                .ConfigureAwait(continueOnCapturedContext: true);

    internal async Task<bool> StageAsync(PresentationSession session, DefinitionPreparationResult prepared, List<string> diagnostics)
    {
        foreach (DefinitionArtifact artifact in prepared.Artifacts)
        {
            _cancellation.Token.ThrowIfCancellationRequested();
            using DefinitionPreparedAdoption operation = DefinitionPresentationOperation.Adopt(
                artifact, draft ? prepared.Completions : null);
            WorkspaceId.TryCreate(Guid.NewGuid().ToString("N"), out var workspaceId);
            var workspace = session.CreateWorkspace(workspaceId, operation);
            bool retained = false;
            try
            {
                workspace.Activate();
                await workspace.ExecuteAsync(Guid.NewGuid()).ConfigureAwait(continueOnCapturedContext: true);
                _cancellation.Token.ThrowIfCancellationRequested();
                if (workspace.Result is not DefinitionPreparationMetadata { Succeeded: true } metadata)
                {
                    if (workspace.Result is DefinitionPreparationMetadata failure) diagnostics.AddRange(failure.DiagnosticCodes);
                    return false;
                }
                _staged.Add((metadata, workspace));
                retained = true;
            }
            finally { if (!retained) workspace.Dispose(); }
        }
        return true;
    }

    internal void Adopt(Action<DefinitionPreparationMetadata, PresentationWorkspace> receive)
    {
        _cancellation.Token.ThrowIfCancellationRequested();
        foreach (var item in _staged) receive(item.Metadata, item.Workspace);
        _staged.Clear();
    }

    public void Dispose()
    {
        foreach (var item in _staged) item.Workspace.Dispose();
        _staged.Clear();
        _cancellation.Dispose();
    }
}
