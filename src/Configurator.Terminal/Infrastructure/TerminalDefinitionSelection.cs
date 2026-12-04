namespace Configurator.Terminal;

using Configurator.Artifacts;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;
using Configurator.Core.Dotenv;
using Configurator.Presentation;

internal sealed record TerminalDefinitionSelection(
    string Path, Guid? FamilyId = null, string? ApplicationVersion = null,
    EnvironmentDestinationDialect? EnvSchemaDialect = null)
{
    internal Definition Load()
    {
        if (EnvSchemaDialect is not null)
            throw new InvalidOperationException("definition-format");
        if (FamilyId is null)
            return ReadDefinition(Path);
        string[] paths = Directory.EnumerateFiles(Path)
            .Where(path => System.IO.Path.GetExtension(path).ToLowerInvariant() is ".json" or ".yaml" or ".yml")
            .Take(4097).ToArray();
        if (paths.Length > 4096)
            throw new InvalidOperationException("registry-limit");
        return new DefinitionRegistry(paths.Select(ReadDefinition))
            .Resolve(FamilyId.Value, ApplicationVersion);
    }

    private static Definition ReadDefinition(string path)
    {
        using BoundedFileInput input = BoundedFileInput.ReadAsync(path, 4 * 1024 * 1024)
            .GetAwaiter().GetResult();
        return System.IO.Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".json" => DefinitionSourceCodec.ParseJson(input.Bytes),
            ".yaml" or ".yml" => DefinitionSourceCodec.ParseYaml(input.Bytes),
            _ => throw new InvalidOperationException("definition-format")
        };
    }

    internal EnvSchemaWorkspaceOutcome OpenSchema(EnvSchemaWorkspaceAdmission admission)
    {
        if (EnvSchemaDialect is not { } dialect || FamilyId is not null ||
            !Path.EndsWith(".env.schema", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("definition-format");
        using BoundedFileInput input = BoundedFileInput.ReadAsync(Path, CompositionLimits.DefaultAggregateSourceBytes)
            .GetAwaiter().GetResult();
        return admission.Open(input.Bytes, dialect, DefinitionSessionPrivacy.NativeComplete,
            DefinitionProfile.Capabilities.ToHashSet(StringComparer.Ordinal));
    }

    internal static bool TryParse(string[] arguments, out TerminalDefinitionSelection? selection)
    {
        selection = null;
        if (arguments is ["--definition", var schemaPath, "--format", "env-schema", "--dialect", var dialect] &&
            schemaPath.EndsWith(".env.schema", StringComparison.OrdinalIgnoreCase))
        {
            EnvironmentDestinationDialect? parsed = dialect switch
            {
                "compose" => EnvironmentDestinationDialect.Compose,
                "docker-run" => EnvironmentDestinationDialect.DockerRun,
                _ => null
            };
            if (parsed is null) return false;
            selection = new(schemaPath, EnvSchemaDialect: parsed);
            return true;
        }
        if (arguments is ["--definition", var path] && !string.IsNullOrWhiteSpace(path))
        {
            selection = new(path);
            return true;
        }
        if (arguments.Length is not (4 or 6)
            || arguments[0] != "--registry" || string.IsNullOrWhiteSpace(arguments[1])
            || arguments[2] != "--family" || !Guid.TryParse(arguments[3], out Guid family)
            || family == Guid.Empty
            || arguments.Length == 6 && (arguments[4] != "--app-version" || string.IsNullOrWhiteSpace(arguments[5])))
            return false;
        selection = new(arguments[1], family, arguments.Length == 6 ? arguments[5] : null);
        return true;
    }
}
