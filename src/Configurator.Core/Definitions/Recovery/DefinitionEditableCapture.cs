namespace Configurator.Core.Definitions;

using System.Text.Json;
using Configurator.Core.Dotenv;

/// <summary>Classifies all candidate routes before allowing edits, so aliases and controllers cannot be edited.</summary>
internal sealed class DefinitionEditableCapture(PreparationDefinition definition, CancellationToken cancellationToken)
{
    private readonly record struct Candidate
    {
        internal required string Key { get; init; }
        internal DefinitionPath? Path { get; init; }
        internal DefinitionNode? Schema { get; init; }
        internal required DefinitionEditableCoverageKind Kind { get; init; }
    }

    private readonly DefinitionEditableConditions _conditions = new(definition, cancellationToken);
    private readonly HashSet<DefinitionPath> _encodedPaths = [];
    private readonly List<Candidate> _candidates = [];
    internal List<DefinitionEditableCoverage> Coverage { get; } = [];
    internal Dictionary<string, (DefinitionNode Schema, JsonElement Binding)> Schemas { get; } = new(StringComparer.Ordinal);
    internal HashSet<DefinitionPath> Controllers => _conditions.Controllers;

    internal void Inspect(string artifactId, AnswerSnapshot answers)
    {
        ArtifactDefinition? artifact = definition.Artifacts.FirstOrDefault(item => item.Id == artifactId);
        if (artifact is null || artifact.Format != DefinitionArtifactFormat.Dotenv ||
            artifact.Projection.GetProperty("op").GetString() != "object") return;

        DefinitionValidationResult validation = DefinitionValidator.ValidateDraft(definition, answers, cancellationToken);
        if (validation.ConfigurationContext is { } context &&
            (!context.IsReady || !context.EligibleArtifactIds.Contains(artifactId, StringComparer.Ordinal))) return;

        _conditions.CollectDeployment(validation);
        var unknown = validation.UndecidedRoots
            .Concat(validation.Fields.Where(field => field.HasError).Select(field => field.Definition.Name))
            .ToHashSet(StringComparer.Ordinal);
        JsonElement projection = artifact.Projection;
        JsonElement members = projection.GetProperty("members");
        _conditions.CollectProjectionConditions(projection);
        if (artifact.HasExpressions && !_conditions.PublicGuard(projection)) return;
        bool? artifactActive = Active(projection, validation, unknown);
        foreach (JsonProperty member in members.EnumerateObject())
        {
            cancellationToken.ThrowIfCancellationRequested();
            _candidates.Add(Classify(member, artifact, validation, artifactActive, unknown));
        }
        ResolveCoverage(members);
    }

    private static bool? Active(JsonElement operation, DefinitionValidationResult validation, HashSet<string> unknown) =>
        operation.TryGetProperty("when", out JsonElement condition)
            ? DefinitionValidator.EvaluateCondition(condition, validation.Values, unknown,
                deferredLocations: validation.DeferredLocations, unresolvedLocations: validation.UndecidedLocations) : true;

    private Candidate Classify(JsonProperty member, ArtifactDefinition artifact,
        DefinitionValidationResult validation, bool? artifactActive, HashSet<string> unknown)
    {
        JsonElement operation = member.Value;
        string op = operation.GetProperty("op").GetString()!;
        // A non-invertible string is not an edit route. Do not query its
        // guard even to distinguish inactive from read-only coverage.
        if (op == "derive" || artifact.HasExpressions && !_conditions.PublicGuard(operation))
        {
            return new()
            {
                Key = member.Name,
                Kind = op == "derive" ? DefinitionEditableCoverageKind.ReadOnly : DefinitionEditableCoverageKind.Protected,
            };
        }
        DefinitionPath? path = null;
        DefinitionNode? schema = null;
        DefinitionEditableCoverageKind kind = op is "literal" or "omit"
            ? DefinitionEditableCoverageKind.ReadOnly : DefinitionEditableCoverageKind.Unsupported;
        if (op == "copy" && operation.GetProperty("reference").GetProperty("scope").GetString() == "root")
        {
            path = DefinitionPath.Parse(operation.GetProperty("reference").GetProperty("path").GetString()!);
            kind = ClassifyCopy(path, operation, artifact, validation, out schema);
        }
        kind = ApplyActivation(kind, artifactActive: artifactActive, active: Active(operation, validation, unknown));
        if (!DotenvCodec.IsEnvironmentKey(member.Name)) kind = DefinitionEditableCoverageKind.Unsupported;
        return new() { Key = member.Name, Path = path, Schema = schema, Kind = kind };
    }

    private static DefinitionEditableCoverageKind ApplyActivation(DefinitionEditableCoverageKind kind,
        bool? artifactActive, bool? active)
    {
        if (kind == DefinitionEditableCoverageKind.Protected) return kind;
        if (artifactActive is null || active is null) return DefinitionEditableCoverageKind.ConditionUnresolved;
        if (artifactActive == false || active == false) return DefinitionEditableCoverageKind.Inactive;
        return kind;
    }

    private DefinitionEditableCoverageKind ClassifyCopy(DefinitionPath path, JsonElement operation,
        ArtifactDefinition artifact, DefinitionValidationResult validation, out DefinitionNode? schema)
    {
        bool encoded = DotenvCompoundValue.IsEncoded(operation);
        if (encoded) _encodedPaths.Add(path);
        schema = DefinitionImportProjection.SourceNode(definition.Configuration, path, out _, out bool publicPath);
        if (!_conditions.Declared(path, encoded: encoded, out bool publicConditions) || schema is null || path.Segments.Count == 0)
            return DefinitionEditableCoverageKind.Unsupported;
        if (!publicPath || encoded && (!publicConditions || !PublicEncoding(schema, artifact, operation)))
            return DefinitionEditableCoverageKind.Protected;
        return ClassifyNode(path, schema, encoded, validation);
    }

    private bool PublicEncoding(DefinitionNode schema, ArtifactDefinition artifact, JsonElement operation) =>
        _conditions.PublicTree(schema) && _conditions.PublicGuard(artifact.Projection) && _conditions.PublicGuard(operation);

    private DefinitionEditableCoverageKind ClassifyNode(DefinitionPath path, DefinitionNode schema,
        bool encoded, DefinitionValidationResult validation)
    {
        if (!encoded && (schema.IsNullable || schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence))
            return DefinitionEditableCoverageKind.Unsupported;
        // Node facts come from the sole validator, including inherited activation and sensitivity.
        FieldDefinition field = definition.Fields.Single(item => item.Name == path.Segments[0]);
        DefinitionNodeState? state = validation.Nodes.FirstOrDefault(item => item.FieldId == field.Id.ToString()
            && item.RelativePath.SequenceEqual(path.Segments.Skip(1), StringComparer.Ordinal));
        return state is null || !state.IsActive ? DefinitionEditableCoverageKind.Inactive : DefinitionEditableCoverageKind.Editable;
    }

    private HashSet<DefinitionPath> FindAliases()
    {
        var aliases = new HashSet<DefinitionPath>();
        foreach (var group in _candidates.Where(item => item.Path is not null).GroupBy(item => item.Path!))
        {
            if (group.Skip(1).Any()) aliases.Add(group.Key);
            for (int length = 1; length < group.Key.Segments.Count; length++)
            {
                DefinitionPath ancestor = DefinitionPath.FromSegments(group.Key.Segments.Take(length));
                if (!_encodedPaths.Contains(ancestor)) continue;
                aliases.Add(ancestor);
                aliases.Add(group.Key);
            }
        }
        return aliases;
    }

    private void ResolveCoverage(JsonElement members)
    {
        var aliases = FindAliases();
        var collisions = _candidates.GroupBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in _candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var kind = candidate.Kind;
            if (kind != DefinitionEditableCoverageKind.Protected)
            {
                if (collisions.Contains(candidate.Key) || candidate.Path is { } source && aliases.Contains(source))
                    kind = DefinitionEditableCoverageKind.Ambiguous;
                else if (candidate.Path is { } path && Controllers.Any(path.Overlaps))
                    kind = DefinitionEditableCoverageKind.Controller;
            }
            Coverage.Add(new(candidate.Key, candidate.Path, kind));
            if (kind == DefinitionEditableCoverageKind.Editable)
                Schemas.Add(candidate.Key, (candidate.Schema!, members.GetProperty(candidate.Key)));
        }
    }
}
