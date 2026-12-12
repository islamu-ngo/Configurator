namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;

using static Configurator.Core.Definitions.DefinitionValidator;

internal sealed class DefinitionValidationElementMapping(DefinitionValidationState state,
    DefinitionValidationPredicates predicates, DefinitionValidationElementValues values,
    DefinitionValidationElementValues.Resolution resolution, DefinitionNode schema, JsonElement? value, bool present,
    string[] location, string fieldId, string[] safePath, bool active, FieldSensitivity sensitivity,
    DefinitionValidationMappingOverlay? row, HashSet<string>? rowUnknown, DefinitionLocationSegment[] correction,
    DefinitionPath? rowLocation, DefinitionPath observedPath, int start, bool modified)
{
    private DefinitionValidationMappingOverlay? _mapping;
    private HashSet<string>? _unknown;
    private readonly HashSet<string> _resolved = new(schema.Properties.Count, StringComparer.Ordinal);
    private bool _childrenValid = true;
    private bool ContainerPresent => _mapping is not null;

    internal IEnumerator<DefinitionDiagnostic?> ResolveSteps()
    {
        Initialize();
        if (HasUndeclaredMembers())
        {
            yield return new(code: DefinitionDiagnosticCodes.ValueInvalid, fieldId: fieldId,
                new DefinitionCorrectionLocation(state.Answers.InputRevision, correction));
            _childrenValid = false;
        }
        foreach (string name in schema.Properties.Keys)
            foreach (var diagnostic in ResolveProperty(name)) yield return diagnostic;
        if (ContainerPresent)
        {
            if (schema.Properties.Count > 0 && HasRelationships())
                foreach (var diagnostic in SettleRequirements()) yield return diagnostic;
            if (schema.AdditionalProperties is { } mapSchema)
                foreach (var diagnostic in ResolveEntries(mapSchema)) yield return diagnostic;
        }
        Complete();
    }

    private void Initialize()
    {
        if (active && present && value is { ValueKind: JsonValueKind.Object } mapping)
        {
            _mapping = OverlayFor(mapping);
            if (row is null && location.Length == 1) predicates.CurrentRootState = (location[0], _mapping);
        }
        if (ReferenceEquals(objA: row, objB: _mapping) && rowUnknown is not null) _unknown = rowUnknown;
        else if (HasRelationships()) _unknown = new(StringComparer.Ordinal);
    }

    private DefinitionValidationMappingOverlay OverlayFor(JsonElement mapping) =>
        row is not null && rowLocation is not null && rowLocation.Equals(observedPath)
            ? row : new DefinitionValidationMappingOverlay(mapping);

    private bool HasRelationships() => schema.Keywords.TryGetProperty("if", out _)
        || schema.Keywords.TryGetProperty("dependentRequired", out _);

    private bool HasUndeclaredMembers()
    {
        if (!ContainerPresent || schema.AdditionalProperties is not null) return false;
        foreach (JsonProperty member in value!.Value.EnumerateObject())
            if (!schema.Properties.ContainsKey(member.Name)) return true;
        return false;
    }

    private IEnumerable<DefinitionDiagnostic?> ResolveProperty(string name)
    {
        if (!_resolved.Add(name)) yield break;
        DefinitionNode child = schema.Properties[name];
        JsonElement? condition = child.Keywords.TryGetProperty("x-configurator", out var extension)
            && extension.TryGetProperty("applicableWhen", out var predicate) ? predicate : null;
        foreach (string dependency in Dependencies(child, name))
            foreach (var diagnostic in ResolveProperty(dependency)) yield return diagnostic;

        bool? applicable = condition is { } test ? Evaluate(name, test) : true;
        bool required = IsRequired(name, extension, applicable);
        foreach (var diagnostic in ResolveChild(name, child, applicable, required)) yield return diagnostic;
    }

    private IEnumerable<DefinitionDiagnostic?> ResolveChild(string name, DefinitionNode child, bool? applicable, bool required)
    {
        JsonElement supplied = default;
        bool suppliedMember = ContainerPresent && _mapping!.TryGet(name, out supplied);
        using var steps = values.ResolveSteps(resolution, child, suppliedMember ? supplied : null, suppliedMember,
            [.. location, name], fieldId, [.. safePath, name], active: ContainerPresent && applicable == true,
            @required: required, sensitivity, row, rowUnknown, [.. correction, DefinitionLocationSegment.Property(name)], rowLocation);
        while (steps.MoveNext()) yield return steps.Current;
        _childrenValid &= resolution.Result.Valid;
        RecordUncertainty(name, child, applicable, required);
        if (ContainerPresent) UpdateMapping(name, suppliedMember);
    }

    private IEnumerable<string> Dependencies(DefinitionNode child, string name)
    {
        if (row is not null)
            return SchemaReferences(child, "item").Where(dependency => dependency != name && schema.Properties.ContainsKey(dependency));
        IReadOnlyList<DefinitionPath> paths = SchemaReferencePaths(child);
        return paths.Count == 0 ? [] : SiblingDependencies(paths, location, name, schema);
    }

    private bool? Evaluate(string name, JsonElement condition)
    {
        bool? holds = predicates.Evaluate(condition, state.Unknown(), row?.Materialize(), rowUnknown, rowLocation);
        if (holds is null && active && state.InScope(location.Append(name)))
        {
            DefinitionPath childPath = DefinitionPath.FromSegments([.. location, name]);
            state.UncertainLocations.Add(childPath);
            _unknown?.Add(name);
            state.UnresolvedLocations.Add(childPath);
        }
        return holds;
    }

    private bool IsRequired(string name, JsonElement extension, bool? applicable)
    {
        if (!ContainerPresent) return false;
        bool conditional = applicable == true && extension.ValueKind == JsonValueKind.Object
            && extension.TryGetProperty("requiredWhen", out JsonElement requirement) && Evaluate(name, requirement) == true;
        return schema.RequiredSet.Contains(name) || conditional;
    }

    private void RecordUncertainty(string name, DefinitionNode child, bool? applicable, bool required)
    {
        if (_unknown is null || applicable != true || !state.InScope([.. location, name])) return;
        var result = resolution.Result;
        if (!result.Valid || required && !result.Present || state.Draft && !result.Present &&
            FieldDefinition.EffectiveSensitivity(child, sensitivity) == FieldSensitivity.Secret)
            _unknown.Add(name);
    }

    private void UpdateMapping(string name, bool suppliedMember)
    {
        var child = resolution.Result;
        if (!child.Present)
        {
            if (!suppliedMember) return;
            _mapping!.Remove(name);
            modified = true;
        }
        else if (!suppliedMember || child.Modified)
        {
            _mapping!.Set(name, child.Value);
            modified = true;
        }
    }

    private IEnumerable<DefinitionDiagnostic?> SettleRequirements()
    {
        var requirements = new DefinitionMappingRequirements(state, schema, location, fieldId, safePath, correction,
            sensitivity, start + 1, _unknown!, _mapping!.ContainsKey);
        JsonElement keywords = schema.Keywords;
        if (keywords.TryGetProperty("if", out var guard) && predicates.GuardRelevant(keywords, location))
        {
            bool? holds = EvaluateGuard(guard, _mapping.AsDictionary(), _unknown!, observedPath, state.InvalidLocations);
            if (requirements.ApplyGuard(holds) is { } diagnostic) yield return diagnostic;
        }
        foreach (var diagnostic in requirements.Settle()) yield return diagnostic;
    }

    private IEnumerable<DefinitionDiagnostic?> ResolveEntries(DefinitionNode mapSchema)
    {
        int entry = 0;
        foreach (JsonProperty property in value!.Value.EnumerateObject())
        {
            string name = property.Name;
            if (schema.Properties.ContainsKey(name)) continue;
            state.Budget.Scalar(name);
            using var steps = values.ResolveSteps(resolution, mapSchema, property.Value, present: true, [.. location, name], fieldId,
                [.. safePath, "@entry", entry.ToString(CultureInfo.InvariantCulture)], active: true, @required: true, sensitivity,
                row, rowUnknown, [.. correction, DefinitionLocationSegment.MapEntry(entry)], rowLocation);
            while (steps.MoveNext()) yield return steps.Current;
            _childrenValid &= resolution.Result.Valid;
            UpdateMapping(name, suppliedMember: true);
            entry++;
        }
    }

    private void Complete()
    {
        JsonElement resolvedElement = default;
        bool valid = !active || !present;
        if (active && present)
        {
            resolvedElement = ContainerPresent ? _mapping!.Materialize() : value!.Value;
            valid = _childrenValid && LocalValueValid(schema, resolvedElement, complete: true);
        }
        resolution.Result = (active && present, resolvedElement, modified, valid);
    }
}
