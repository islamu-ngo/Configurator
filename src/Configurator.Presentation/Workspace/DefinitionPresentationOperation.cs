namespace Configurator.Presentation;

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Configurator.Core;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;

/// <summary>
/// Captures admitted definition and answer snapshots for a generation-fenced
/// workspace. Published metadata never retains the composed artifact bytes.
/// </summary>
public sealed class DefinitionPresentationOperation(
    PreparationDefinition definition,
    string artifactId,
    AnswerSnapshot answers,
    bool prepareDraft = false) : IPresentationOperation
{
    /// <summary>Copies an admitted artifact; the caller owns this operation even when execution never starts.</summary>
    public static DefinitionPreparedAdoption Adopt(DefinitionArtifact artifact,
        IEnumerable<DefinitionDraftCompletion>? completions = null) => new(SnapshotPreparedOutput(artifact, completions));

    internal static PresentationOutcome SnapshotPreparedOutput(DefinitionArtifact artifact,
        IEnumerable<DefinitionDraftCompletion>? completions)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        DefinitionDraftCompletion[] locations = completions?.Where(item => item.ArtifactId == artifact.ArtifactId).ToArray() ?? [];
        var metadata = new DefinitionPreparationMetadata(Succeeded: true, ArtifactId: artifact.ArtifactId, FileName: artifact.FileName,
            MediaType: artifact.MediaType, artifact.Digest, artifact.InputRevision, [])
        {
            IsDraft = locations.Length > 0,
            Completions = Array.AsReadOnly(locations)
        };
        ReadOnlyMemory<byte> source = artifact.Bytes;
        try
        {
            return new(metadata, source);
        }
        finally
        {
            if (MemoryMarshal.TryGetArray(source, out ArraySegment<byte> segment))
                CryptographicOperations.ZeroMemory(segment.AsSpan());
        }
    }

    public Task<PresentationOutcome> ExecuteAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using DefinitionDraftArtifactResult? draft = prepareDraft
            ? DefinitionDraftArtifactComposer.Compose(definition, artifactId, answers, cancellationToken) : null;
        DefinitionArtifactResult? complete = prepareDraft ? null
            : DefinitionArtifactComposer.Compose(definition, artifactId, answers, cancellationToken);
        using DefinitionArtifact? artifact = draft?.Artifact ?? complete?.Artifact;
        cancellationToken.ThrowIfCancellationRequested();
        var metadata = new DefinitionPreparationMetadata(
            draft?.Succeeded ?? complete!.Succeeded,
            ArtifactId: artifactId,
            FileName: artifact?.FileName,
            MediaType: artifact?.MediaType,
            artifact?.Digest,
            answers.InputRevision,
            Array.AsReadOnly((draft?.Diagnostics ?? complete!.Diagnostics).Select(diagnostic => diagnostic.Code).ToArray()))
        {
            IsDraft = draft?.IsDraft ?? false,
            Completions = draft?.Completions ?? []
        };
        ReadOnlyMemory<byte> source = artifact is null
            ? ReadOnlyMemory<byte>.Empty
            : artifact.Bytes;
        try { return Task.FromResult(new PresentationOutcome(metadata, source)); }
        finally
        {
            if (MemoryMarshal.TryGetArray(source, out ArraySegment<byte> segment))
                CryptographicOperations.ZeroMemory(segment.AsSpan());
        }
    }
}

/// <summary>Owns staged output until execution transfers it to a generation-fenced workspace.</summary>
public sealed class DefinitionPreparedAdoption : IPresentationOperation, IDisposable
{
    private PresentationOutcome? _prepared;

    internal DefinitionPreparedAdoption(PresentationOutcome prepared) => _prepared = prepared;

    public void Dispose()
    {
        Interlocked.Exchange(ref _prepared, null)?.Dispose();
        GC.SuppressFinalize(this);
    }

    public Task<PresentationOutcome> ExecuteAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            Dispose();
            cancellationToken.ThrowIfCancellationRequested();
        }
        PresentationOutcome? outcome = Interlocked.Exchange(ref _prepared, null);
        ObjectDisposedException.ThrowIf(outcome is null, this);
        return Task.FromResult(outcome);
    }
}

public sealed record DefinitionPreparationMetadata(
    bool Succeeded,
    string ArtifactId,
    string? FileName,
    string? MediaType,
    ArtifactDigest? Digest,
    long InputRevision,
    IReadOnlyList<string> DiagnosticCodes)
{
    public bool IsDraft { get; init; }
    public IReadOnlyList<DefinitionDraftCompletion> Completions { get; init; } = [];
}
