namespace Configurator.Catalog.Embedded;

using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Presentation.Store;

/// <summary>Reads the curated store exclusively from assembly manifest resources.</summary>
public sealed class EmbeddedDefinitionStoreProvider : IDefinitionStoreProvider, IDisposable
{
    public const int MaximumIndexBytes = DefinitionStoreIndexParser.MaximumIndexBytes;
    private const int MaximumDefinitionBytes = 4 * 1024 * 1024;
    private const string ResourcePrefix = "Configurator.Store.";

    private readonly Func<string, Stream?> _openResource;
    private readonly SemaphoreSlim _gate = new(initialCount: 1, maxCount: 1);
    private readonly Lock _lifetime = new();
    private int _readers;
    private volatile IReadOnlyList<DefinitionStoreProject>? _projects;
    private bool _disposed;

    public EmbeddedDefinitionStoreProvider()
        : this(typeof(EmbeddedDefinitionStoreProvider).Assembly.GetManifestResourceStream) { }

    internal EmbeddedDefinitionStoreProvider(Func<string, Stream?> openResource) =>
        _openResource = openResource ?? throw new ArgumentNullException(nameof(openResource));

    public async Task<IReadOnlyList<DefinitionStoreProject>> LoadAsync(CancellationToken cancellationToken = default)
    {
        BeginRead();
        try
        {
            return await LoadIndexAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        }
        finally
        {
            EndRead();
        }
    }

    private async Task<IReadOnlyList<DefinitionStoreProject>> LoadIndexAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_projects is { } cached)
            return cached;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        try
        {
            if (_projects is { } loaded)
                return loaded;

            byte[] bytes = await ReadResourceAsync(ResourcePrefix + "index.json", MaximumIndexBytes, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
            try
            {
                _projects = DefinitionStoreIndexParser.ParseIndex(bytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
            return _projects;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<DefinitionStoreResult> OpenAsync(
        string projectId,
        long revision,
        CancellationToken cancellationToken = default)
    {
        BeginRead();
        try
        {
            if (string.IsNullOrWhiteSpace(projectId))
                return new DefinitionStoreProjectNotFound();
            if (revision < 1)
                return new DefinitionStoreRevisionNotFound();
            IReadOnlyList<DefinitionStoreProject> projects = await LoadIndexAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            DefinitionStoreProject? project = projects.SingleOrDefault(item => item.ProjectId == projectId);
            if (project is null)
                return new DefinitionStoreProjectNotFound();

            DefinitionStoreRevision? selected = project.Revisions.SingleOrDefault(item => item.Revision == revision);
            if (selected is null)
                return new DefinitionStoreRevisionNotFound();

            string resourceName = ResourcePrefix + selected.SnapshotPath;
            byte[] bytes = await ReadResourceAsync(resourceName, MaximumDefinitionBytes, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
            try
            {
                Definition definition = DefinitionCodec.ParseJson(bytes);
                return DefinitionStoreIndexParser.MatchesDefinition(project, selected, definition)
                    ? new DefinitionStoreSuccess(definition)
                    : new DefinitionStoreSnapshotMismatch();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
        catch (Exception exception) when (exception is DefinitionStoreException or DefinitionException or JsonException
            or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Containment reason: Reject the embedded asset as corrupt if reading or admission fails, without exposing asset or parser details.
            return new DefinitionStoreCorruptAsset();
        }
        finally
        {
            EndRead();
        }
    }

    private void BeginRead()
    {
        lock (_lifetime)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _readers++;
        }
    }

    private void EndRead()
    {
        lock (_lifetime)
        {
            if (--_readers == 0 && _disposed) _gate.Dispose();
        }
    }

    public void Dispose()
    {
        // A waiting or active reader owns the gate until its final release.
        lock (_lifetime)
        {
            if (_disposed) return;
            _disposed = true;
            if (_readers == 0) _gate.Dispose();
        }
    }

    private async Task<byte[]> ReadResourceAsync(string name, int maximumBytes, CancellationToken cancellationToken)
    {
        Stream? stream = _openResource(name);
        if (stream is null)
            throw new DefinitionStoreException("store-index-invalid");

        await using (stream.ConfigureAwait(continueOnCapturedContext: false))
        {
            using var output = new MemoryStream();
            byte[] buffer = ArrayPool<byte>.Shared.Rent(81920);
            try
            {
                while (output.Length <= maximumBytes)
                {
                    int count = (int)Math.Min(val1: buffer.Length, val2: maximumBytes + 1L - output.Length);
                    int read = await stream.ReadAsync(buffer.AsMemory(start: 0, length: count), cancellationToken)
                        .ConfigureAwait(continueOnCapturedContext: false);
                    if (read == 0) break;
                    await output.WriteAsync(buffer.AsMemory(start: 0, length: read), cancellationToken)
                        .ConfigureAwait(continueOnCapturedContext: false);
                }
                if (output.Length is 0 || output.Length > maximumBytes)
                    throw new DefinitionStoreException("store-index-invalid");
                return output.ToArray();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(buffer);
                ArrayPool<byte>.Shared.Return(buffer);
                CryptographicOperations.ZeroMemory(output.GetBuffer());
            }
        }
    }
}
