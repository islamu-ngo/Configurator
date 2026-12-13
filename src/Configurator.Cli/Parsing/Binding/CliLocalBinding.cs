using Configurator.Core.Dotenv;

namespace Configurator.Cli.Parsing.Binding;

internal static class CliLocalBinding
{
    internal static LocalSource Source(IEnvSchemaLocalSettings settings, string? path) =>
        new(path, settings.EnvironmentDialect == "compose"
            ? EnvironmentDestinationDialect.Compose : EnvironmentDestinationDialect.DockerRun);

    internal static bool IsValid(IEnvSchemaLocalSettings settings) =>
        settings is not LocalCheckSettings { Root: not null } and not LocalCheckSettings { Against: not null }
            and not DefinitionAnswerSchemaSettings { Tag: not null }
            and not ArtifactInputSettings { Answers: not null }
            and not ArtifactInputSettings { Format: not (null or "dotenv") }
            and not ICliPageSettings { ExpectedDetailDigest: not null };
}
