using Configurator.Core.Definitions;

namespace Configurator.Cli.Parsing.Registration;

internal static class ArtifactCommands
{
    internal static CliFamilyDescriptor Descriptor { get; } = CliCommandRegistry.Family(
        "artifact",
        CliCommandRegistry.Operation<LocalCreateSettings>("create", static (s, e, token) =>
            PrepareAsync(s, new(s.Output, s.DryRun), e, token)),
        CliCommandRegistry.Operation<LocalInputSettings>("validate", static (s, e, token) =>
            PrepareAsync(s, null, e, token), supportsPaging: true),
        CliCommandRegistry.Operation<ArtifactDiffSettings>("diff", static (s, e, token) =>
            CliArtifactHandlers.ComposeAsync(new(Input(s)) { Baseline = s.Baseline! }, e, token)),
        CliCommandRegistry.Operation<LocalInputSettings>("coverage", static (s, e, token) =>
            PrepareAsync(s, null, e, token, coverageOnly: true)),
        CliCommandRegistry.Operation<ArtifactImportSettings>("import", static (s, e, token) =>
            CliArtifactHandlers.ComposeAsync(new(Input(s), new(s.Output, s.DryRun))
            {
                Revision = new(DefinitionFieldId.Parse(s.RevisionField!), s.ExpectedRevision!)
            }, e, token)),
        CliCommandRegistry.Operation<ArtifactInputSettings>("check-existing", static (s, e, token) =>
            CliArtifactHandlers.AssessAsync(Input(s), null, e, token), supportsPaging: true),
        CliCommandRegistry.Operation<ArtifactCompareSettings>("compare", static (s, e, token) =>
            CliArtifactHandlers.CompareAsync(Input(s), e, token), supportsPaging: true),
        CliCommandRegistry.Operation<ArtifactOutputSettings>("prefill", static (s, e, token) =>
            CliArtifactHandlers.AssessAsync(Input(s), new(s.Output, s.DryRun), e, token)),
        CliCommandRegistry.Operation<LocalBundleCheckSettings>("bundle-check", static (s, e, token) =>
            BundleAsync(s, null, draft: false, e, token), supportsPaging: true),
        CliCommandRegistry.Operation<BundleOutputSettings>("bundle-create", static (s, e, token) =>
            BundleAsync(s, new(s.Output, s.DryRun), s.Draft, e, token)));

    private static ArtifactInput Input(ArtifactCompareSettings settings) =>
        new()
        {
            Definition = settings.Definition!,
            Artifact = settings.Artifact!,
            Input = settings.Input!,
            Answers = settings.Answers,
            InputRevision = (settings as ArtifactInputSettings)?.InputRevision ?? "0",
            Format = (settings as ArtifactInputSettings)?.Format
        };

    private static Task<CliCommandResult> PrepareAsync<T>(T settings, ArtifactDestination? destination,
        CliExecution execution, CancellationToken token, bool coverageOnly = false) where T : ArtifactInputSettings, IEnvSchemaLocalSettings =>
        settings.SourceFormat is not null
            ? CliLocalPreparation.PrepareAsync(new()
            {
                Source = CliLocalBinding.Source(settings, settings.Definition),
                Input = settings.Input!,
                InputRevision = settings.InputRevision,
                Artifacts = [settings.Artifact!],
                Destination = destination
            }, execution, token)
            : CliArtifactHandlers.ComposeAsync(new(Input(settings), destination) { CoverageOnly = coverageOnly }, execution, token);

    private static Task<CliCommandResult> BundleAsync<T>(T settings, ArtifactDestination? destination, bool draft,
        CliExecution execution, CancellationToken token) where T : BundleInputSettings, IEnvSchemaLocalSettings =>
        settings.SourceFormat is not null
            ? CliLocalPreparation.PrepareAsync(new()
            {
                Source = CliLocalBinding.Source(settings, settings.Definition),
                Input = settings.Input!,
                InputRevision = settings.InputRevision,
                Artifacts = settings.Artifacts,
                Destination = destination,
                Bundle = true,
                Draft = draft
            }, execution, token)
            : CliArtifactBundleHandler.ExecuteAsync(new()
            {
                Definition = settings.Definition!,
                Artifacts = settings.Artifacts,
                Input = settings.Input!,
                InputRevision = settings.InputRevision,
                Destination = destination,
                Draft = draft
            }, execution, token);
}
