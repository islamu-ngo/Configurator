namespace Configurator.Core.Artifacts;

using Configurator.Core.Definitions;

public static class DefinitionBundleComposer
{
    public static DefinitionBundleResult Compose(PreparationDefinition definition, IEnumerable<string> artifactIds,
        AnswerSnapshot answers, CancellationToken cancellationToken = default)
        => ComposeCore(definition, artifactIds, answers, ArtifactPreparationMode.SelectedComplete, cancellationToken);

    /// <summary>Composes declared active artifacts. Omitted artifacts are skipped; validation and output limits remain strict.</summary>
    public static DefinitionBundleResult ComposeActive(PreparationDefinition definition, AnswerSnapshot answers,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return ComposeCore(definition, definition.Artifacts.Select(item => item.Id), answers,
            ArtifactPreparationMode.ActiveComplete, cancellationToken);
    }

    private static DefinitionBundleResult ComposeCore(PreparationDefinition definition, IEnumerable<string> artifactIds,
        AnswerSnapshot answers, ArtifactPreparationMode mode, CancellationToken cancellationToken)
    {
        (_, IReadOnlyList<DefinitionArtifact> artifacts, IReadOnlyList<DefinitionDiagnostic> diagnostics, _) =
            DefinitionPreparationSession.PrepareParts(definition, artifactIds, answers, mode, cancellationToken);
        return new(artifacts, diagnostics);
    }
}
