namespace Configurator.Core.Artifacts;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;

/// <summary>Evaluates one admitted projection. Every operation yields before inspecting its condition.</summary>
internal sealed class ArtifactProjection
{
    private readonly PreparationDefinition _definition;
    private readonly ArtifactDefinition _artifact;
    private readonly bool _draft;
    private readonly List<DefinitionDraftCompletion> _completions;
    private readonly DefinitionValidationResult _validation;
    private readonly CancellationToken _cancellationToken;
    private readonly CompositionBudget _budget = new(CompositionLimits.Default);
    private readonly IReadOnlySet<string> _unknown;
    private readonly DefinitionExpressionBudget _expressions;
    private readonly CanonicalProjectionWriter _canonical;
    private readonly DraftProjectionWriter? _draftWriter;
    private int _operations;

    internal ArtifactProjection(PreparationDefinition definition, ArtifactDefinition artifact, bool draft,
        List<DefinitionDraftCompletion> completions, DefinitionValidationResult validation,
        DefinitionExpressionBudget expressionBudget, CancellationToken cancellationToken)
    {
        _expressions = expressionBudget;
        _definition = definition;
        _artifact = artifact;
        _draft = draft;
        _completions = completions;
        _validation = validation;
        _cancellationToken = cancellationToken;
        _unknown = validation.UndecidedRoots;
        _canonical = new CanonicalProjectionWriter(_budget, cancellationToken);
        if (draft) _draftWriter = new DraftProjectionWriter(artifact, validation, _budget, _canonical, cancellationToken);
    }

    private readonly record struct Item(JsonElement? Value, int? Index, DefinitionNode? Schema, string Path)
    {
        public override string ToString() => nameof(Item);
    }

    internal string UnresolvedField { get; private set; } = "";

    internal IEnumerator<ProjectionStep> Project(Utf8JsonWriter writer) =>
        Project(_artifact.Data.GetProperty("projection"), new Item(Value: null, Index: null, Schema: null, ""), new("", 1, null), writer);

    private IEnumerator<ProjectionStep> Project(JsonElement projection, Item item, ProjectionTarget target, Utf8JsonWriter writer)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (++_operations > CompositionLimits.DefaultParserEvents)
            throw new DefinitionException(DefinitionDiagnosticCodes.ProjectionLimit);
        yield return ProjectionStep.Checkpoint;
        if (!Matches(projection, item))
        {
            yield return ProjectionStep.Omitted;
            yield break;
        }

        string? operation = projection.GetProperty("op").GetString();
        if (operation is "derive" or "omit" or "index")
        {
            yield return WriteScalar(operation, projection, item, target, writer);
            yield break;
        }
        foreach (var step in ProjectChildren(operation, projection, item, target, writer))
            yield return step;
    }

    private IEnumerable<ProjectionStep> ProjectChildren(string? operation, JsonElement projection, Item item,
        ProjectionTarget target, Utf8JsonWriter writer) => operation switch
        {
            "literal" => WriteLiteral(projection, target, writer),
            "copy" => Copy(projection.GetProperty("reference"), item, target, writer),
            "object" => WriteObject(projection, item, target, writer),
            "list" => WriteList(projection, item, target, writer),
            "repeat" => Repeat(projection, item, target, writer),
            _ => throw new DefinitionException(DefinitionDiagnosticCodes.ProjectionOperation)
        };

    private bool Matches(JsonElement projection, Item item)
    {
        if (!projection.TryGetProperty("when", out JsonElement condition)) return true;
        bool? matches = DefinitionValidator.EvaluateCondition(condition, _validation.Values, _draft ? _unknown : null, item.Value,
            deferredLocations: _draft ? _validation.DeferredLocations : null,
            unresolvedLocations: _draft ? _validation.UndecidedLocations : null,
            itemLocation: item.Value is null ? null : DefinitionPath.Parse(item.Path), budget: _budget);
        if (matches is not null) return matches.Value;
        UnresolvedField = UnresolvedConditionField(condition, item);
        throw new DefinitionException(DefinitionDiagnosticCodes.DraftDependencyUnresolved);
    }

    private string UnresolvedConditionField(JsonElement condition, Item item)
    {
        string? unresolved = DefinitionValidator.References(condition).FirstOrDefault(_unknown.Contains);
        if (unresolved is null && item.Value is not null)
        {
            DefinitionPath location = DefinitionPath.Parse(item.Path);
            unresolved = location.Segments.Count > 0 ? location.Segments[0] : null;
        }
        return unresolved is null ? "" : FieldId(unresolved);
    }

    private string FieldId(string name) =>
        _validation.Fields.FirstOrDefault(field => field.Definition.Name == name)?.Id.ToString() ?? "";

    private ProjectionStep WriteScalar(string operation, JsonElement projection, Item item, ProjectionTarget target,
        Utf8JsonWriter writer)
    {
        if (operation == "omit") return ProjectionStep.Omitted;
        if (operation == "index")
        {
            _canonical.WriteName(writer, target.PropertyName);
            _budget.Node(target.Depth);
            writer.WriteNumberValue(item.Index!.Value);
            return ProjectionStep.Included;
        }
        var plan = _artifact.ExpressionAt(projection);
        foreach (DefinitionPath path in plan.References)
        {
            if (_validation.IsPathUndecided(path)) throw new DefinitionException(DefinitionDiagnosticCodes.DraftDependencyUnresolved);
            if (!_validation.TryGetEffectiveValue(path, out _)) return ProjectionStep.Omitted;
        }
        string derived = plan.Evaluate(path => _validation.TryGetEffectiveValue(path, out var value)
            ? value : throw new DefinitionException(DefinitionDiagnosticCodes.ExpressionUnavailable), _expressions);
        _canonical.WriteName(writer, target.PropertyName);
        writer.WriteStringValue(derived);
        return ProjectionStep.Included;
    }

    private IEnumerable<ProjectionStep> WriteLiteral(JsonElement projection, ProjectionTarget target, Utf8JsonWriter writer)
    {
        _canonical.WriteName(writer, target.PropertyName);
        foreach (var step in _canonical.Write(writer, projection.GetProperty("value"), target.Depth)) yield return step;
        yield return ProjectionStep.Included;
    }

    private IEnumerable<ProjectionStep> Copy(JsonElement reference, Item item, ProjectionTarget target, Utf8JsonWriter writer)
    {
        var selected = Select(reference, item.Schema, item.Path);
        CheckUnknown(selected.Path);
        bool present = DefinitionValidator.TryResolveReference(reference, _validation.Values, item.Value, out JsonElement value);
        if (_draftWriter is not null)
        {
            using var copy = _draftWriter.Copy(selected.Schema, present ? value : null, selected.Path, target,
                selected.SecretAncestor, writer, _completions);
            while (copy.MoveNext()) yield return copy.Current;
        }
        else if (!present) yield return ProjectionStep.Omitted;
        else
        {
            _canonical.WriteName(writer, target.PropertyName);
            foreach (var step in _canonical.Write(writer, value, target.Depth)) yield return step;
            yield return ProjectionStep.Included;
        }
    }

    private IEnumerable<ProjectionStep> WriteObject(JsonElement projection, Item item, ProjectionTarget target, Utf8JsonWriter writer)
    {
        _canonical.WriteName(writer, target.PropertyName);
        _budget.Node(target.Depth);
        JsonElement members = projection.GetProperty("members");
        writer.WriteStartObject();
        int count = 0;
        foreach (JsonProperty member in CanonicalProjectionWriter.OrderedMembers(members))
        {
            using var child = Project(member.Value, item, target.Property(member.Name), writer);
            while (child.MoveNext() && child.Current == ProjectionStep.Checkpoint) yield return ProjectionStep.Checkpoint;
            if (child.Current.IsIncluded() && ++count > CompositionLimits.DefaultMappingEntries)
                throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
        }
        writer.WriteEndObject();
        yield return ProjectionStep.Included;
    }

    private IEnumerable<ProjectionStep> WriteList(JsonElement projection, Item item, ProjectionTarget target, Utf8JsonWriter writer)
    {
        _canonical.WriteName(writer, target.PropertyName);
        _budget.Node(target.Depth);
        writer.WriteStartArray();
        int count = 0;
        foreach (JsonElement entry in projection.GetProperty("items").EnumerateArray())
        {
            using var child = Project(entry, item, target.Index(count), writer);
            while (child.MoveNext() && child.Current == ProjectionStep.Checkpoint) yield return ProjectionStep.Checkpoint;
            if (child.Current.IsIncluded() && ++count > CompositionLimits.DefaultSequenceEntries)
                throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
        }
        writer.WriteEndArray();
        yield return ProjectionStep.Included;
    }

    private IEnumerable<ProjectionStep> Repeat(JsonElement projection, Item item, ProjectionTarget target, Utf8JsonWriter writer)
    {
        JsonElement reference = projection.GetProperty("reference");
        var selected = Select(reference, item.Schema, item.Path);
        CheckUnknown(selected.Path);
        if (!DefinitionValidator.TryResolveReference(reference, _validation.Values, item.Value, out JsonElement source))
        {
            yield return ProjectionStep.Omitted;
            yield break;
        }
        if (source.ValueKind != JsonValueKind.Array) throw new DefinitionException(DefinitionDiagnosticCodes.RepeatSource);
        _canonical.WriteName(writer, target.PropertyName);
        _budget.Node(target.Depth);
        writer.WriteStartArray();
        int position = 0;
        int count = 0;
        JsonElement itemProjection = projection.GetProperty("item");
        foreach (JsonElement entry in source.EnumerateArray())
        {
            int itemIndex = position++;
            var row = new Item(entry, itemIndex, selected.Schema.Items,
                selected.Path + "/" + itemIndex.ToString(CultureInfo.InvariantCulture));
            using var child = Project(itemProjection, row, target.Index(count), writer);
            while (child.MoveNext() && child.Current == ProjectionStep.Checkpoint) yield return ProjectionStep.Checkpoint;
            if (child.Current.IsIncluded() && ++count > CompositionLimits.DefaultSequenceEntries)
                throw new DefinitionException(DefinitionDiagnosticCodes.DocumentLimit);
        }
        writer.WriteEndArray();
        yield return ProjectionStep.Included;
    }

    private (DefinitionNode Schema, string Path, bool SecretAncestor) Select(JsonElement reference,
        DefinitionNode? itemSchema, string itemPath)
    {
        bool relative = reference.GetProperty("scope").GetString() == "item";
        DefinitionNode schema = relative ? itemSchema! : _definition.Configuration;
        bool secret = false;
        if (relative)
        {
            DefinitionNode ancestor = _definition.Configuration;
            foreach (string segment in DefinitionPath.Parse(itemPath).Segments)
            {
                secret |= FieldDefinition.SensitivityOf(ancestor) == FieldSensitivity.Secret;
                ancestor = ancestor.Type == DefinitionNodeType.Mapping ? ancestor.Properties[segment] : ancestor.Items!;
            }
        }
        DefinitionPath path = DefinitionPath.Parse(reference.GetProperty("path").GetString()!);
        foreach (string segment in path.Segments)
        {
            secret |= FieldDefinition.SensitivityOf(schema) == FieldSensitivity.Secret;
            schema = schema.Type == DefinitionNodeType.Mapping ? schema.Properties[segment] : schema.Items!;
        }
        return (schema, (relative ? itemPath : "") + path.ToPointer(), secret);
    }

    private void CheckUnknown(string sourcePath)
    {
        if (!_draft) return;
        DefinitionPath path = DefinitionPath.Parse(sourcePath);
        string? unresolved = path.Segments.Count == 0 ? _validation.UnresolvedFields.FirstOrDefault()
            : _validation.UnresolvedFields.Contains(path.Segments[0]) ? path.Segments[0] : null;
        // A nested undecided value blocks only copies that read it or contain it.
        unresolved ??= _validation.UnresolvedLocations.FirstOrDefault(location =>
            location.Overlaps(path))
            ?.Segments[0];
        if (unresolved is null) return;
        UnresolvedField = FieldId(unresolved);
        throw new DefinitionException(DefinitionDiagnosticCodes.DraftDependencyUnresolved);
    }
}
