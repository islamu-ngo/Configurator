namespace Configurator.Terminal.Operations;

internal sealed record TerminalPreparation(long InputRevision, int ArtifactCount,
    Configurator.Presentation.DefinitionOutputExportContext? ExportContext,
    Configurator.Presentation.LocalPreparationReceipt? LocalReceipt = null)
{
    public override string ToString() => $"{nameof(TerminalPreparation)}:Count={ArtifactCount}";
}
