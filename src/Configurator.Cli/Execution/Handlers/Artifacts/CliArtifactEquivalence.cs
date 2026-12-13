using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;
using Configurator.Core.Dotenv;

namespace Configurator.Cli.Execution.Handlers;

internal static class CliArtifactEquivalence
{
    internal static async Task<bool> MatchesInputAsync(CliExecution invocation, string path,
        ArtifactDefinition artifact, ReadOnlyMemory<byte> expected, CancellationToken cancellationToken)
    {
        using CliInputBuffer candidate = await CliIoOperations.ReadAsync(invocation, path, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        return await EquivalentAsync(artifact, source: candidate.Bytes, expected: expected, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task<bool> EquivalentAsync(ArtifactDefinition artifact, ReadOnlyMemory<byte> source,
        ReadOnlyMemory<byte> expected, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string format = artifact.Format.ToToken();
        if (format == "markdown") return source.Span.SequenceEqual(expected.Span);
        if (format == "dotenv")
            return EquivalentEnvironment(artifact, source: source, expected: expected, cancellationToken);
        if (format == "json")
            return EquivalentJson(source: source, expected: expected);

        var compiler = new CompositionCompiler();
        CompositionSource candidateSource = format == "yaml"
            ? new CompositionYamlSource(source) : new CompositionJsonSource(source);
        CompositionSource referenceSource = format == "yaml"
            ? new CompositionYamlSource(expected) : new CompositionJsonSource(expected);
        CompositionResult candidateResult = await compiler.CompileAsync(candidateSource, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        CompositionResult referenceResult = await compiler.CompileAsync(referenceSource, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        if (!candidateResult.Succeeded || !referenceResult.Succeeded) throw new JsonException();
        return JsonElement.DeepEquals(element1: candidateResult.Artifact!.Value, element2: referenceResult.Artifact!.Value);
    }

    private static bool EquivalentEnvironment(ArtifactDefinition artifact, ReadOnlyMemory<byte> source,
        ReadOnlyMemory<byte> expected, CancellationToken cancellationToken)
    {
        EnvironmentDestinationDialect dialect = artifact.EnvironmentDialect ?? EnvironmentDestinationDialect.DockerRun;
        DotenvParseResult candidate = DotenvCodec.Parse(source, dialect, cancellationToken: cancellationToken);
        DotenvParseResult reference = DotenvCodec.Parse(expected, dialect, cancellationToken: cancellationToken);
        if (!candidate.Succeeded || !reference.Succeeded) throw new JsonException();
        return candidate.Document!.Entries
            .OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => (entry.Key, entry.Value))
            .SequenceEqual(reference.Document!.Entries.OrderBy(entry => entry.Key, StringComparer.Ordinal)
                .Select(entry => (entry.Key, entry.Value)));
    }

    private static bool EquivalentJson(ReadOnlyMemory<byte> source, ReadOnlyMemory<byte> expected)
    {
        using JsonDocument candidate = JsonDocument.Parse(source, new JsonDocumentOptions { MaxDepth = 32 });
        using JsonDocument reference = JsonDocument.Parse(expected, new JsonDocumentOptions { MaxDepth = 32 });
        new JsonInputBudget().Check(candidate.RootElement);
        return JsonElement.DeepEquals(element1: candidate.RootElement, element2: reference.RootElement);
    }

    private sealed class JsonInputBudget
    {
        private int _nodes;
        private int _characters;

        internal void Check(JsonElement value)
        {
            if (++_nodes > 65_536) throw new JsonException();
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    CheckProperties(value);
                    break;
                case JsonValueKind.Array:
                    if (value.GetArrayLength() > 4096) throw new JsonException();
                    foreach (JsonElement child in value.EnumerateArray()) Check(child);
                    break;
                case JsonValueKind.String: Charge(value.GetString()!); break;
                default: Charge(value.GetRawText()); break;
            }
        }

        private void CheckProperties(JsonElement value)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty property in value.EnumerateObject())
            {
                if (!names.Add(property.Name) || names.Count > 4096) throw new JsonException();
                Charge(property.Name);
                Check(property.Value);
            }
        }

        private void Charge(string value)
        {
            _characters += value.Length;
            if (value.Length > 65_536 || _characters > 1024 * 1024) throw new JsonException();
        }
    }
}
