namespace Configurator.Core.Artifacts;

using Configurator.Core.Definitions;

/// <summary>Prepares explicitly incomplete output while complete composition remains strict.</summary>
public static class DefinitionDraftArtifactComposer
{
    public static DefinitionDraftArtifactResult Compose(PreparationDefinition definition, string artifactId,
        AnswerSnapshot answers, CancellationToken cancellationToken = default)
    {
        var completions = new List<DefinitionDraftCompletion>();
        DefinitionArtifactResult result = DefinitionArtifactComposer.ComposeCore(definition, artifactId, answers, draft: true, completions, cancellationToken);
        return new(result.Artifact, result.Diagnostics, result.Succeeded ? completions : []);
    }

    public static DefinitionDraftBundleResult ComposeBundle(PreparationDefinition definition,
        IEnumerable<string> artifactIds, AnswerSnapshot answers, CancellationToken cancellationToken = default)
        => ComposeBundleCore(definition, artifactIds, answers, activeOnly: false, cancellationToken);

    /// <summary>Prepares only destinations eligible for the current admitted context.</summary>
    public static DefinitionDraftBundleResult ComposeActiveBundle(PreparationDefinition definition, AnswerSnapshot answers,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return ComposeBundleCore(definition, definition.Artifacts.Select(artifact => artifact.Id), answers, activeOnly: true, cancellationToken);
    }

    private static DefinitionDraftBundleResult ComposeBundleCore(PreparationDefinition definition,
        IEnumerable<string> artifactIds, AnswerSnapshot answers, bool activeOnly, CancellationToken cancellationToken)
    {
        (_, IReadOnlyList<DefinitionArtifact> artifacts, IReadOnlyList<DefinitionDiagnostic> diagnostics,
            IReadOnlyList<DefinitionDraftCompletion> completions) = DefinitionImportWork.CompleteSynchronously(
            DefinitionPreparationSession.PreparePartsAsync(definition, artifactIds, answers, draft: true,
                activeOnly, null, cancellationToken));
        return new(artifacts, diagnostics, completions);
    }
}
