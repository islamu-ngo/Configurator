namespace Configurator.Core.Definitions;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Dotenv;

internal static class DefinitionImportInput
{
    private static void CheckParseInput(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        if (bytes.IsEmpty || bytes.Length > CompositionLimits.DefaultAggregateSourceBytes)
            throw new DefinitionException(DefinitionDiagnosticCodes.InputInvalid);
        cancellationToken.ThrowIfCancellationRequested();
    }

    internal static JsonElement Parse(ArtifactDefinition artifact, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        CheckParseInput(bytes, cancellationToken);
        return artifact.Format == DefinitionArtifactFormat.Json
            ? FinishNormalization(NormalizeJson(bytes), cancellationToken)
            : ParseNonJson(artifact, bytes, cancellationToken);
    }

    internal static async ValueTask<JsonElement> ParseAsync(ArtifactDefinition artifact, ReadOnlyMemory<byte> bytes,
        DefinitionImportWork work, CancellationToken cancellationToken)
    {
        CheckParseInput(bytes, cancellationToken);
        if (artifact.Format != DefinitionArtifactFormat.Json) return ParseNonJson(artifact, bytes, cancellationToken);
        using JsonDocument parsed = OpenJson(bytes);
        byte[] normalized = work.CooperativeYield is { } cooperativeYield
            ? await DefinitionJson.CanonicalizeAsync(parsed.RootElement, cooperativeYield,
                keyPolicy: CompositionKeyPolicy.Exact, cancellationToken: cancellationToken).ConfigureAwait(continueOnCapturedContext: false)
            : DefinitionJson.Canonicalize(parsed.RootElement, keyPolicy: CompositionKeyPolicy.Exact);
        return FinishNormalization(normalized, cancellationToken);
    }

    private static JsonElement ParseNonJson(ArtifactDefinition artifact, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        if (artifact.Format == DefinitionArtifactFormat.Yaml)
            return FinishNormalization(CompositionNormalizer.WriteJson(CompositionYamlParser.Parse(bytes, CompositionLimits.Default,
                cancellationToken, keyPolicy: CompositionKeyPolicy.Exact), cancellationToken), cancellationToken);

        DotenvParseResult parsed = DotenvCodec.Parse(bytes, artifact.EnvironmentDialect!.Value,
            DotenvPurpose.EditableValues, cancellationToken);
        if (!parsed.Succeeded) throw new DefinitionException(DefinitionDiagnosticCodes.InputInvalid);
        var entries = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (DotenvEntry entry in parsed.Document!.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Value is null || !entries.TryAdd(entry.Key, JsonSerializer.SerializeToElement(entry.Value)))
                throw new DefinitionException(DefinitionDiagnosticCodes.InputInvalid);
        }
        return JsonSerializer.SerializeToElement(entries);
    }

    private static byte[] NormalizeJson(ReadOnlyMemory<byte> bytes)
    {
        using JsonDocument parsed = OpenJson(bytes);
        return DefinitionJson.Canonicalize(parsed.RootElement, keyPolicy: CompositionKeyPolicy.Exact);
    }

    private static JsonDocument OpenJson(ReadOnlyMemory<byte> bytes)
    {
        _ = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetCharCount(bytes.Span);
        return JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = CompositionLimits.DefaultNestingDepth });
    }

    private static JsonElement FinishNormalization(byte[] normalized, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using JsonDocument document = JsonDocument.Parse(normalized);
            return document.RootElement.Clone();
        }
        finally { CryptographicOperations.ZeroMemory(normalized); }
    }
}
