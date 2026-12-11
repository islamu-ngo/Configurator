namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;

using static Configurator.Core.Definitions.DefinitionValidator;

internal sealed class DefinitionValidationElementMapping(DefinitionValidationState state, DefinitionValidationPredicates predicates)
{
    internal IEnumerator<DefinitionDiagnostic?> ResolveSteps(DefinitionValidationElementValues values,
        DefinitionValidationElementValues.Resolution resolution,
        DefinitionNode schema, JsonElement? value, bool present, string[] location, string fieldId, string[] safePath,
        bool active, FieldSensitivity sensitivity, DefinitionValidationMappingOverlay? row, HashSet<string>? rowUnknown,
        DefinitionLocationSegment[] correction, DefinitionPath? rowLocation, DefinitionPath observedPath, int start,
        bool containerPresent, bool modified, bool valid)
    {
        JsonElement resolvedElement = default;
        DefinitionValidationMappingOverlay? mapping = containerPresent
            ? (row is not null && rowLocation is not null && rowLocation.Equals(observedPath) ? row : new DefinitionValidationMappingOverlay(value!.Value))
            : null;
        if (row is null && location.Length == 1 && containerPresent) predicates.CurrentRootState = (location[0], mapping!);
        bool childrenValid = true;
        if (containerPresent && schema.AdditionalProperties is null)
        {
            foreach (JsonProperty member in value!.Value.EnumerateObject())
            {
                if (!schema.Properties.ContainsKey(member.Name))
                {
                    yield return new(code: DefinitionDiagnosticCodes.ValueInvalid, fieldId: fieldId,
                        new DefinitionCorrectionLocation(state.Answers.InputRevision, correction));
                    childrenValid = false;
                    break;
                }
            }
        }
        if (schema.Properties.Count > 0)
        {
            var resolvedNames = new HashSet<string>(schema.Properties.Count, StringComparer.Ordinal);
            bool needsLocalUnknown = ReferenceEquals(objA: row, objB: mapping) && rowUnknown is not null
                || schema.Keywords.TryGetProperty("if", out _)
                || schema.Keywords.TryGetProperty("dependentRequired", out _);
            HashSet<string>? localUnknown = ReferenceEquals(objA: row, objB: mapping) && rowUnknown is not null
                ? rowUnknown : needsLocalUnknown ? new HashSet<string>(StringComparer.Ordinal) : null;
            foreach (string name in schema.Properties.Keys)
            {
                using var steps = ResolveElementProperty(name);
                while (steps.MoveNext()) yield return steps.Current;
            }

            IEnumerator<DefinitionDiagnostic?> ResolveElementProperty(string name)
            {
                if (!resolvedNames.Add(name)) yield break;
                DefinitionNode childSchema = schema.Properties[name];
                JsonElement? condition = childSchema.Keywords.TryGetProperty("x-configurator", out var extension)
                    && extension.TryGetProperty("applicableWhen", out var predicate) ? predicate : null;
                if (row is null)
                {
                    IReadOnlyList<DefinitionPath> referencePaths = SchemaReferencePaths(childSchema);
                    if (referencePaths.Count > 0)
                    {
                        foreach (string dependency in SiblingDependencies(referencePaths, location, name, schema))
                        {
                            using var steps = ResolveElementProperty(dependency);
                            while (steps.MoveNext()) yield return steps.Current;
                        }
                    }
                }
                else
                {
                    foreach (string dependency in SchemaReferences(childSchema, "item"))
                        if (dependency != name && schema.Properties.ContainsKey(dependency))
                        {
                            using var steps = ResolveElementProperty(dependency);
                            while (steps.MoveNext()) yield return steps.Current;
                        }
                }
                bool? applicable = condition is { } test
                    ? predicates.Evaluate(test, state.Unknown(), row?.Materialize(), rowUnknown, rowLocation) : true;
                if (applicable is null && active && state.InScope(location.Append(name)))
                {
                    DefinitionPath childPath = DefinitionPath.FromSegments([.. location, name]);
                    state.UncertainLocations.Add(childPath);
                    localUnknown?.Add(name);
                    state.UnresolvedLocations.Add(childPath);
                }
                bool? conditionallyRequired = false;
                if (containerPresent && applicable == true && extension.ValueKind == JsonValueKind.Object
                    && extension.TryGetProperty("requiredWhen", out JsonElement requirement))
                {
                    conditionallyRequired = predicates.Evaluate(requirement, state.Unknown(), row?.Materialize(), rowUnknown, rowLocation);
                    if (conditionallyRequired is null && active && state.InScope(location.Append(name)))
                    {
                        DefinitionPath childPath = DefinitionPath.FromSegments([.. location, name]);
                        state.UncertainLocations.Add(childPath);
                        localUnknown?.Add(name);
                        state.UnresolvedLocations.Add(childPath);
                    }
                }
                JsonElement childVal = default;
                bool childPresent = containerPresent && mapping!.TryGet(name, out childVal);
                bool childRequired = containerPresent && (schema.RequiredSet.Contains(name)
                    || conditionallyRequired == true);
                using var childSteps = values.ResolveSteps(resolution, childSchema, childPresent ? childVal : null, childPresent,
                    [.. location, name], fieldId, [.. safePath, name], active: containerPresent && applicable == true,
                    @required: childRequired, sensitivity, row, rowUnknown,
                    [.. correction, DefinitionLocationSegment.Property(name)], rowLocation);
                while (childSteps.MoveNext()) yield return childSteps.Current;
                var child = resolution.Result;
                childrenValid &= child.Valid;
                if (localUnknown is not null && applicable == true && state.InScope([.. location, name])
                    && (!child.Valid || childRequired && !child.Present || state.Draft && !child.Present &&
                        FieldDefinition.EffectiveSensitivity(childSchema, sensitivity) == FieldSensitivity.Secret))
                    localUnknown.Add(name);
                if (containerPresent)
                {
                    if (!child.Present)
                    {
                        if (childPresent)
                        {
                            mapping!.Remove(name);
                            modified = true;
                        }
                    }
                    else if (!childPresent || child.Modified)
                    {
                        mapping!.Set(name, child.Value);
                        modified = true;
                    }
                }
            }

            if (containerPresent && (schema.Keywords.TryGetProperty("if", out _) || schema.Keywords.TryGetProperty("dependentRequired", out _)))
            {
                var requiredNames = new HashSet<string>(StringComparer.Ordinal);
                JsonElement keywords = schema.Keywords;
                HashSet<string> unknownSet = localUnknown ?? [];
                if (keywords.TryGetProperty("if", out var guard) && predicates.GuardRelevant(keywords, location))
                {
                    bool? holds = EvaluateGuard(guard, mapping!.AsDictionary(), unknownSet, observedPath, state.InvalidLocations);
                    if (holds == true) RequireLocal(keywords.GetProperty("then").GetProperty("required"));
                    else if (holds == false && keywords.TryGetProperty("else", out var alternative))
                        RequireLocal(alternative.GetProperty("required"));
                    else if (holds is null)
                        state.UnresolvedLocations.Add(observedPath);
                }
                if (keywords.TryGetProperty("dependentRequired", out var relationships))
                    foreach (JsonProperty dependency in relationships.EnumerateObject())
                        if (unknownSet.Contains(dependency.Name)) state.UnresolvedLocations.Add(observedPath);
                        else if (mapping!.ContainsKey(dependency.Name)) RequireLocal(dependency.Value);
                foreach (string name in requiredNames)
                {
                    string[] requiredPath = [.. safePath, name];
                    int nodeIndex = -1;
                    for (int candidate = start + 1; candidate < state.Nodes.Count; candidate++)
                    {
                        DefinitionNodeState node = state.Nodes[candidate];
                        if (node.FieldId != fieldId ||
                            !node.RelativePath.SequenceEqual(requiredPath, StringComparer.Ordinal)) continue;
                        nodeIndex = candidate;
                        break;
                    }
                    if (nodeIndex >= 0)
                    {
                        DefinitionNodeState node = state.Nodes[nodeIndex];
                        if (!node.IsActive) continue;
                        bool hasChildObligation = false;
                        for (int descendantIndex = start + 1; descendantIndex < state.Nodes.Count; descendantIndex++)
                        {
                            DefinitionNodeState descendant = state.Nodes[descendantIndex];
                            if (descendant.FieldId == fieldId && descendant.IsObligation &&
                                descendant.RelativePath.Count > requiredPath.Length &&
                                descendant.RelativePath.Take(requiredPath.Length).SequenceEqual(requiredPath, StringComparer.Ordinal))
                            {
                                hasChildObligation = true;
                                break;
                            }
                        }
                        state.Nodes[nodeIndex] = new(node.FieldId, node.RelativePath, node.IsActive, @required: true, provided: node.IsProvided,
                            valid: node.IsReady, obligation: !hasChildObligation, obligationReady: node.IsProvided && node.IsReady, missing: node.IsMissing, node.Sensitivity, node.Location);
                    }
                    if (unknownSet.Contains(name)) continue;
                    if (mapping!.ContainsKey(name)) continue;
                    DefinitionPath childPath = DefinitionPath.FromSegments([.. location, name]);
                    state.UncertainLocations.Add(childPath);
                    DefinitionNode child = schema.Properties[name];
                    if (state.Draft && FieldDefinition.EffectiveSensitivity(child, sensitivity) == FieldSensitivity.Secret)
                    {
                        state.Deferred.Add(location[0]);
                        state.NestedDeferred.Add(childPath);
                        state.DeferredLocations.Add(childPath);
                    }
                    else state.Missing.Add((location[0], fieldId, [.. safePath, name],
                        [.. correction, DefinitionLocationSegment.Property(name)]));
                }
                void RequireLocal(JsonElement names)
                {
                    foreach (JsonElement name in names.EnumerateArray())
                        if (state.InScope([.. location, name.GetString()!])) requiredNames.Add(name.GetString()!);
                }
            }
        }
        if (containerPresent && schema.AdditionalProperties is { } mapSchema)
        {
            int entry = 0;
            foreach (JsonProperty entryProperty in value!.Value.EnumerateObject())
            {
                string name = entryProperty.Name;
                if (schema.Properties.ContainsKey(name)) continue;
                state.Budget.Scalar(name);
                using var childSteps = values.ResolveSteps(resolution, mapSchema, entryProperty.Value, present: true, [.. location, name], fieldId,
                    [.. safePath, "@entry", entry.ToString(CultureInfo.InvariantCulture)], active: true, @required: true, sensitivity,
                    row, rowUnknown, [.. correction, DefinitionLocationSegment.MapEntry(entry)], rowLocation);
                while (childSteps.MoveNext()) yield return childSteps.Current;
                var child = resolution.Result;
                childrenValid &= child.Valid;
                if (!child.Present)
                {
                    mapping!.Remove(name);
                    modified = true;
                }
                else if (child.Modified)
                {
                    mapping!.Set(name, child.Value);
                    modified = true;
                }
                entry++;
            }
        }
        if (active && present)
        {
            resolvedElement = containerPresent ? mapping!.Materialize() : value!.Value;
            valid = childrenValid && LocalValueValid(schema, resolvedElement, complete: true);
        }
        resolution.Result = (active && present, resolvedElement, modified, valid);
    }
}
