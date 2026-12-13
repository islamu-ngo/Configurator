namespace Configurator.Browser.Policies;

using Configurator.Core;
using Configurator.Core.Definitions;

/// <summary>Prepares public app assets before input and fences connection and cache operations during answer custody.</summary>
internal sealed class BrowserOfflinePolicy(Func<BrowserOfflineStorage> createStorage) : IAsyncDisposable
{
    public const int MaximumRetainedDefinitions = 8;
    private const int MaximumRetainedDefinitionBytes = 4 * 1024 * 1024;

    private readonly BrowserOfflineStorage _storage = createStorage();
    private Task? _initialization;
    private bool _appPrepared;
    private bool _disposed;
    private long _generation;

    public bool OfflineReady { get; private set; }
    public bool IsOffline { get; private set; }
    public bool UpdateWaiting { get; private set; }
    public bool IsWorkspaceActive { get; private set; }
    public long WorkspaceGeneration => _generation;
    public bool CanFetchDefinition => !_disposed && !IsOffline && !IsWorkspaceActive;

    public ValueTask InitializeAsync()
    {
        if (_disposed || _appPrepared) return ValueTask.CompletedTask;
        if (_initialization?.IsCompleted == true) _initialization = null;
        return new(_initialization ??= InitializeCoreAsync());
    }

    private async Task InitializeCoreAsync()
    {
        BrowserOfflineState? state = await _storage.InitializeAsync().ConfigureAwait(continueOnCapturedContext: true);
        if (_disposed || state is null) return;
        ApplyState(state);
        await _storage.SubscribeAsync(ConnectivityChanged).ConfigureAwait(continueOnCapturedContext: true);
    }

    private void ApplyState(BrowserOfflineState state)
    {
        _appPrepared = state.AppPrepared;
        OfflineReady = state.AppPrepared && state.OfflineReady;
        IsOffline = !state.Online;
        UpdateWaiting = state.UpdateWaiting;
    }

    /// <summary>Observes connection eligibility only; online status does not prove remote reachability or release custody.</summary>
    public void ConnectivityChanged(bool online)
    {
        if (_disposed) return;
        IsOffline = !online;
    }

    private bool PublicStorageBlocked => _disposed || IsWorkspaceActive;

    private bool CanAccessPublicStorage(long generation) =>
        !_disposed && generation == _generation && !IsWorkspaceActive;

    /// <summary>Retries offline service-worker preparation cleanly outside an active answer workspace.</summary>
    public async ValueTask<bool> RetryInitializeAsync()
    {
        if (PublicStorageBlocked) return false;
        long generation = _generation;

        if (!_storage.IsLoaded)
        {
            await InitializeAsync().ConfigureAwait(continueOnCapturedContext: true);
            if (!CanAccessPublicStorage(generation)) return false;
            return OfflineReady;
        }

        if (_initialization?.IsCompleted == true && !_appPrepared) _initialization = null;
        BrowserOfflineState? state = await _storage.RetryAsync().ConfigureAwait(continueOnCapturedContext: true);
        if (!CanAccessPublicStorage(generation)) return false;
        if (state is null)
        {
            _appPrepared = false;
            OfflineReady = false;
            return false;
        }
        ApplyState(state);
        await _storage.SubscribeAsync(ConnectivityChanged).ConfigureAwait(continueOnCapturedContext: true);
        return CanAccessPublicStorage(generation) && OfflineReady;
    }

    public async ValueTask<bool> BeginWorkspaceAsync()
    {
        if (_disposed) return false;
        long generation = ++_generation;
        IsWorkspaceActive = true;
        await InitializeAsync().ConfigureAwait(continueOnCapturedContext: true);
        if (_disposed || generation != _generation) return false;
        if (!_appPrepared || !_storage.IsLoaded) { IsWorkspaceActive = false; return false; }
        bool accepted = await _storage.BeginWorkspaceAsync(generation).ConfigureAwait(continueOnCapturedContext: true);
        if (_disposed || generation != _generation) return false;
        IsWorkspaceActive = accepted;
        return accepted;
    }

    public async ValueTask EndWorkspaceAsync()
    {
        long generation = ++_generation;
        IsWorkspaceActive = false;
        await _storage.EndWorkspaceAsync(generation).ConfigureAwait(continueOnCapturedContext: true);
    }

    /// <summary>Releases custody only for the editor that began the current workspace.</summary>
    public ValueTask EndWorkspaceAsync(long expectedGeneration) =>
        expectedGeneration == _generation ? EndWorkspaceAsync() : ValueTask.CompletedTask;

    /// <summary>Retains only an admitted definition after explicit confirmation that its text and literals are public.</summary>
    public async ValueTask<BrowserOfflineRetentionStatus> PrepareOfflineAsync(Definition definition, bool publicSafeConfirmed)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (PublicStorageBlocked) return BrowserOfflineRetentionStatus.BusyInWorkspace;
        if (!publicSafeConfirmed
            || definition.CanonicalBytes.Length > MaximumRetainedDefinitionBytes
            || !ArtifactDigest.TryParse(definition.Digest.Value, out _))
        {
            return BrowserOfflineRetentionStatus.InvalidDefinition;
        }

        long generation = _generation;
        await InitializeAsync().ConfigureAwait(continueOnCapturedContext: true);
        if (!CanAccessPublicStorage(generation)) return BrowserOfflineRetentionStatus.BusyInWorkspace;
        if (!OfflineReady || !_storage.IsLoaded) return BrowserOfflineRetentionStatus.StorageUnavailable;

        string? outcome = await _storage.RetainAsync(definition.Digest.Value, definition.CanonicalBytes.ToArray()).ConfigureAwait(continueOnCapturedContext: true);
        if (!CanAccessPublicStorage(generation)) return BrowserOfflineRetentionStatus.BusyInWorkspace;
        return outcome switch
        {
            "retained" => BrowserOfflineRetentionStatus.Retained,
            "capacity-reached" => BrowserOfflineRetentionStatus.CapacityReached,
            "workspace-active" => BrowserOfflineRetentionStatus.BusyInWorkspace,
            "invalid" => BrowserOfflineRetentionStatus.InvalidDefinition,
            _ => BrowserOfflineRetentionStatus.StorageUnavailable
        };
    }

    /// <summary>Removes one explicitly retained public definition outside active answer custody.</summary>
    public async ValueTask<bool> RemoveRetainedDefinitionAsync(string digest)
    {
        if (PublicStorageBlocked || !ArtifactDigest.TryParse(digest, out ArtifactDigest expected)) return false;
        long generation = _generation;
        await InitializeAsync().ConfigureAwait(continueOnCapturedContext: true);
        if (!CanAccessPublicStorage(generation) || !_storage.IsLoaded) return false;
        bool deleted = await _storage.DeleteAsync(expected.Value).ConfigureAwait(continueOnCapturedContext: true);
        return CanAccessPublicStorage(generation) && deleted;
    }

    public async ValueTask<Definition?> ReadRetainedDefinitionAsync(string digest)
    {
        if (PublicStorageBlocked || !ArtifactDigest.TryParse(digest, out ArtifactDigest expected)) return null;
        long generation = _generation;
        await InitializeAsync().ConfigureAwait(continueOnCapturedContext: true);
        if (!CanAccessPublicStorage(generation) || !_storage.IsLoaded) return null;
        try
        {
            byte[]? bytes = await _storage.ReadAsync(expected.Value).ConfigureAwait(continueOnCapturedContext: true);
            if (!CanAccessPublicStorage(generation) || bytes is null) return null;
            Definition definition = DefinitionCodec.ParseJson(bytes);
            return definition.Digest == expected ? definition : null;
        }
        catch (DefinitionException) { return null; }
    }

    public async ValueTask<IReadOnlyList<Definition>> ReadRetainedDefinitionsAsync()
    {
        if (PublicStorageBlocked) return [];
        long generation = _generation;
        await InitializeAsync().ConfigureAwait(continueOnCapturedContext: true);
        if (!CanAccessPublicStorage(generation) || !_storage.IsLoaded) return [];
        var definitions = new List<Definition>();
        string[]? digests = await _storage.ReadDigestsAsync().ConfigureAwait(continueOnCapturedContext: true);
        foreach (string digest in (digests ?? []).Take(MaximumRetainedDefinitions))
            if (await ReadRetainedDefinitionAsync(digest).ConfigureAwait(continueOnCapturedContext: true) is { } definition) definitions.Add(definition);
        return CanAccessPublicStorage(generation) ? definitions.AsReadOnly() : [];
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (IsWorkspaceActive) await EndWorkspaceAsync().ConfigureAwait(continueOnCapturedContext: true);
            else _generation++;
            if (_initialization is not null) await _initialization.ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { await _storage.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true); }
    }
}
