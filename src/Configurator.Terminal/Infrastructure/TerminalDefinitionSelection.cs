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
    internal async Task<Definition> LoadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (EnvSchemaDialect is not null)
            throw new InvalidOperationException("definition-format");
        if (FamilyId is null)
            return await ReadDefinitionAsync(Path, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        string[] paths = Directory.EnumerateFiles(Path)
            .Where(path => System.IO.Path.GetExtension(path).ToLowerInvariant() is ".json" or ".yaml" or ".yml")
            .Take(4097).ToArray();
        if (paths.Length > 4096)
            throw new InvalidOperationException("registry-limit");
        var definitions = new List<Definition>(paths.Length);
        foreach (string path in paths)
            definitions.Add(await ReadDefinitionAsync(path, cancellationToken).ConfigureAwait(continueOnCapturedContext: false));
        cancellationToken.ThrowIfCancellationRequested();
        return new DefinitionRegistry(definitions)
            .Resolve(FamilyId.Value, ApplicationVersion);
    }

    private static async Task<Definition> ReadDefinitionAsync(string path, CancellationToken cancellationToken)
    {
        using BoundedFileInput input = await BoundedFileInput.ReadAsync(path, 4 * 1024 * 1024, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
        cancellationToken.ThrowIfCancellationRequested();
        Definition definition = System.IO.Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".json" => DefinitionSourceCodec.ParseJson(input.Bytes),
            ".yaml" or ".yml" => DefinitionSourceCodec.ParseYaml(input.Bytes),
            _ => throw new InvalidOperationException("definition-format")
        };
        cancellationToken.ThrowIfCancellationRequested();
        return definition;
    }

    internal async Task<EnvSchemaWorkspaceOutcome> OpenSchemaAsync(EnvSchemaWorkspaceAdmission admission,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (EnvSchemaDialect is not { } dialect || FamilyId is not null ||
            !Path.EndsWith(".env.schema", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("definition-format");
        using BoundedFileInput input = await BoundedFileInput.ReadAsync(
            Path, CompositionLimits.DefaultAggregateSourceBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        cancellationToken.ThrowIfCancellationRequested();
        return admission.Open(input.Bytes, dialect, DefinitionSessionPrivacy.NativeComplete,
            DefinitionProfile.Capabilities.ToHashSet(StringComparer.Ordinal), cancellationToken);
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
