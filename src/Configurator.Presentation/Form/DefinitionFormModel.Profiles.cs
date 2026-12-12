namespace Configurator.Presentation;

using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;

public sealed partial class DefinitionFormModel
{
    public ProfileComparisonProjection? Profile => _lifetime.NativeProfiles.Profile;

    /// <summary>Transfers native custody only while the captured form revision is current. Browser custody stays in its worker.</summary>
    internal Task<bool> OpenProfileAsync(Func<CancellationToken, Task<ProfileWorkspaceSession>> unlock,
        CancellationToken cancellationToken = default) => _lifetime.NativeProfiles.OpenProfileAsync(unlock, cancellationToken);
    /// <summary>Retires an entire retained field before replacement. Collection ordinals never identify retained secrets.</summary>
    public bool ReplaceRetainedProfileValue(DefinitionPath path, JsonElement? value, bool confirmed) =>
        _lifetime.NativeProfiles.ReplaceRetainedProfileValue(path, value, confirmed);
    /// <summary>Prepares private owned output, never the ordinary preview or copy channel.</summary>
    public Task<IReadOnlyList<string>> PrepareProfileOutputAsync(string artifactId, CancellationToken cancellationToken = default) =>
        _lifetime.NativeProfiles.PrepareProfileOutputAsync(artifactId, cancellationToken);
    /// <summary>Seals scoped answers. Stale encrypted results never become current output.</summary>
    public ValueTask<ProfileSealedSnapshot?> SealProfileAsync(IProfileContainerCodec codec, Guid newSnapshotId,
        IReadOnlyList<ReadOnlyMemory<byte>> portableRecipientMaterials, Guid? deviceBoundAcknowledgement = null,
        CancellationToken cancellationToken = default) =>
        _lifetime.NativeProfiles.SealProfileAsync(codec, newSnapshotId, portableRecipientMaterials, deviceBoundAcknowledgement, cancellationToken);
    /// <summary>The restricted sink reports installation through its own receipt. This result tracks whether form authority still applies.</summary>
    public ValueTask<bool> WriteProfileOutputToNativeSaveAsync(
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> save, CancellationToken cancellationToken = default) =>
        _lifetime.NativeProfiles.WriteProfileOutputToNativeSaveAsync(save, cancellationToken);
    public bool HasPreparedProfileOutput(string artifactId) => _lifetime.NativeProfiles.HasPreparedProfileOutput(artifactId);
    public void DiscardPreparedProfileOutput() => _lifetime.NativeProfiles.DiscardPreparedProfileOutput();
    internal bool ProfileBlocks(DefinitionPath path) => _lifetime.NativeProfiles.ProfileBlocks(path);

    private sealed class NativeProfiles(FormLifetime lifetime) : IDisposable
    {
        private ProfileWorkspaceSession? _profileSession;
        private ProfileCompositionInput? _profileComposition;
        private ProfileArtifact? _profileArtifact;
        private bool _profileCompositionIsForOutput;

        internal ProfileComparisonProjection? Profile
        {
            get { lock (lifetime.Gate) return lifetime.Disposed ? null : _profileSession?.Projection; }
        }

        internal async Task<bool> OpenProfileAsync(Func<CancellationToken, Task<ProfileWorkspaceSession>> unlock,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(unlock);
            long generation;
            long revision;
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (lifetime.Form.SessionPrivacy != DefinitionSessionPrivacy.NativeComplete || cancellationToken.IsCancellationRequested) return false;
                lifetime.Imports.Retire();
                generation = lifetime.Imports.Generation;
                revision = lifetime.Form.InputRevision;
            }
            ProfileWorkspaceSession? candidate = null;
            try
            {
                candidate = await unlock(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
                cancellationToken.ThrowIfCancellationRequested();
                using (lifetime.Form.BeginMutation())
                {
                    if (!lifetime.Imports.IsCurrent(generation: generation, revision: revision, cancellationToken)) return false;
                    IReadOnlyDictionary<string, JsonElement> answers = candidate.OpeningAnswers();
                    RetireProfileSession();
                    lifetime.UndoHistory.Clear();
                    lifetime.HistoryCommands.NotifyUndoPropertiesChanged();
                    foreach (DefinitionFieldInput field in lifetime.Form.Fields) field.Clear();
                    lifetime.Editing.Root.Clear();
                    lifetime.Omitted.Clear();
                    foreach ((string name, JsonElement value) in answers)
                        if (lifetime.Form.Fields.FirstOrDefault(field => field.Definition.Name == name) is { } field)
                            field.SetImported(value);
                        else lifetime.Editing.Root[name] = value.Clone();
                    foreach (DefinitionFieldInput field in lifetime.Form.Fields) lifetime.EditorStateQueries.ClearRowIdentities([field.Definition.Id.ToString()]);
                    _profileSession = candidate;
                    candidate = null;
                    lifetime.WorkspaceBaseline.AdoptCurrent();
                    lifetime.PublishInput();
                    lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.Profile));
                    return true;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return false; }
            finally
            {
                candidate?.Dispose();
            }
        }

        internal bool ReplaceRetainedProfileValue(DefinitionPath path, JsonElement? value, bool confirmed)
        {
            ArgumentNullException.ThrowIfNull(path);
            using var mutation = lifetime.Form.BeginMutation(PresentationStrings.Get(key: "ProfileReplace", locale: lifetime.Form.Locale));
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            if (!confirmed || _profileSession is null || !_profileSession.Blocks(path)) return false;
            RetireProfilePreparation();
            if (!_profileSession.Retire(path)) return false;
            // Retirement survives a rejected replacement and every undo/redo operation.
            lifetime.WorkspaceBaseline.MarkRetainedProfileChanged();
            lifetime.PublishInput();
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.Profile));
            return lifetime.Form.SetValue(path, value);
        }

        internal async Task<IReadOnlyList<string>> PrepareProfileOutputAsync(string artifactId,
            CancellationToken cancellationToken = default)
        {
            ProfileCompositionInput input;
            long generation;
            long revision;
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                RetireProfilePreparation();
                if (_profileSession is null) return ["profile-unavailable"];
                _profileComposition = input = _profileSession.Capture(lifetime.Form.Snapshot());
                _profileCompositionIsForOutput = true;
                generation = lifetime.Imports.Generation;
                revision = lifetime.Form.InputRevision;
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
                using var mutation = lifetime.Form.BeginMutation();
                if (ReferenceEquals(objA: input, objB: _profileComposition)) RetireProfilePreparation();
                return ["profile-cancelled"];
            }
            using (lifetime.Form.BeginMutation())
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

        internal async ValueTask<ProfileSealedSnapshot?> SealProfileAsync(IProfileContainerCodec codec, Guid newSnapshotId,
            IReadOnlyList<ReadOnlyMemory<byte>> portableRecipientMaterials, Guid? deviceBoundAcknowledgement = null,
            CancellationToken cancellationToken = default)
        {
            ProfileCompositionInput input;
            long generation;
            long revision;
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                RetireProfilePreparation();
                if (_profileSession is null) return null;
                _profileComposition = input = _profileSession.Capture(lifetime.Form.Snapshot());
                generation = lifetime.Imports.Generation;
                revision = lifetime.Form.InputRevision;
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
                using var mutation = lifetime.Form.BeginMutation();
                if (ReferenceEquals(objA: input, objB: _profileComposition)) RetireProfilePreparation();
                return null;
            }
            using (lifetime.Form.BeginMutation())
            {
                if (ProfileInputIsCurrent(input, generation: generation, revision: revision, cancellationToken)) return result;
                result.Dispose();
                return null;
            }
        }

        internal async ValueTask<bool> WriteProfileOutputToNativeSaveAsync(
            Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> save, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(save);
            ProfileArtifact? artifact;
            ProfileCompositionInput? input;
            long generation;
            long revision;
            using (lifetime.Form.BeginMutation())
            {
                if (lifetime.Disposed || _profileArtifact is null || cancellationToken.IsCancellationRequested) return false;
                artifact = _profileArtifact;
                _profileArtifact = null;
                input = _profileComposition;
                generation = lifetime.Imports.Generation;
                revision = lifetime.Form.InputRevision;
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

        internal bool HasPreparedProfileOutput(string artifactId)
        {
            lock (lifetime.Gate)
                return !lifetime.Disposed && _profileArtifact is { } artifact && artifact.ArtifactId == artifactId &&
                    artifact.InputRevision == lifetime.Form.InputRevision;
        }

        internal void DiscardPreparedProfileOutput()
        {
            using var mutation = lifetime.Form.BeginMutation();
            if (_profileCompositionIsForOutput) RetireProfilePreparation();
        }

        internal bool ProfileBlocks(DefinitionPath path) =>
            _profileSession?.Blocks(path) == true || lifetime.BrowserProfiles.BrowserProfileBlocks(path);

        private bool ProfileInputIsCurrent(ProfileCompositionInput input, long generation, long revision,
            CancellationToken cancellationToken)
        {
            lock (lifetime.Gate) return ReferenceEquals(objA: input, objB: _profileComposition) &&
                lifetime.Imports.IsCurrent(generation: generation, revision: revision, cancellationToken);
        }

        internal void RetireProfilePreparation()
        {
            _profileCompositionIsForOutput = false;
            _profileComposition?.Dispose();
            _profileComposition = null;
            _profileArtifact?.Dispose();
            _profileArtifact = null;
        }

        public void Dispose() => RetireProfileSession();

        internal void RetireProfileSession()
        {
            lifetime.BrowserProfiles.RetireBrowserProfileSession();
            RetireProfilePreparation();
            _profileSession?.Dispose();
            _profileSession = null;
        }
    }
}
