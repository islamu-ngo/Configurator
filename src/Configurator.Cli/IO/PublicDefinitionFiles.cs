using Configurator.Artifacts;
using Configurator.Artifacts.Composition;

namespace Configurator.Cli.IO;

/// <summary>Explicit native public-file authority; path checks do not establish captured-handle authority.</summary>
internal sealed class PublicDefinitionFiles : ICliAuthoringFiles
{
    private readonly ICompositionPublicationCommitBarrier _projectBarrier;

    public PublicDefinitionFiles() : this(CompositionImmediatePublicationCommitBarrier.Instance) { }

    internal PublicDefinitionFiles(ICompositionPublicationCommitBarrier projectBarrier) => _projectBarrier = projectBarrier;

    internal ValueTask<AuthoringProjectInput> OpenProjectAsync(string path, ReadOnlyMemory<byte> observedRoot,
        int maximumBytes, CancellationToken token) =>
        AuthoringProjectCompiler.OpenAsync(Path.GetFullPath(path), observedRoot, maximumBytes, _projectBarrier, token);

    public ValueTask<string> DiscoverSourceAsync(string root, string? source, CancellationToken cancellationToken) =>
        new(Task.Run(() => DefinitionSourceFiles.Discover(root: root, source: source), cancellationToken));

    public async ValueTask<CliInputBuffer> ReadAsync(string path, int maximumBytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        path = DefinitionSourceFiles.SafePath(path);
        try
        {
            using BoundedFileInput input = await BoundedFileInput.ReadAsync(path,
                Math.Min(val1: maximumBytes, val2: DefinitionSourceFiles.MaximumBytes), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            cancellationToken.ThrowIfCancellationRequested();
            return new(input.Bytes.ToArray());
        }
        catch (InvalidDataException) { throw new DefinitionFileException("definition-source-bound"); }
    }

    public ValueTask<bool> ExistsAsync(string path, CancellationToken cancellationToken) =>
        new(Task.Run(() => File.Exists(DefinitionSourceFiles.SafePath(path)), cancellationToken));

    public ICliPublicFilePreparation PrepareCreate(string path, ReadOnlyMemory<byte> bytes, int maximumBytes, bool acceptIdentical)
    {
        if (bytes.Length < 1 || bytes.Length > Math.Min(val1: maximumBytes, val2: DefinitionSourceFiles.MaximumBytes))
            throw new DefinitionFileException("definition-source-bound");
        return new Preparation(this, path, bytes, maximumBytes, acceptIdentical);
    }

    private sealed class Preparation(PublicDefinitionFiles files, string path, ReadOnlyMemory<byte> bytes,
        int maximumBytes, bool acceptIdentical) : ICliPublicFilePreparation
    {
        // Identical-file reads remain bounded by this invocation rather than the native owner's fixed ceiling.
        private readonly DefinitionSourceFiles.PreparedArtifact _prepared = DefinitionSourceFiles.PrepareCreate(path, bytes);
        private bool _staged;
        private bool _disposed;

        public async ValueTask StageAsync(CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await _prepared.StageAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            _staged = true;
        }

        public async ValueTask<bool> CommitAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_staged) throw new InvalidOperationException("definition-not-staged");
            if (acceptIdentical && await files.ExistsAsync(path, cancellationToken).ConfigureAwait(continueOnCapturedContext: false))
            {
                using CliInputBuffer existing = await files.ReadAsync(path, maximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
                cancellationToken.ThrowIfCancellationRequested();
                if (existing.Bytes.Span.SequenceEqual(bytes.Span)) return false;
            }
            return await _prepared.CommitAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _prepared.Dispose();
        }
    }
}
