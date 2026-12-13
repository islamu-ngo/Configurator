namespace Configurator.Desktop.Contracts;

using Configurator.Core.Definitions;
using Configurator.Presentation;

/// <summary>Preparation captures these values on the owner thread. Only current results may update the panel.</summary>
internal interface IPublicationPanel
{
    bool IsBusy { get; }
    DefinitionFormModel? Form { get; }
    LocalEnvWorkspace? Local { get; }
    string? ArtifactId { get; }
    IReadOnlyList<string> SelectedArtifactIds { get; }
    string OutputDirectory { get; }
    string FileName { get; }
    DefinitionPreparationMetadata? Preparation { get; }
    bool IsCurrent(DefinitionFormModel? form);
    void ThrowIfDisposed();
    void PreparationChanged();
}
