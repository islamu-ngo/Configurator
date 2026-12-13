namespace Configurator.Presentation;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;

/// <summary>Safe worker metadata only; an opaque reference grants no independent authority.</summary>
public sealed record BrowserProfileProjection
{
    public BrowserProfileProjection(Guid reference, ProfileProtectionMode mode, IEnumerable<DefinitionPath> retainedPaths)
    {
        Reference = reference;
        Mode = mode;
        RetainedPaths = Array.AsReadOnly(retainedPaths.Distinct().ToArray());
    }

    public Guid Reference { get; }
    public ProfileProtectionMode Mode { get; }
    public IReadOnlyList<DefinitionPath> RetainedPaths { get; }
}

public sealed partial class DefinitionFormModel
{
    public BrowserProfileProjection? BrowserProfile => _lifetime.BrowserProfiles.BrowserProfile;
    /// <summary>A stripped opening never proves ordinary output is complete, even after worker retirement.</summary>
    public bool RequiresBrowserProfileComposition => _lifetime.BrowserProfiles.RequiresBrowserProfileComposition;
    internal bool AdoptBrowserProfile(long expectedRevision, Guid reference, ProfileProtectionMode mode,
        JsonElement publicValues, IReadOnlyList<DefinitionPath> retainedPaths, Action retire, Action discardOutput) =>
        _lifetime.BrowserProfiles.AdoptBrowserProfile(expectedRevision, reference, mode, publicValues, retainedPaths,
            retire: retire, discardOutput: discardOutput);
    /// <summary>Enables ordinary replacement only after the worker consumed its predecessor and authority still matches.</summary>
    public Task<bool> ReplaceBrowserRetainedValueAsync(DefinitionPath path, JsonElement? replacement,
        bool confirmed, Func<DefinitionPath, CancellationToken, Task<IReadOnlyList<DefinitionPath>>> retire,
        CancellationToken cancellationToken = default) =>
        _lifetime.BrowserProfiles.ReplaceBrowserRetainedValueAsync(path, replacement, confirmed, retire, cancellationToken);
    /// <summary>Only explicit inspectable-mode disclosure may turn worker answers into ordinary consented edits.</summary>
    public bool AdoptBrowserProfileDisclosure(Guid reference, long expectedRevision, AnswerSnapshot disclosed) =>
        _lifetime.BrowserProfiles.AdoptBrowserProfileDisclosure(reference, expectedRevision, disclosed);
    public void CloseBrowserProfile() => _lifetime.BrowserProfiles.CloseBrowserProfile();

    private sealed class BrowserProfiles(FormLifetime lifetime)
    {
        internal void DiscardOutput() => _discardBrowserProfileOutput?.Invoke();

        private BrowserProfileProjection? _browserProfile;
        private Action? _retireBrowserProfile;
        private Action? _discardBrowserProfileOutput;
        private bool _requiresBrowserProfileComposition;

        internal BrowserProfileProjection? BrowserProfile
        {
            get { lock (lifetime.Gate) return lifetime.Disposed ? null : _browserProfile; }
        }

        internal bool RequiresBrowserProfileComposition
        {
            get { lock (lifetime.Gate) return !lifetime.Disposed && _requiresBrowserProfileComposition; }
        }

        internal bool AdoptBrowserProfile(long expectedRevision, Guid reference, ProfileProtectionMode mode,
            JsonElement publicValues, IReadOnlyList<DefinitionPath> retainedPaths,
            Action retire, Action discardOutput)
        {
            ArgumentNullException.ThrowIfNull(retire);
            ArgumentNullException.ThrowIfNull(discardOutput);
            using var mutation = lifetime.Form.BeginMutation();
            if (lifetime.Disposed || lifetime.Form.InputRevision != expectedRevision ||
                lifetime.Form.SessionPrivacy != DefinitionSessionPrivacy.BrowserSecretsEnabled) return false;
            ValidateBrowserProfile(reference, mode, publicValues, retainedPaths);

            // A public source field may have become protected in the admitted target.
            JsonNode? projection = JsonNode.Parse(publicValues.GetRawText());
            if (DefinitionSecretPolicy.RemoveProtected(lifetime.Form.Definition.Configuration, projection)) projection = null;
            var values = projection is JsonObject mapping
                ? mapping.Where(pair => lifetime.Form.Definition.Configuration.Properties.ContainsKey(pair.Key))
                    .ToDictionary(pair => pair.Key, pair => JsonSerializer.SerializeToElement(pair.Value), StringComparer.Ordinal)
                : new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            var answers = new AnswerSnapshot(lifetime.Form.InputRevision, values);
            lifetime.NativeProfiles.RetireProfileSession();
            _browserProfile = new(reference, mode, retainedPaths);
            _retireBrowserProfile = retire;
            _discardBrowserProfileOutput = discardOutput;
            _requiresBrowserProfileComposition = true;
            AdoptBrowserProfileAnswers(answers);
            return true;
        }

        private static void ValidateBrowserProfile(Guid reference, ProfileProtectionMode mode,
            JsonElement publicValues, IReadOnlyList<DefinitionPath> retainedPaths)
        {
            if (reference == Guid.Empty || mode is not
                (ProfileProtectionMode.ImportUpgradeOnly or ProfileProtectionMode.InspectableEncrypted) ||
                publicValues.ValueKind != JsonValueKind.Object || retainedPaths.Count > 4096 ||
                retainedPaths.Any(path => path.Segments.Count > 1))
                throw new ProfileException(ProfileFailureCode.InvalidPayload);
        }

        internal async Task<bool> ReplaceBrowserRetainedValueAsync(DefinitionPath path, JsonElement? replacement,
            bool confirmed, Func<DefinitionPath, CancellationToken, Task<IReadOnlyList<DefinitionPath>>> retire,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(path);
            ArgumentNullException.ThrowIfNull(retire);
            BrowserProfileProjection profile;
            long revision;
            long generation;
            using (lifetime.Form.BeginMutation())
            {
                if (lifetime.Disposed || !confirmed || cancellationToken.IsCancellationRequested ||
                    _browserProfile is not { } current || !BrowserProfileBlocks(path)) return false;
                profile = current;
                revision = lifetime.Form.InputRevision;
                generation = lifetime.Imports.Generation;
                _discardBrowserProfileOutput?.Invoke();
            }
            IReadOnlyList<DefinitionPath> retained = await retire(path, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            using (lifetime.Form.BeginMutation(PresentationStrings.Get(key: "ProfileReplace", locale: lifetime.Form.Locale)))
            {
                if (!ReferenceEquals(objA: profile, objB: _browserProfile) ||
                    !lifetime.Imports.IsCurrent(generation: generation, revision: revision, cancellationToken)) return false;
                ValidateRetainedPaths(profile, path, retained);
                _browserProfile = new(profile.Reference, profile.Mode, retained);
                // Permanent retirement is not recorded in undo, including when replacement validation fails.
                lifetime.PublishInput();
                lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.BrowserProfile));
                return lifetime.Form.SetValue(path, replacement);
            }
        }

        private static void ValidateRetainedPaths(BrowserProfileProjection profile, DefinitionPath retired,
            IReadOnlyList<DefinitionPath> retained)
        {
            if (retained.Any(candidate => !profile.RetainedPaths.Contains(candidate)) ||
                retained.Any(candidate => Overlaps(left: candidate, right: retired)))
                throw new ProfileException(ProfileFailureCode.InvalidPayload);
        }

        internal bool AdoptBrowserProfileDisclosure(Guid reference, long expectedRevision, AnswerSnapshot disclosed)
        {
            ArgumentNullException.ThrowIfNull(disclosed);
            using var mutation = lifetime.Form.BeginMutation();
            if (lifetime.Disposed || lifetime.Form.InputRevision != expectedRevision || disclosed.InputRevision != expectedRevision ||
                lifetime.Form.SessionPrivacy != DefinitionSessionPrivacy.BrowserSecretsEnabled ||
                _browserProfile is not { Mode: ProfileProtectionMode.InspectableEncrypted } profile ||
                profile.Reference != reference) return false;
            AdoptBrowserProfileAnswers(disclosed);
            RetireBrowserProfileSession();
            _requiresBrowserProfileComposition = false;
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.RequiresBrowserProfileComposition));
            return true;
        }

        internal void CloseBrowserProfile()
        {
            using var mutation = lifetime.Form.BeginMutation();
            if (lifetime.Disposed || _browserProfile is null) return;
            RetireBrowserProfileSession();
            lifetime.PublishInput();
        }

        private void AdoptBrowserProfileAnswers(AnswerSnapshot answers)
        {
            lifetime.UndoHistory.Clear();
            lifetime.HistoryCommands.NotifyUndoPropertiesChanged();
            lifetime.Editing.Clear();
            lifetime.Omitted.Clear();
            lifetime.Omitted.UnionWith(answers.Omitted);
            foreach ((string name, JsonElement value) in answers.Values)
                if (lifetime.Form.Fields.FirstOrDefault(field => field.Definition.Name == name) is { } field)
                    field.SetImported(value);
                else lifetime.Editing.Root[name] = value.Clone();
            foreach (DefinitionFieldInput field in lifetime.Form.Fields) lifetime.EditorStateQueries.ClearRowIdentities([field.Definition.Id.ToString()]);
            lifetime.PublishInput();
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.BrowserProfile));
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.RequiresBrowserProfileComposition));
        }

        internal bool BrowserProfileBlocks(DefinitionPath path) =>
            _browserProfile?.RetainedPaths.Any(retained => Overlaps(left: retained, right: path)) == true;

        private static bool Overlaps(DefinitionPath left, DefinitionPath right) =>
            left.Segments.Count == 0 || right.Segments.Count == 0 || left.Segments[0] == right.Segments[0];

        internal void RetireBrowserProfileSession()
        {
            Action? retire = _retireBrowserProfile;
            _browserProfile = null;
            _retireBrowserProfile = null;
            _discardBrowserProfileOutput = null;
            retire?.Invoke();
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.BrowserProfile));
        }
    }
}
