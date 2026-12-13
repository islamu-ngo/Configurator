namespace Configurator.Core.Definitions.Authoring;

using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Dotenv;

public sealed record EnvSchemaLoss(string Classification, string Code, int Count);
public sealed class EnvSchemaLocalOrigin
{
    internal EnvSchemaLocalOrigin(EnvironmentDestinationDialect dialect, ImmutableArray<EnvSchemaLoss> losses,
        int uninitializedManualInputs) => (Dialect, Losses, UninitializedManualInputs) = (dialect, losses, uninitializedManualInputs);

    public EnvironmentDestinationDialect Dialect { get; }
    public IReadOnlyList<EnvSchemaLoss> Losses { get; }
    public int UninitializedManualInputs { get; }
    public string Profile => "env-spec";
}

public sealed class EnvSchemaLocalPreparationResult
{
    internal EnvSchemaLocalPreparationResult(PreparationDefinition? definition, EnvSchemaLocalOrigin origin,
        ImmutableArray<string> diagnosticCodes) => (Definition, Origin, DiagnosticCodes) = (definition, origin, diagnosticCodes);

    public PreparationDefinition? Definition { get; }
    public EnvSchemaLocalOrigin Origin { get; }
    public IReadOnlyList<string> DiagnosticCodes { get; }
}

/// <summary>Admits one explicitly selected declaration source, never an envelope or an answer file.</summary>
public static class EnvSchemaLocalPreparation
{
    public static EnvSchemaLocalPreparationResult Admit(ReadOnlyMemory<byte> source,
        EnvironmentDestinationDialect dialect, IReadOnlySet<string> supportedCapabilities, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(supportedCapabilities);
        EnvSchemaImportResult parsed = EnvSchemaReader.Import(source,
            new(dialect, EnvSchemaUnsupportedPolicy.ManualSecret, EnvSchemaMetadata.Direct), cancellationToken);
        var origin = new EnvSchemaLocalOrigin(dialect,
            [.. parsed.Transformations.GroupBy(t => (t.Classification, t.Code))
                .OrderBy(g => g.Key.Classification, StringComparer.Ordinal).ThenBy(g => g.Key.Code, StringComparer.Ordinal)
                .Select(g => new EnvSchemaLoss(Classification: g.Key.Classification, Code: g.Key.Code, g.Count()))],
            parsed.Candidate?.Fields.Count(f => f.RequiresManualInput) ?? 0);
        if (parsed.Candidate is not { } candidate)
            return new(null, origin, [.. parsed.Diagnostics.Select(d => d.Code).Distinct(StringComparer.Ordinal)]);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            JsonObject configuration = JsonNode.Parse(candidate.Configuration.GetRawText())!.AsObject();
            DefinitionSchemaLowering.Lower(configuration, "/configuration", DefinitionSourceMap.Empty);
            JsonObject semantics = new()
            {
                ["locales"] = new JsonArray("ar", "en"),
                ["localization"] = new JsonObject
                {
                    ["defaultLocale"] = "en",
                    ["translations"] = new JsonObject { ["ar"] = new JsonObject { ["direction"] = "rtl" } }
                },
                ["configuration"] = configuration,
                ["artifacts"] = DefinitionOutputLowering.Lower(outputs: JsonNode.Parse(candidate.Outputs.GetRawText())!.AsObject(), configuration: configuration)
            };
            var admitted = DefinitionCodec.AdmitLoweredJson(JsonSerializer.SerializeToUtf8Bytes(semantics, CoreJsonContext.Default.JsonObject));
            cancellationToken.ThrowIfCancellationRequested();
            return admitted.RequiredCapabilities.Any(capability => !supportedCapabilities.Contains(capability))
                ? new(null, origin, ["consumer-capability-unsupported"]) : new(admitted, origin, []);
        }
        catch (DefinitionException ex) { return new(null, origin, [ex.Code]); }
    }
}
