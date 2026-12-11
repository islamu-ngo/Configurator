namespace Configurator.Presentation;

using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;

public sealed partial class DefinitionFormModel
{
    private ProfileWorkspaceSession? _profileSession;
    private ProfileCompositionInput? _profileComposition;
    private ProfileArtifact? _profileArtifact;
    private bool _profileCompositionIsForOutput;

    public ProfileComparisonProjection? Profile
    {
        get { lock (_gate) return _disposed ? null : _profileSession?.Projection; }
    }

    /// <summary>Profile authority is minted from the selected release, not from preparation metadata.</summary>
    public sealed class ProfileActions
    {
        private readonly DefinitionFormModel _form;
        public ProfileActions(Definition target, DefinitionFormModel form)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(form);
            if (!ReferenceEquals(objA: target.Preparation, objB: form.Definition)) throw new ArgumentException(message: "profile-target-mismatch", paramName: nameof(target));
            Target = target;
            _form = form;
        }
        public Definition Target { get; }
        public Task<bool> OpenAsync(Func<CancellationToken, Task<UnlockedProfile>> unlock, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(unlock);
            return _form.OpenProfileAsync(async token =>
            {
                UnlockedProfile profile = await unlock(token).ConfigureAwait(continueOnCapturedContext: false);
                try { return new ProfileWorkspaceSession(profile, Target); }
                catch
                {
                    // Containment reason: Dispose the unlocked profile if workspace construction fails before ownership transfers.
                    profile.Dispose(); throw;
                }
            }, cancellationToken);
        }
        public bool AdoptBrowserProfile(long expectedRevision, Guid reference, ProfileProtectionMode mode,
            JsonElement publicValues, IReadOnlyList<DefinitionPath> retainedPaths, Action retire, Action discardOutput) =>
            _form.AdoptBrowserProfile(expectedRevision, reference, mode, publicValues, retainedPaths, retire: retire, discardOutput: discardOutput);
    }

    /// <summary>
    /// Transfers a native unlocked owner only when the captured form and input revision still apply.
    /// Browser retained custody belongs in its dedicated worker, even when ordinary secret entry is enabled.
    /// </summary>
    private async Task<bool> OpenProfileAsync(Func<CancellationToken, Task<ProfileWorkspaceSession>> unlock,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(unlock);
        long generation;
        long revision;
        using (BeginMutation())
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (SessionPrivacy != DefinitionSessionPrivacy.NativeComplete || cancellationToken.IsCancellationRequested) return false;
            RetireImportComparison();
            generation = _importGeneration;
            revision = InputRevision;
        }
        ProfileWorkspaceSession? candidate = null;
        try
        {
            candidate = await unlock(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            cancellationToken.ThrowIfCancellationRequested();
            using (BeginMutation())
            {
                if (!ImportIsCurrent(generation: generation, revision: revision, cancellationToken)) return false;
                IReadOnlyDictionary<string, JsonElement> answers = candidate.OpeningAnswers();
                RetireProfileSession();
                _undoHistory.Clear();
                NotifyUndoPropertiesChanged();
                foreach (DefinitionFieldInput field in Fields) field.Clear();
                _editing.Root.Clear();
                Omitted.Clear();
                foreach ((string name, JsonElement value) in answers)
                    if (Fields.FirstOrDefault(field => field.Definition.Name == name) is { } field)
                        field.SetImported(value);
                    else _editing.Root[name] = value.Clone();
                foreach (DefinitionFieldInput field in Fields) ClearRowIdentities([field.Definition.Id]);
                _profileSession = candidate;
                candidate = null;
                _workspaceBaseline.AdoptCurrent();
                OnInputChanged();
                OnPropertyChanged(nameof(Profile));
                return true;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return false; }
        finally
        {
            candidate?.Dispose();
        }
    }

    /// <summary>Retires an entire retained field before replacement; collection ordinals never identify retained secrets.</summary>
    public bool ReplaceRetainedProfileValue(DefinitionPath path, JsonElement? value, bool confirmed)
    {
        ArgumentNullException.ThrowIfNull(path);
        using var mutation = BeginMutation(PresentationStrings.Get(key: "ProfileReplace", locale: Locale));
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!confirmed || _profileSession is null || !_profileSession.Blocks(path)) return false;
        RetireProfilePreparation();
        if (!_profileSession.Retire(path)) return false;
        // Retirement survives a rejected replacement and every undo/redo operation.
        _workspaceBaseline.MarkRetainedProfileChanged();
        OnInputChanged();
        OnPropertyChanged(nameof(Profile));
        return SetValue(path, value);
    }

    /// <summary>Prepares private owned output, never the ordinary preview or copy channel.</summary>
    public async Task<IReadOnlyList<string>> PrepareProfileOutputAsync(string artifactId,
        CancellationToken cancellationToken = default)
    {
        ProfileCompositionInput input;
        long generation;
        long revision;
        using (BeginMutation())
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            RetireProfilePreparation();
            if (_profileSession is null) return ["profile-unavailable"];
            _profileComposition = input = _profileSession.Capture(Snapshot());
            _profileCompositionIsForOutput = true;
            generation = _importGeneration;
            revision = InputRevision;
        }
        ProfileArtifactResult result;
        try
        {
            result = await Task.Run(() => ProfileArtifactComposer.Compose(input, artifactId, cancellationToken),
                cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (ObjectDisposedException) when (!ProfileInputIsCurrent(input, generation: generation, revision: revision, cancellationToken))
        {
            return ["profile-stale"];
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            using var mutation = BeginMutation();
            if (ReferenceEquals(objA: input, objB: _profileComposition)) RetireProfilePreparation();
            return ["profile-cancelled"];
        }
        using (BeginMutation())
        {
            if (!ProfileInputIsCurrent(input, generation: generation, revision: revision, cancellationToken))
            {
                result.Artifact?.Dispose();
                return ["profile-stale"];
            }
            _profileArtifact = result.Artifact;
            return Array.AsReadOnly(result.Diagnostics.Select(diagnostic => diagnostic.Code).ToArray());
        }
    }

    /// <summary>Seals the scoped current answers; stale encrypted results never become current output.</summary>
    public async ValueTask<ProfileSealedSnapshot?> SealProfileAsync(IProfileContainerCodec codec, Guid newSnapshotId,
        IReadOnlyList<ReadOnlyMemory<byte>> portableRecipientMaterials, Guid? deviceBoundAcknowledgement = null,
        CancellationToken cancellationToken = default)
    {
        ProfileCompositionInput input;
        long generation;
        long revision;
        using (BeginMutation())
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            RetireProfilePreparation();
            if (_profileSession is null) return null;
            _profileComposition = input = _profileSession.Capture(Snapshot());
            generation = _importGeneration;
            revision = InputRevision;
        }
        ProfileSealedSnapshot result;
        try
        {
            result = await ProfileArtifactComposer.SealAsync(input, codec, newSnapshotId,
                portableRecipientMaterials, deviceBoundAcknowledgement, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (ObjectDisposedException) when (!ProfileInputIsCurrent(input, generation: generation, revision: revision, cancellationToken))
        {
            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            using var mutation = BeginMutation();
            if (ReferenceEquals(objA: input, objB: _profileComposition)) RetireProfilePreparation();
            return null;
        }
        using (BeginMutation())
        {
            if (ProfileInputIsCurrent(input, generation: generation, revision: revision, cancellationToken)) return result;
            result.Dispose();
            return null;
        }
    }

    /// <summary>
    /// Enters a deliberate restricted native sink. The sink reports physical installation through its own receipt;
    /// this result states whether the form authority still applies after the callback.
    /// </summary>
    public async ValueTask<bool> WriteProfileOutputToNativeSaveAsync(
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> save, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(save);
        ProfileArtifact? artifact;
        ProfileCompositionInput? input;
        long generation;
        long revision;
        using (BeginMutation())
        {
            if (_disposed || _profileArtifact is null || cancellationToken.IsCancellationRequested) return false;
            artifact = _profileArtifact;
            _profileArtifact = null;
            input = _profileComposition;
            generation = _importGeneration;
            revision = InputRevision;
        }
        try
        {
            await artifact.WriteToNativeSaveAsync(save, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            return input is not null && ProfileInputIsCurrent(input, generation: generation, revision: revision, cancellationToken);
        }
        catch (ObjectDisposedException) when (input is null ||
            !ProfileInputIsCurrent(input, generation: generation, revision: revision, cancellationToken))
        {
            return false;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return false; }
        finally { artifact.Dispose(); }
    }

    public bool HasPreparedProfileOutput(string artifactId)
    {
        lock (_gate)
            return !_disposed && _profileArtifact is { } artifact && artifact.ArtifactId == artifactId &&
                artifact.InputRevision == InputRevision;
    }

    public void DiscardPreparedProfileOutput()
    {
        using var mutation = BeginMutation();
        if (_profileCompositionIsForOutput) RetireProfilePreparation();
    }

    private bool ProfileBlocks(DefinitionPath path) =>
        _profileSession?.Blocks(path) == true || BrowserProfileBlocks(path);

    private bool ProfileInputIsCurrent(ProfileCompositionInput input, long generation, long revision,
        CancellationToken cancellationToken)
    {
        lock (_gate) return ReferenceEquals(objA: input, objB: _profileComposition) &&
            ImportIsCurrent(generation: generation, revision: revision, cancellationToken);
    }

    private void RetireProfilePreparation()
    {
        _profileCompositionIsForOutput = false;
        _profileComposition?.Dispose();
        _profileComposition = null;
        _profileArtifact?.Dispose();
        _profileArtifact = null;
    }

    private void RetireProfileSession()
    {
        RetireBrowserProfileSession();
        RetireProfilePreparation();
        _profileSession?.Dispose();
        _profileSession = null;
    }
}
