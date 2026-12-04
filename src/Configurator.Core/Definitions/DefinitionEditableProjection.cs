namespace Configurator.Core.Definitions;

using System.Text.Json;
using Configurator.Core.Dotenv;
using Configurator.Core.Environment;

/// <summary>A captured, value-free subset of direct Environment mappings.</summary>
public sealed class DefinitionEditableProjection
{
    private readonly IReadOnlyDictionary<string, DefinitionNode> _schemas;

    private DefinitionEditableProjection(Definition definition, string artifactId, long inputRevision,
        IEnumerable<DefinitionEditableCoverage> coverage, IReadOnlyDictionary<string, DefinitionNode> schemas,
        IEnumerable<DefinitionPath> controllers)
    {
        FamilyId = definition.FamilyId;
        DefinitionRevision = definition.Revision;
        DefinitionDigest = definition.Digest;
        ArtifactId = artifactId;
        EnvironmentDialect = definition.Artifacts.FirstOrDefault(item => item.Id == artifactId)?.EnvironmentDialect;
        InputRevision = inputRevision;
        Coverage = Array.AsReadOnly(coverage.ToArray());
        Mappings = Array.AsReadOnly(Coverage.Where(item => item.Kind == DefinitionEditableCoverageKind.Editable)
            .Select(item => new DefinitionEditableMapping(item.Key, item.Path!)).ToArray());
        _schemas = schemas;
        Controllers = Array.AsReadOnly(controllers.OrderBy(path => path.ToPointer(), StringComparer.Ordinal).ToArray());
    }

    public Guid FamilyId { get; }
    public long DefinitionRevision { get; }
    public ArtifactDigest DefinitionDigest { get; }
    public string ArtifactId { get; }
    public EnvironmentDestinationDialect? EnvironmentDialect { get; }
    public long InputRevision { get; }
    public IReadOnlyList<DefinitionEditableMapping> Mappings { get; }
    public IReadOnlyList<DefinitionEditableCoverage> Coverage { get; }
    public IReadOnlyList<DefinitionPath> Controllers { get; }
    public bool IsSupported => Mappings.Count != 0;

    /// <summary>Checks identity, revision and recomputed coverage. The workspace owner must also fence its own lifetime and consent.</summary>
    public bool IsCurrent(Definition definition, AnswerSnapshot answers,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(answers);
        cancellationToken.ThrowIfCancellationRequested();
        return definition.FamilyId == FamilyId && definition.Revision == DefinitionRevision
            && definition.Digest == DefinitionDigest && answers.InputRevision == InputRevision
            && Coverage.SequenceEqual(Capture(definition, ArtifactId, answers, cancellationToken).Coverage);
    }

    /// <summary>Converts only captured editable keys through the strict inverse scalar primitives and declared constraints.</summary>
    public bool TryConvertValue(string key, string text, out JsonElement value)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(text);
        value = default;
        if (!_schemas.TryGetValue(key, out DefinitionNode? schema)
            || !DefinitionImport.TryDotenvValue(schema, text, out JsonElement converted)
            || !DefinitionValidator.ValueValid(schema, converted)) return false;
        value = converted;
        return true;
    }

    public override string ToString() =>
        $"{nameof(DefinitionEditableProjection)}:Revision={InputRevision}:Mappings={Mappings.Count}:Coverage={Coverage.Count}";

    internal static DefinitionEditableProjection Capture(Definition definition, string artifactId,
        AnswerSnapshot answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(artifactId);
        ArgumentNullException.ThrowIfNull(answers);
        cancellationToken.ThrowIfCancellationRequested();
        var coverage = new List<DefinitionEditableCoverage>();
        var schemas = new Dictionary<string, DefinitionNode>(StringComparer.Ordinal);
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
        JsonElement projection = artifact.Projection;
        CollectProjectionConditions(projection);
        if (artifact.HasExpressions && !PublicGuard(projection)) return Result();
        bool? artifactActive = Active(projection);
        foreach (JsonProperty member in projection.GetProperty("members").EnumerateObject())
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
                schema = DefinitionImportProjection.SourceNode(definition.Configuration, path, out _, out bool publicPath);
                bool declared = true;
                DefinitionNode ancestor = definition.Configuration;
                foreach (string segment in path.Segments)
                {
                    CollectSchemaCondition(ancestor);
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
                    kind = !publicPath ? DefinitionEditableCoverageKind.Protected
                        : schema.IsNullable || schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence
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

        var aliases = candidates.Where(item => item.Path is not null)
            .GroupBy(item => item.Path!).Where(group => group.Count() > 1)
            .Select(group => group.Key).ToHashSet();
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
                    DefinitionImportProjection.IsPrefix(controller, path) || DefinitionImportProjection.IsPrefix(path, controller)))
                    kind = DefinitionEditableCoverageKind.Controller;
            }
            coverage.Add(new(candidate.Key, candidate.Path, kind));
            if (kind == DefinitionEditableCoverageKind.Editable) schemas.Add(candidate.Key, candidate.Schema!);
        }
        return Result();

        DefinitionEditableProjection Result() => new(definition, artifactId, answers.InputRevision, coverage, schemas, controllers);

        bool PublicGuard(JsonElement operation)
        {
            if (!operation.TryGetProperty("when", out var guard)) return true;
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
                    foreach (string segment in path.Segments)
                    {
                        if (!ancestor.Properties.TryGetValue(segment, out ancestor!)) return false;
                        foreach (var condition in DefinitionValidator.NodeConditions(ancestor)) pending.Enqueue(condition);
                    }
                }
            return true;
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
