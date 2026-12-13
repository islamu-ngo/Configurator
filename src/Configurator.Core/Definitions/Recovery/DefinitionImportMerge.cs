namespace Configurator.Core.Definitions;

using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>Stages assignments privately, then checks the validated candidate before admitting any answers.</summary>
internal sealed class DefinitionImportMerge(PreparationDefinition definition, DefinitionImportEvidence evidence,
    AnswerSnapshot current, IReadOnlySet<DefinitionFieldId>? replaceableDefaults)
{
    internal enum Effect { Visit, Snapshot, Validate, Compare }

    internal readonly record struct Step(Effect Effect, JsonElement Supplied = default, JsonElement Effective = default);

    private readonly HashSet<string> _imported = new(StringComparer.Ordinal);
    private readonly Dictionary<DefinitionPath, JsonElement> _assignments = [];
    internal Dictionary<string, JsonElement> Values { get; private set; } = null!;
    internal AnswerSnapshot Candidate { get; set; } = null!;
    internal DefinitionValidationResult Validation { get; set; } = null!;
    internal bool Retained { get; set; }
    internal DefinitionImportResult Result { get; private set; } = null!;

    internal IEnumerator<Step> Steps(CancellationToken cancellationToken)
    {
        Values = current.Values.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
        foreach (var step in CollectAssignments()) yield return step;
        foreach ((DefinitionPath path, JsonElement answer) in _assignments.OrderBy(item => item.Key.ToPointer(), StringComparer.Ordinal))
        {
            yield return new(Effect.Visit);
            string field = path.Segments[0];
            _imported.Add(field);
            FieldDefinition? descriptor = definition.Fields.FirstOrDefault(item => item.Name == field);
            foreach (var step in CheckOmissions(path, answer)) yield return step;
            if (Result is not null) yield break;
            DefinitionPath? conflict = ApplyAssignment(path, answer, descriptor);
            if (conflict is not null)
            {
                Result = DefinitionImport.Conflict(definition, conflict);
                yield break;
            }
        }
        yield return new(Effect.Snapshot);
        yield return new(Effect.Validate);
        if (ValidationFailure() is { } failure)
        {
            Result = failure;
            yield break;
        }
        foreach (var step in VerifyRetention(cancellationToken)) yield return step;
    }

    private IEnumerable<Step> CollectAssignments()
    {
        foreach (DefinitionPath path in evidence.Assignments)
        {
            yield return new(Effect.Visit);
            if (!evidence.TryValue(path, out JsonElement value)) continue;
            if (path.Segments.Count == 0)
                foreach (JsonProperty member in value.EnumerateObject())
                    _assignments.Add(DefinitionPath.FromSegments([member.Name]), member.Value);
            else _assignments.Add(path, value);
        }
    }

    private IEnumerable<Step> CheckOmissions(DefinitionPath path, JsonElement answer)
    {
        foreach (DefinitionPath omitted in current.Omitted)
        {
            yield return new(Effect.Visit);
            if (omitted.IsPrefixOf(path))
            {
                Result = DefinitionImport.Conflict(definition, path);
                yield break;
            }
            if (path.IsPrefixOf(omitted) && TrySelect(answer, omitted, path.Segments.Count, out _))
            {
                Result = DefinitionImport.Conflict(definition, omitted);
                yield break;
            }
        }
    }

    private DefinitionPath? ApplyAssignment(DefinitionPath path, JsonElement answer, FieldDefinition? descriptor)
    {
        bool replaceable = descriptor is not null && replaceableDefaults?.Contains(descriptor.Id) == true;
        return path.Segments.Count == 1
            ? SetField(path, answer, descriptor, replaceable)
            : SetMember(path, answer, descriptor, replaceable);
    }

    private DefinitionPath? SetField(DefinitionPath path, JsonElement answer, FieldDefinition? descriptor, bool replaceable)
    {
        string field = path.Segments[0];
        if (Values.TryGetValue(field, out JsonElement previous) &&
            !JsonElement.DeepEquals(element1: previous, element2: answer) && !replaceable)
        {
            return descriptor is not null
                && previous.ValueKind == JsonValueKind.Object
                && answer.ValueKind == JsonValueKind.Object
                ? FirstDifferingDeclaredPath(descriptor.Node, path, previous: previous, answer: answer)
                : path;
        }
        Values[field] = answer;
        return null;
    }

    private DefinitionPath? SetMember(DefinitionPath path, JsonElement answer, FieldDefinition? descriptor, bool replaceable)
    {
        string field = path.Segments[0];
        JsonObject root;
        if (!Values.TryGetValue(field, out JsonElement existing)) root = new();
        else if (existing.ValueKind == JsonValueKind.Object) root = JsonNode.Parse(existing.GetRawText())!.AsObject();
        else if (replaceable) root = new();
        else return DefinitionPath.FromSegments([field]);
        JsonObject container = root;
        for (int index = 1; index < path.Segments.Count - 1; index++)
        {
            string segment = path.Segments[index];
            if (container.TryGetPropertyValue(segment, out JsonNode? child))
            {
                if (child is JsonObject mapping) { container = mapping; continue; }
                if (!replaceable) return DefinitionPath.FromSegments(path.Segments.Take(index + 1));
            }
            var created = new JsonObject();
            container[segment] = created;
            container = created;
        }
        if (LeafConflict(container, path, answer, descriptor, replaceable) is { } conflict) return conflict;
        container[path.Segments[^1]] = JsonNode.Parse(answer.GetRawText());
        Values[field] = JsonSerializer.SerializeToElement(root);
        return null;
    }

    private DefinitionPath? LeafConflict(JsonObject container, DefinitionPath path, JsonElement answer,
        FieldDefinition? descriptor, bool replaceable)
    {
        if (!container.TryGetPropertyValue(path.Segments[^1], out JsonNode? prior) ||
            JsonElement.DeepEquals(element1: JsonSerializer.SerializeToElement(prior), element2: answer) || replaceable)
            return null;
        if (descriptor is not null && prior is JsonObject && answer.ValueKind == JsonValueKind.Object &&
            DefinitionImportProjection.SourceNode(definition.Configuration, path, out _, out _) is { } leafSchema)
            return FirstDifferingDeclaredPath(leafSchema, path, previous: JsonSerializer.SerializeToElement(prior), answer: answer);
        return path;
    }

    private DefinitionImportResult? ValidationFailure()
    {
        var validation = Validation;
        var rejected = validation.Fields.FirstOrDefault(field => _imported.Contains(field.Definition.Name) && !field.IsActive);
        if (rejected is not null)
        {
            return DefinitionImport.Failed(DefinitionDiagnosticCodes.ImportFieldInvalid, new(rejected.Id, []));
        }
        if (validation.Diagnostics.FirstOrDefault(item => item.Severity == DefinitionDiagnosticSeverity.Error
            && item.Code != "value-required") is { } diagnostic)
        {
            FieldDefinition? field = definition.Fields.FirstOrDefault(item => item.Id.ToString() == diagnostic.FieldId);
            var location = field is null ? null : new DefinitionImportSchemaLocation(field.Id,
                (diagnostic.Location?.Segments ?? [])
                    .TakeWhile(segment => segment.Kind == DefinitionLocationSegmentKind.Property)
                    .Select(segment => segment.PropertyName!));
            return DefinitionImport.Failed(DefinitionDiagnosticCodes.ImportFieldInvalid, location, diagnostic.Code);
        }
        return null;
    }

    private IEnumerable<Step> VerifyRetention(CancellationToken cancellationToken)
    {
        var validation = Validation;
        foreach ((DefinitionPath path, JsonElement value) in _assignments)
        {
            if (validation.TryGetEffectiveValue(path, out JsonElement effective))
            {
                yield return new(Effect.Compare, Supplied: value, Effective: effective);
                if (Retained) continue;
            }
            Result = DefinitionImport.Failed(DefinitionDiagnosticCodes.ImportFieldInvalid,
                DefinitionImportProjection.SchemaLocation(definition, path));
            yield break;
        }
        cancellationToken.ThrowIfCancellationRequested();
        Result = new(Succeeded: true, Candidate, "import-ready")
        {
            ProvidedFields = Array.AsReadOnly(definition.Fields.Where(field => _imported.Contains(field.Name))
                .Select(field => field.Id).ToArray()),
            Warnings = Array.AsReadOnly(validation.Diagnostics.Where(item => item.Severity == DefinitionDiagnosticSeverity.Warning).ToArray())
        };
    }

    private static bool TrySelect(JsonElement value, DefinitionPath path, int start, out JsonElement selected)
    {
        selected = value;
        for (int index = start; index < path.Segments.Count; index++)
        {
            if (selected.ValueKind == JsonValueKind.Object)
            {
                if (!selected.TryGetProperty(path.Segments[index], out selected)) return false;
            }
            else if (selected.ValueKind == JsonValueKind.Array && path.TryGetArrayIndex(index, out int position) &&
                position < selected.GetArrayLength()) selected = selected[position];
            else return false;
        }
        return true;
    }

    private static DefinitionPath FirstDifferingDeclaredPath(
        DefinitionNode schema,
        DefinitionPath currentPath,
        JsonElement previous,
        JsonElement answer)
    {
        if (schema.Type != DefinitionNodeType.Mapping
            || previous.ValueKind != JsonValueKind.Object
            || answer.ValueKind != JsonValueKind.Object
            || schema.Properties.Count == 0)
        {
            return currentPath;
        }

        foreach (KeyValuePair<string, DefinitionNode> property in schema.Properties.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            bool hasPrevious = previous.TryGetProperty(property.Key, out JsonElement prevChild);
            bool hasAnswer = answer.TryGetProperty(property.Key, out JsonElement ansChild);
            if (!hasPrevious && !hasAnswer) continue;

            DefinitionPath childPath = DefinitionPath.FromSegments([.. currentPath.Segments, property.Key]);
            if (hasPrevious != hasAnswer)
                return childPath;

            if (!JsonElement.DeepEquals(element1: prevChild, element2: ansChild))
                return FirstDifferingDeclaredPath(property.Value, childPath, previous: prevChild, answer: ansChild);
        }

        // Differences inside dynamic maps (additionalProperties) stop strictly at the declared container.
        return currentPath;
    }
}
