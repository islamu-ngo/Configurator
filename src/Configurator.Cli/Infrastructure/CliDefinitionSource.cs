namespace Configurator.Cli;

using System.Text.Json;
using Configurator.Artifacts.Composition;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

internal sealed record CliDefinitionSource(Definition Definition, ReadOnlyMemory<byte> Bytes, bool Yaml,
    AuthoringProjectInput? Project)
{
    internal static async ValueTask<CliDefinitionSource> LoadAsync(ICliAuthoringFiles files, int maximumBytes,
        string path, bool acceptRuntime, CancellationToken token)
    {
        using var input = await files.ReadAsync(path, maximumBytes, token).ConfigureAwait(continueOnCapturedContext: false);
        bool yaml = Path.GetExtension(path).ToLowerInvariant() is ".yaml" or ".yml";
        if (acceptRuntime && !yaml && IsRuntime(input.Bytes))
            return new(DefinitionCodec.ParseJson(input.Bytes), default, Yaml: false, null);
        token.ThrowIfCancellationRequested();
        var source = yaml ? DefinitionAuthoringCodec.ParseYaml(input.Bytes) : DefinitionAuthoringCodec.ParseJson(input.Bytes);
        if (source.Root.TryGetProperty("includes", out _) || source.Root.TryGetProperty("augment", out _))
        {
            if (files is not PublicDefinitionFiles native)
                throw new AuthoringProjectCaptureException(Core.Composition.CompositionFailureCode.UnsupportedFilesystem);
            var project = await native.OpenProjectAsync(path, input.Bytes, maximumBytes, token).ConfigureAwait(continueOnCapturedContext: false);
            return new(project.Definition, project.RootBytes, yaml, project);
        }
        return new(DefinitionAuthoringCompiler.Compile(source), input.Bytes.ToArray(), yaml, null);
    }

    internal async ValueTask RecheckAsync(ICliAuthoringFiles files, string source, int maximumBytes, CancellationToken token)
    {
        if (Project is not null)
            await Project.RecheckAsync(token).ConfigureAwait(continueOnCapturedContext: false);
        else
        {
            using var current = await files.ReadAsync(source, maximumBytes, token).ConfigureAwait(continueOnCapturedContext: false);
            if (!Bytes.Span.SequenceEqual(current.Bytes.Span))
                throw new DefinitionFileException("definition-source-changed");
        }
    }

    private static bool IsRuntime(ReadOnlyMemory<byte> bytes)
    {
        try
        {
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 64 });
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("schemaVersion", out _)
                && !document.RootElement.TryGetProperty("outputs", out _);
        }
        catch (JsonException) { return false; }
    }
}
