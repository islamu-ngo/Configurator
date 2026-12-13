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
        var metadata = new DefinitionPreparationMetadata
        {
            Succeeded = true,
            ArtifactId = artifact.ArtifactId,
            FileName = artifact.FileName,
            MediaType = artifact.MediaType,
            Digest = artifact.Digest,
            InputRevision = artifact.InputRevision,
            DiagnosticCodes = [],
            IsDraft = locations.Length > 0,
            Completions = Array.AsReadOnly(locations)
        };
        return CopyOutcome(metadata, artifact.Bytes);
    }

    private static PresentationOutcome CopyOutcome(DefinitionPreparationMetadata metadata, ReadOnlyMemory<byte> source)
    {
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
        if (prepareDraft)
        {
            using DefinitionDraftArtifactResult draft =
                DefinitionDraftArtifactComposer.Compose(definition, artifactId, answers, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(PrepareOutcome(draft.Artifact, draft.Succeeded, draft.Diagnostics, draft.Completions));
        }

        DefinitionArtifactResult complete = DefinitionArtifactComposer.Compose(definition, artifactId, answers, cancellationToken);
        using DefinitionArtifact? artifact = complete.Artifact;
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(PrepareOutcome(artifact, complete.Succeeded, complete.Diagnostics, []));
    }

    private PresentationOutcome PrepareOutcome(DefinitionArtifact? artifact, bool succeeded,
        IReadOnlyList<DefinitionDiagnostic> diagnostics, IReadOnlyList<DefinitionDraftCompletion> completions)
    {
        var metadata = new DefinitionPreparationMetadata
        {
            Succeeded = succeeded,
            ArtifactId = artifactId,
            FileName = artifact?.FileName,
            MediaType = artifact?.MediaType,
            Digest = artifact?.Digest,
            InputRevision = answers.InputRevision,
            DiagnosticCodes = Array.AsReadOnly(diagnostics.Select(diagnostic => diagnostic.Code).ToArray()),
            IsDraft = completions.Count != 0,
            Completions = completions
        };
        return CopyOutcome(metadata, artifact?.Bytes ?? ReadOnlyMemory<byte>.Empty);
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

public sealed record DefinitionPreparationMetadata
{
    public required bool Succeeded { get; init; }
    public required string ArtifactId { get; init; }
    public required string? FileName { get; init; }
    public required string? MediaType { get; init; }
    public required ArtifactDigest? Digest { get; init; }
    public required long InputRevision { get; init; }
    public required IReadOnlyList<string> DiagnosticCodes { get; init; }

    public bool IsDraft { get; init; }
    public IReadOnlyList<DefinitionDraftCompletion> Completions { get; init; } = [];
}
