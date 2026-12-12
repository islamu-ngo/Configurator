namespace Configurator.Browser.Components.Configuration;

using Configurator.Presentation;
using Microsoft.JSInterop;

/// <summary>Freezes one document version for a single apply and reconciles the editor after the commit.</summary>
internal sealed class DeveloperDocumentCommit(DeveloperEditorSession editor, DefinitionDocumentSession session,
    long generation, long version, IJSObjectReference bridge, IJSObjectReference rendering, CancellationToken token)
{
    private bool Current => !editor.Disposed && generation == editor.Generation && version == editor.Version
        && !token.IsCancellationRequested;

    private bool OwnsPreview(DefinitionDocumentParseResult preview) =>
        editor.ModelCurrent(generation, session, version, token) && ReferenceEquals(objA: editor.Operations.Preview, objB: preview);

    internal async Task<bool> ExecuteAsync(DefinitionDocumentParseResult preview, DefinitionDocumentCandidate candidate)
    {
        bool committed = false;
        try
        {
            await rendering.InvokeVoidAsync("nextFrame", token).ConfigureAwait(continueOnCapturedContext: true);
            if (!OwnsPreview(preview)) return false;
            bool frozen = await bridge.InvokeAsync<bool>("freeze", generation, version, true).ConfigureAwait(continueOnCapturedContext: true);
            if (!frozen || !OwnsPreview(preview)) return false;
            DefinitionDocumentApplyResult result = editor.Operations.Commit(session, candidate, token);
            committed = result.Succeeded;
            editor.Operations.ReleasePreview(preview);
            if (!committed)
            {
                editor.SetStatus(status: "Invalid", code: "developer-rejected");
                return false;
            }

            // The form already committed. Observer or interop failures cannot convert that into rejection.
            await ReopenAsync(result).ConfigureAwait(continueOnCapturedContext: true);
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return committed; }
        catch (JSException)
        {
            await ReportFailureAsync(committed).ConfigureAwait(continueOnCapturedContext: true);
            return committed;
        }
        finally
        {
            await UnfreezeAsync(committed).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    private async Task ReopenAsync(DefinitionDocumentApplyResult result)
    {
        if (!editor.CanReopen(generation: generation, inputRevision: result.InputRevision))
        {
            await editor.RetireAsync().ConfigureAwait(continueOnCapturedContext: true);
            return;
        }
        editor.OpenMetadata();
        DefinitionDocumentSession reopened = editor.Session!;
        editor.SetStatus(status: result.ObserverFailed ? "AppliedObserverFailed" : "Applied", code: "developer-applied");
        bool marked = await bridge.InvokeAsync<bool>("markApplied", generation, version).ConfigureAwait(continueOnCapturedContext: true);
        if (!marked || !editor.ModelCurrent(generation, reopened, version, token)) return;
        await editor.SetDirtyAsync(value: false).ConfigureAwait(continueOnCapturedContext: true);
    }

    private async Task ReportFailureAsync(bool committed)
    {
        if (committed)
        {
            await editor.RetireAsync().ConfigureAwait(continueOnCapturedContext: true);
            if (!editor.Disposed) editor.SetStatus(status: "AppliedEditorUnavailable", code: "developer-applied");
        }
        else if (editor.ModelCurrent(generation, session, version, token))
            editor.SetStatus(status: "Unavailable", code: "developer-unavailable");
    }

    private async Task UnfreezeAsync(bool committed)
    {
        if (!Current) return;
        try { await bridge.InvokeVoidAsync("freeze", generation, version, false).ConfigureAwait(continueOnCapturedContext: true); }
        catch (JSException)
        {
            if (Current)
                editor.SetStatus(status: committed ? "AppliedEditorUnavailable" : "Unavailable",
                    code: committed ? "developer-applied" : "developer-unavailable");
        }
        if (!Current) return;
        editor.Operations.CompleteCommit();
        await editor.View.RefreshAsync().ConfigureAwait(continueOnCapturedContext: true);
    }
}
