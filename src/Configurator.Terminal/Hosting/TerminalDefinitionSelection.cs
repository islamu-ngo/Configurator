namespace Configurator.Terminal.Hosting;

using Configurator.Artifacts;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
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
            .Where(path => SourceFormat(path) is not null)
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

    private enum DefinitionFormat { Json, Yaml }

    private static DefinitionFormat? SourceFormat(string path)
    {
        string extension = System.IO.Path.GetExtension(path);
        if (extension.Equals(".json", StringComparison.OrdinalIgnoreCase)) return DefinitionFormat.Json;
        if (extension.Equals(".yaml", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".yml", StringComparison.OrdinalIgnoreCase)) return DefinitionFormat.Yaml;
        return null;
    }

    private static async Task<Definition> ReadDefinitionAsync(string path, CancellationToken cancellationToken)
    {
        using BoundedFileInput input = await BoundedFileInput.ReadAsync(path, 4 * 1024 * 1024, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
        cancellationToken.ThrowIfCancellationRequested();
        Definition definition = SourceFormat(path) switch
        {
            DefinitionFormat.Json => DefinitionSourceCodec.ParseJson(input.Bytes),
            DefinitionFormat.Yaml => DefinitionSourceCodec.ParseYaml(input.Bytes),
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
        return TryParseRegistry(arguments, out selection);
    }

    private static bool TryParseRegistry(string[] arguments, out TerminalDefinitionSelection? selection)
    {
        selection = null;
        if (arguments.Length is not (4 or 6) || arguments is not ["--registry", var registry, "--family", var id, ..]
            || string.IsNullOrWhiteSpace(registry) || !Guid.TryParse(id, out Guid family) || family == Guid.Empty)
            return false;
        if (arguments.Length == 4)
        {
            selection = new(registry, family);
            return true;
        }
        if (arguments is not [_, _, _, _, "--app-version", var version] || string.IsNullOrWhiteSpace(version))
            return false;
        selection = new(registry, family, version);
        return true;
    }
}
