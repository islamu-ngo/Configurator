namespace Configurator.Desktop.ViewModels.Shell;

using CommunityToolkit.Mvvm.Messaging;
using Configurator.Desktop.Messages;
using Configurator.Desktop.ViewModels.Editors;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Presentation;

/// <summary>Tracks outstanding admissions and pins canonical identity across replacements and removals.</summary>
internal sealed class DesktopWorkspaceAdmission(DesktopShellViewModel shell, IMessenger messenger)
{
    private FormWorkspaceViewModel Workspace => shell.Workspace;
    private DefinitionLoaderViewModel Loader => shell.Loader;
    private DesktopOperationMonitor? _currentAdmission;
    private readonly HashSet<DesktopOperation> _admissions = [];
    private readonly Dictionary<(Guid Family, long Revision), Configurator.Core.ArtifactDigest> _admittedDefinitions = [];
    private const int MaximumAdmittedDefinitions = 128;

    internal bool HasPending => _admissions.Count > 0;
    internal IEnumerable<Task> Completions => _admissions.Select(operation => operation.Completion);

    internal void Cancel(bool explicitlyRequested = false) => _currentAdmission?.Cancel(explicitlyRequested);

    internal void CancelAll()
    {
        foreach (DesktopOperation admission in _admissions.ToArray()) admission.Cancel();
    }

    internal DesktopOperation? Begin(long generation, CancellationToken token)
    {
        if (!shell.CanAdmit || token.IsCancellationRequested) return null;
        DesktopOperationMonitor? previous = _currentAdmission;
        DesktopOperation? operation = null;
        operation = new DesktopOperation(generation,
            () => shell.CanContinueAdmission && _currentAdmission?.Tracks(operation) == true,
            () => Complete(operation!), token)
        {
            ExpectedForm = Workspace.Form,
            ExpectedRevision = Workspace.Form?.InputRevision ?? 0
        };
        _currentAdmission = new DesktopOperationMonitor(operation);
        _admissions.Add(operation);
        shell.AdmissionsChanged();
        previous?.Cancel();
        return operation;
    }

    private void Complete(DesktopOperation operation)
    {
        _admissions.Remove(operation);
        if (_currentAdmission?.Tracks(operation) == true) _currentAdmission = null;
        shell.AdmissionsChanged();
    }

    internal async Task<bool> RetireForLocalOpenAsync(DesktopOperation operation)
    {
        bool IsSourceCurrent() => ReferenceEquals(objA: Workspace.Form, objB: operation.ExpectedForm) &&
            (Workspace.Form?.InputRevision ?? 0) == operation.ExpectedRevision;
        if (!operation.IsCurrent || !IsSourceCurrent()) return false;
        if (Workspace.HasChanges &&
            (shell.ConfirmWorkspaceDiscard is not { } confirm || !await confirm(operation.Token).ConfigureAwait(continueOnCapturedContext: true))) return false;
        return await operation.TryCommitAsync(() =>
        {
            if (!IsSourceCurrent()) return false;
            shell.Invalidate();
            Workspace.Clear();
            Loader.ClearAdmittedDefinition();
            return true;
        }).ConfigureAwait(continueOnCapturedContext: true);
    }

    internal Task<bool> AdoptLocalWorkspaceAsync(LocalWorkspaceOpenedMessage request) =>
        request.Operation.TryCommitAsync(() =>
        {
            if (Workspace.Form is not null) return false;
            shell.ResetEntry();
            Workspace.Replace(request.Workspace);
            shell.NotifyOpenMode();
            shell.SetStatus("definition-loaded", DesktopStatusGuidance.General);
            messenger.Send(new FormFocusRequestedMessage());
            return true;
        });

    internal async Task<bool> ReplaceWorkspaceAsync(WorkspaceReplacementRequestedMessage request)
    {
        if (!request.Operation.IsCurrent || !IsReplacementCurrent(request)) return false;
        if (!ReferenceEquals(objA: request.Release.Preparation, objB: request.Candidate.Definition)) return false;
        if (!CheckIdentity(request)) return false;
        if (!await CanDiscardAsync(request).ConfigureAwait(continueOnCapturedContext: true)) return false;

        return await request.Operation.TryCommitAsync(() => Commit(request)).ConfigureAwait(continueOnCapturedContext: true);
    }

    private bool IsReplacementCurrent(WorkspaceReplacementRequestedMessage request) =>
        ReferenceEquals(objA: Workspace.Form, objB: request.ExpectedForm) &&
        (Workspace.Form?.InputRevision ?? 0) == request.ExpectedRevision &&
        (request.IsSourceCurrent?.Invoke() ?? true);

    private bool CheckIdentity(WorkspaceReplacementRequestedMessage request)
    {
        var definition = request.Release;
        var key = (definition.FamilyId, definition.Revision);
        if (_admittedDefinitions.TryGetValue(key, out var digest))
        {
            if (digest == definition.Digest) return true;
            shell.SetStatus("definition-revision-conflict", DesktopStatusGuidance.DefinitionInvalid);
            return false;
        }
        if (_admittedDefinitions.Count < MaximumAdmittedDefinitions) return true;
        shell.SetStatus("definition-admission-limit", DesktopStatusGuidance.General);
        return false;
    }

    private async Task<bool> CanDiscardAsync(WorkspaceReplacementRequestedMessage request)
    {
        if (request.ExpectedForm?.HasWorkspaceChanges == true)
        {
            if (request.Mode != WorkspaceReplacementMode.Interactive || shell.ConfirmWorkspaceDiscard is not { } confirm)
            {
                shell.SetStatus("workspace-discard-denied", DesktopStatusGuidance.General);
                return false;
            }
            if (!await confirm(request.Operation.Token).ConfigureAwait(continueOnCapturedContext: true))
            {
                if (request.Operation.IsCurrent) shell.SetStatus("workspace-discard-denied", DesktopStatusGuidance.General);
                return false;
            }
        }
        return true;
    }

    private bool Commit(WorkspaceReplacementRequestedMessage request)
    {
        var definition = request.Release;
        var key = (definition.FamilyId, definition.Revision);
        if (!IsReplacementCurrent(request))
        {
            shell.SetStatus("workspace-discard-stale", DesktopStatusGuidance.General);
            return false;
        }
        if (!CheckIdentity(request)) return false;

        _admittedDefinitions.TryAdd(key, definition.Digest);
        shell.Invalidate();
        shell.FocusTarget = null;
        shell.FocusRequestGeneration = checked(shell.FocusRequestGeneration + 1);
        Workspace.Replace(definition, request.Candidate);
        Loader.ObserveAdmittedDefinition(definition);
        shell.SetStatus("definition-loaded", DesktopStatusGuidance.General);
        messenger.Send(new FormFocusRequestedMessage());
        return true;
    }
}
