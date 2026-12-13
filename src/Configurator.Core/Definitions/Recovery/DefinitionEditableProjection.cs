namespace Configurator.Core.Definitions;

using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Dotenv;

/// <summary>A captured, value-free subset of direct Environment mappings.</summary>
public sealed class DefinitionEditableProjection
{
    private readonly IReadOnlyDictionary<string, (DefinitionNode Schema, JsonElement Binding)> _schemas;

    private DefinitionEditableProjection(PreparationDefinition definition, string artifactId, long inputRevision,
        IEnumerable<DefinitionEditableCoverage> coverage,
        IReadOnlyDictionary<string, (DefinitionNode Schema, JsonElement Binding)> schemas,
        IEnumerable<DefinitionPath> controllers)
    {
        _preparation = definition;
        ArtifactId = artifactId;
        EnvironmentDialect = definition.Artifacts.FirstOrDefault(item => item.Id == artifactId)?.EnvironmentDialect;
        InputRevision = inputRevision;
        Coverage = Array.AsReadOnly(coverage.ToArray());
        Mappings = Array.AsReadOnly(Coverage.Where(item => item.Kind == DefinitionEditableCoverageKind.Editable)
            .Select(item => new DefinitionEditableMapping(item.Key, item.Path!)).ToArray());
        _schemas = schemas;
        Controllers = Array.AsReadOnly(controllers.OrderBy(path => path.ToPointer(), StringComparer.Ordinal).ToArray());
    }

    private readonly PreparationDefinition _preparation;
    public string ArtifactId { get; }
    public EnvironmentDestinationDialect? EnvironmentDialect { get; }
    public long InputRevision { get; }
    public IReadOnlyList<DefinitionEditableMapping> Mappings { get; }
    public IReadOnlyList<DefinitionEditableCoverage> Coverage { get; }
    public IReadOnlyList<DefinitionPath> Controllers { get; }
    public bool IsSupported => Mappings.Count != 0;

    /// <summary>Checks identity, revision and recomputed coverage. The workspace owner must also fence its own lifetime and consent.</summary>
    public bool IsCurrent(PreparationDefinition definition, AnswerSnapshot answers,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(answers);
        cancellationToken.ThrowIfCancellationRequested();
        return ReferenceEquals(objA: definition, objB: _preparation) && answers.InputRevision == InputRevision
            && Coverage.SequenceEqual(Capture(definition, ArtifactId, answers, cancellationToken).Coverage);
    }

    /// <summary>Converts only captured editable keys through their declared encoding and constraints.</summary>
    public bool TryConvertValue(string key, string text, out JsonElement value) =>
        TryConvertValue(key: key, text: text, new(CompositionLimits.Default), default, out value);

    /// <summary>Converts editable entries under one work limit; omitted results were invalid or outside the scope.</summary>
    public IReadOnlyDictionary<string, JsonElement> ConvertValues(IEnumerable<KeyValuePair<string, string>> entries,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var budget = new CompositionBudget(CompositionLimits.Default);
        foreach (var (key, text) in entries.Take(DotenvCodec.MaximumEntryCount))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryConvertValue(key: key, text: text, budget, cancellationToken, out JsonElement value))
                values.TryAdd(key, value);
        }
        return new System.Collections.ObjectModel.ReadOnlyDictionary<string, JsonElement>(values);
    }

    /// <summary>Formats the already scoped values for initial editable document rendering.</summary>
    public IReadOnlyDictionary<string, string> FormatValues(AnswerSnapshot answers, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(answers);
        if (answers.InputRevision != InputRevision) throw new InvalidOperationException("document-source-invalid");
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        var budget = new CompositionBudget(CompositionLimits.Default);
        try
        {
            foreach (DefinitionEditableMapping mapping in Mappings)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (schema, binding) = _schemas[mapping.Key];
                if (!DefinitionValidator.TryResolveReference(binding.GetProperty("reference"), answers.Values, null, out JsonElement value))
                    continue;
                string text;
                if (DotenvCompoundValue.IsEncoded(binding))
                {
                    if (!DefinitionValidator.ValueValid(schema, value))
                        throw new DefinitionException(DefinitionDiagnosticCodes.DotenvValue);
                    byte[] canonical = DefinitionJson.Canonicalize(value, budget, CompositionKeyPolicy.Exact);
                    try
                    {
                        using JsonDocument document = JsonDocument.Parse(canonical);
                        text = DotenvCompoundValue.Encode(binding, schema, document.RootElement, budget, cancellationToken);
                    }
                    finally { CryptographicOperations.ZeroMemory(canonical); }
                }
                else text = value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
                entries.Add(key: mapping.Key, value: text);
            }
        }
        catch (Exception exception) when (exception is DefinitionException or CompositionException or JsonException)
        {
            // Containment reason: Reject the dotenv projection as a whole if a source value cannot be encoded; do not return a partial mapping.
            throw new InvalidOperationException("document-source-invalid");
        }
        return new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(entries);
    }

    private bool TryConvertValue(string key, string text, CompositionBudget budget,
        CancellationToken cancellationToken, out JsonElement value)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(text);
        value = default;
        if (!_schemas.TryGetValue(key, out var item)) return false;
        try
        {
            JsonElement converted;
            if (DotenvCompoundValue.IsEncoded(item.Binding))
                converted = DotenvCompoundValue.Decode(item.Binding, item.Schema, text, budget, cancellationToken);
            else if (!DefinitionImport.TryDotenvValue(item.Schema, text, out converted)) return false;
            if (!DefinitionValidator.ValueValid(item.Schema, converted)) return false;
            value = converted;
            return true;
        }
        catch (Exception exception) when (exception is DefinitionException or CompositionException or JsonException
            or InvalidOperationException or System.Text.EncoderFallbackException)
        {
            // Containment reason: Leave the output value unset when editable dotenv text cannot be decoded into a valid field value.
            return false;
        }
    }

    public override string ToString() =>
        $"{nameof(DefinitionEditableProjection)}:Revision={InputRevision}:Mappings={Mappings.Count}:Coverage={Coverage.Count}";

    internal static DefinitionEditableProjection Capture(PreparationDefinition definition, string artifactId,
        AnswerSnapshot answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(artifactId);
        ArgumentNullException.ThrowIfNull(answers);
        cancellationToken.ThrowIfCancellationRequested();
        var capture = new DefinitionEditableCapture(definition, cancellationToken);
        capture.Inspect(artifactId, answers);
        return new(definition, artifactId, answers.InputRevision, capture.Coverage, capture.Schemas, capture.Controllers);
    }
}
