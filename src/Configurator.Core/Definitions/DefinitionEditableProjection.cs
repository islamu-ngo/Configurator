namespace Configurator.Core.Definitions;

using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Dotenv;
using Configurator.Core.Environment;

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
        var coverage = new List<DefinitionEditableCoverage>();
        var schemas = new Dictionary<string, (DefinitionNode Schema, JsonElement Binding)>(StringComparer.Ordinal);
        var controllers = new HashSet<DefinitionPath>();
        ArtifactDefinition? artifact = definition.Artifacts.FirstOrDefault(item => item.Id == artifactId);
        if (artifact is null || artifact.Format != DefinitionArtifactFormat.Dotenv ||
            artifact.Projection.GetProperty("op").GetString() != "object") return Result();

        DefinitionValidationResult validation = DefinitionValidator.ValidateDraft(definition, answers, cancellationToken);
        if (validation.ConfigurationContext is { } context &&
            (!context.IsReady || !context.EligibleArtifactIds.Contains(artifactId, StringComparer.Ordinal))) return Result();
        if (validation.ConfigurationContext is not null && definition.Deployment is { } deployment)
        {
            controllers.Add(DefinitionPath.Parse(deployment.RecipePointer));
            controllers.Add(DefinitionPath.Parse(deployment.ScopePointer));
            if (deployment.When is { } condition) CollectReferences(condition);
        }
        var unknown = validation.UndecidedRoots
            .Concat(validation.Fields.Where(field => field.HasError).Select(field => field.Definition.Name))
            .ToHashSet(StringComparer.Ordinal);
        var candidates = new List<(string Key, DefinitionPath? Path, DefinitionNode? Schema,
            DefinitionEditableCoverageKind Kind)>();
        var encodedPaths = new HashSet<DefinitionPath>();
        var sensitivity = new Dictionary<DefinitionNode, bool>(ReferenceEqualityComparer.Instance);
        JsonElement projection = artifact.Projection;
        JsonElement members = projection.GetProperty("members");
        CollectProjectionConditions(projection);
        if (artifact.HasExpressions && !PublicGuard(projection)) return Result();
        bool? artifactActive = Active(projection);
        foreach (JsonProperty member in members.EnumerateObject())
        {
            cancellationToken.ThrowIfCancellationRequested();
            JsonElement operation = member.Value;
            string op = operation.GetProperty("op").GetString()!;
            // A non-invertible string is not an edit route. Do not query its
            // guard even to distinguish inactive from read-only coverage.
            if (op == "derive" || artifact.HasExpressions && !PublicGuard(operation))
            {
                candidates.Add((member.Name, null, null, op == "derive"
                    ? DefinitionEditableCoverageKind.ReadOnly : DefinitionEditableCoverageKind.Protected));
                continue;
            }
            DefinitionPath? path = null;
            DefinitionNode? schema = null;
            DefinitionEditableCoverageKind kind = op is "literal" or "omit"
                ? DefinitionEditableCoverageKind.ReadOnly : DefinitionEditableCoverageKind.Unsupported;
            if (op == "copy" && operation.GetProperty("reference").GetProperty("scope").GetString() == "root")
            {
                path = DefinitionPath.Parse(operation.GetProperty("reference").GetProperty("path").GetString()!);
                if (DotenvCompoundValue.IsEncoded(operation)) encodedPaths.Add(path);
                schema = DefinitionImportProjection.SourceNode(definition.Configuration, path, out _, out bool publicPath);
                bool declared = true;
                bool encoded = DotenvCompoundValue.IsEncoded(operation);
                bool publicConditions = true;
                DefinitionNode ancestor = definition.Configuration;
                foreach (string segment in path.Segments)
                {
                    CollectSchemaCondition(ancestor);
                    if (encoded) publicConditions &= DefinitionValidator.NodeConditions(ancestor).All(PublicCondition);
                    if (ancestor.Variants.Count != 0 || ancestor.Type != DefinitionNodeType.Mapping ||
                        !ancestor.Properties.TryGetValue(segment, out DefinitionNode? child))
                    {
                        declared = false;
                        break;
                    }
                    ancestor = child;
                }
                if (declared) CollectSchemaCondition(ancestor);
                if (schema is not null && declared && path.Segments.Count != 0)
                {
                    kind = !publicPath || encoded && (!publicConditions || !PublicTree(schema) ||
                        !PublicGuard(projection) || !PublicGuard(operation))
                        ? DefinitionEditableCoverageKind.Protected
                        : !encoded && (schema.IsNullable || schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)
                            ? DefinitionEditableCoverageKind.Unsupported : DefinitionEditableCoverageKind.Editable;
                    // Node facts come from the sole validator, including inherited activation and sensitivity.
                    if (kind == DefinitionEditableCoverageKind.Editable)
                    {
                        FieldDefinition field = definition.Fields.Single(item => item.Name == path.Segments[0]);
                        DefinitionNodeState? state = validation.Nodes.FirstOrDefault(item => item.FieldId == field.Id
                            && item.RelativePath.SequenceEqual(path.Segments.Skip(1), StringComparer.Ordinal));
                        if (state is null || !state.IsActive)
                            kind = DefinitionEditableCoverageKind.Inactive;
                    }
                }
            }
            bool? active = Active(operation);
            if (kind != DefinitionEditableCoverageKind.Protected)
            {
                if (artifactActive is null || active is null) kind = DefinitionEditableCoverageKind.ConditionUnresolved;
                else if (artifactActive == false || active == false) kind = DefinitionEditableCoverageKind.Inactive;
            }
            if (!DotenvCodec.IsEnvironmentKey(member.Name)) kind = DefinitionEditableCoverageKind.Unsupported;
            candidates.Add((member.Name, path, schema, kind));
        }

        var aliases = new HashSet<DefinitionPath>();
        foreach (var group in candidates.Where(item => item.Path is not null).GroupBy(item => item.Path!))
        {
            if (group.Skip(1).Any()) aliases.Add(group.Key);
            for (int length = 1; length < group.Key.Segments.Count; length++)
            {
                DefinitionPath ancestor = DefinitionPath.FromSegments(group.Key.Segments.Take(length));
                if (!encodedPaths.Contains(ancestor)) continue;
                aliases.Add(ancestor);
                aliases.Add(group.Key);
            }
        }
        var collisions = candidates.GroupBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var kind = candidate.Kind;
            if (kind != DefinitionEditableCoverageKind.Protected)
            {
                if (collisions.Contains(candidate.Key) || candidate.Path is { } source && aliases.Contains(source))
                    kind = DefinitionEditableCoverageKind.Ambiguous;
                else if (candidate.Path is { } path && controllers.Any(controller =>
                    DefinitionImportProjection.IsPrefix(prefix: controller, path: path) || DefinitionImportProjection.IsPrefix(prefix: path, path: controller)))
                    kind = DefinitionEditableCoverageKind.Controller;
            }
            coverage.Add(new(candidate.Key, candidate.Path, kind));
            if (kind == DefinitionEditableCoverageKind.Editable)
                schemas.Add(candidate.Key, (candidate.Schema!, members.GetProperty(candidate.Key)));
        }
        return Result();

        DefinitionEditableProjection Result() => new(definition, artifactId, answers.InputRevision, coverage, schemas, controllers);

        bool PublicGuard(JsonElement operation) =>
            !operation.TryGetProperty("when", out var guard) || PublicCondition(guard);

        bool PublicCondition(JsonElement guard)
        {
            var pending = new Queue<JsonElement>();
            var checkedPaths = new HashSet<DefinitionPath>();
            pending.Enqueue(guard);
            while (pending.TryDequeue(out var predicate))
                foreach (var reference in DefinitionValidator.EnumerateConditionReferences(predicate))
                {
                    if (!reference.GetProperty("scope").ValueEquals("root")) return false;
                    var path = DefinitionPath.Parse(reference.GetProperty("path").GetString()!);
                    if (!checkedPaths.Add(path)) continue;
                    var node = DefinitionImportProjection.SourceNode(definition.Configuration, path, out _, out bool publicPath);
                    if (!publicPath || node is null || node.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)
                        return false;
                    var ancestor = definition.Configuration;
                    foreach (var condition in DefinitionValidator.NodeConditions(ancestor)) pending.Enqueue(condition);
                    foreach (string segment in path.Segments)
                    {
                        if (!ancestor.Properties.TryGetValue(segment, out ancestor!)) return false;
                        foreach (var condition in DefinitionValidator.NodeConditions(ancestor)) pending.Enqueue(condition);
                    }
                }
            return true;
        }

        bool PublicTree(DefinitionNode node)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (sensitivity.TryGetValue(node, out bool isPublic)) return isPublic;
            isPublic = FieldDefinition.SensitivityOf(node) == FieldSensitivity.Public &&
                DefinitionValidator.NodeConditions(node).All(PublicCondition) &&
                node.Properties.Values.All(PublicTree) && node.Variants.All(PublicTree) &&
                (node.Items is null || PublicTree(node.Items)) &&
                (node.AdditionalProperties is null || PublicTree(node.AdditionalProperties));
            sensitivity.Add(node, isPublic);
            return isPublic;
        }

        bool? Active(JsonElement operation) => operation.TryGetProperty("when", out JsonElement condition)
            ? DefinitionValidator.EvaluateCondition(condition, validation.Values, unknown,
                deferredLocations: validation.DeferredLocations, unresolvedLocations: validation.UndecidedLocations) : true;

        void CollectSchemaCondition(DefinitionNode node)
        {
            foreach (JsonElement condition in DefinitionValidator.NodeConditions(node)) CollectReferences(condition);
        }

        void CollectProjectionConditions(JsonElement operation)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (operation.TryGetProperty("when", out JsonElement condition)) CollectReferences(condition);
            switch (operation.GetProperty("op").GetString())
            {
                case "object":
                    foreach (JsonProperty member in operation.GetProperty("members").EnumerateObject())
                        CollectProjectionConditions(member.Value);
                    break;
                case "list":
                    foreach (JsonElement item in operation.GetProperty("items").EnumerateArray())
                        CollectProjectionConditions(item);
                    break;
                case "repeat": CollectProjectionConditions(operation.GetProperty("item")); break;
            }
        }

        void CollectReferences(JsonElement condition)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var reference in DefinitionValidator.EnumerateConditionReferences(condition))
            {
                if (!reference.GetProperty("scope").ValueEquals("root")) continue;
                DefinitionPath path = DefinitionPath.Parse(reference.GetProperty("path").GetString()!);
                if (!controllers.Add(path)) continue;
                // A controller's own applicability can change the captured scope too.
                for (int count = 0; count <= path.Segments.Count; count++)
                {
                    DefinitionNode? node = DefinitionImportProjection.SourceNode(definition.Configuration,
                        DefinitionPath.FromSegments(path.Segments.Take(count)), out _, out _);
                    if (node is not null) CollectSchemaCondition(node);
                }
            }
        }
    }
}
