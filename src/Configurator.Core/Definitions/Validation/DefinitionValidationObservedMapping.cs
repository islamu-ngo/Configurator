namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using static Configurator.Core.Definitions.DefinitionValidator;

internal sealed class DefinitionValidationObservedMapping(DefinitionValidationState state, DefinitionValidationPredicates predicates)
{
    internal async ValueTask<(JsonElement Value, bool Valid)> ResolveAsync(DefinitionValidationObservedValues values,
        DefinitionNode schema, JsonNode? value, bool present, string[] location, string fieldId, string[] safePath,
        bool active, FieldSensitivity sensitivity, JsonObject? row, HashSet<string>? rowUnknown,
        DefinitionLocationSegment[] correction, DefinitionPath? rowLocation, DefinitionPath observedPath, int start,
        bool containerPresent, bool complete, bool valid)
    {
        JsonElement resolvedElement = default;
        var mapping = value as JsonObject;
        // Root-scoped conditions inside this root object read its partially resolved value, so a nested
        // member can depend on a sibling that admission ordered before it.
        if (row is null && location.Length == 1 && containerPresent) predicates.CurrentRoot = (location[0], mapping!);
        bool childrenValid = true;
        if (containerPresent && schema.AdditionalProperties is null && mapping!.Any(member => !schema.Properties.ContainsKey(member.Key)))
        {
            await state.EmitAsync(new(code: DefinitionDiagnosticCodes.ValueInvalid, fieldId: fieldId, new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
            childrenValid = false;
        }
        var resolvedNames = new HashSet<string>(schema.Properties.Count, StringComparer.Ordinal);
        var localUnknown = ReferenceEquals(objA: row, objB: mapping) && rowUnknown is not null
            ? rowUnknown : new HashSet<string>(StringComparer.Ordinal);
        if (state.Observations is not null)
            foreach (string name in schema.Properties.Keys)
                if (state.Observations.State(DefinitionPath.FromSegments(location.Append(name))) == DefinitionImportObservationState.Unobserved)
                    localUnknown.Add(name);
        foreach (string name in schema.Properties.Keys) await ResolveProperty(name);

        async ValueTask ResolveProperty(string name)
        {
            if (!resolvedNames.Add(name)) return;
            DefinitionNode childSchema = schema.Properties[name];
            JsonElement? condition = childSchema.Keywords.TryGetProperty("x-configurator", out var extension)
                && extension.TryGetProperty("applicableWhen", out var predicate) ? predicate : null;
            IEnumerable<string> siblings = row is null
                ? SiblingDependencies(await SchemaReferencePathsAsync(childSchema, state.Work), location, name, schema)
                : (await SchemaReferencesAsync(childSchema, "item", state.Work))
                    .Where(dependency => schema.Properties.ContainsKey(dependency) && dependency != name);
            foreach (string dependency in siblings) await ResolveProperty(dependency);
            bool? applicable = condition is { } test ? await predicates.EvaluateAsync(test, state.Unknown(),
                row is null ? null : await ElementAsync(row, state.Work), rowUnknown, rowLocation) : true;
            if (applicable is null && active && state.InScope(location.Append(name)))
            {
                state.UncertainLocations.Add(DefinitionPath.FromSegments(location.Append(name)));
                localUnknown.Add(name);
                if (state.Observations is null) state.UnresolvedLocations.Add(DefinitionPath.FromSegments(location.Append(name)));
                else await state.EmitAsync(new(code: DefinitionDiagnosticCodes.ConditionUnobserved, fieldId: fieldId, new DefinitionCorrectionLocation(
                    state.Answers.InputRevision, [.. correction, DefinitionLocationSegment.Property(name)])));
            }
            // A conditional requirement is decided only for a collected member; its uncertainty is reported
            // exactly like an undecided applicability condition.
            bool? conditionallyRequired = false;
            if (containerPresent && applicable == true && extension.ValueKind == JsonValueKind.Object
                && extension.TryGetProperty("requiredWhen", out JsonElement requirement))
            {
                conditionallyRequired = await predicates.EvaluateAsync(requirement, state.Unknown(),
                    row is null ? null : await ElementAsync(row, state.Work), rowUnknown, rowLocation);
                if (conditionallyRequired is null && active && state.InScope(location.Append(name)))
                {
                    state.UncertainLocations.Add(DefinitionPath.FromSegments(location.Append(name)));
                    localUnknown.Add(name);
                    if (state.Observations is null) state.UnresolvedLocations.Add(DefinitionPath.FromSegments(location.Append(name)));
                    else await state.EmitAsync(new(code: DefinitionDiagnosticCodes.ConditionUnobserved, fieldId: fieldId, new DefinitionCorrectionLocation(
                        state.Answers.InputRevision, [.. correction, DefinitionLocationSegment.Property(name)])));
                }
            }
            bool childPresent = containerPresent && mapping!.ContainsKey(name);
            JsonNode? childValue = childPresent ? mapping![name] : null;
            bool childRequired = containerPresent && (schema.RequiredSet.Contains(name)
                || conditionallyRequired == true);
            var child = await values.ResolveAsync(childSchema, childValue, childPresent, [.. location, name], fieldId,
                [.. safePath, name], active: containerPresent && applicable == true, @required: childRequired, sensitivity,
                row, rowUnknown, [.. correction, DefinitionLocationSegment.Property(name)], rowLocation);
            childrenValid &= child.Valid;
            if (applicable == true && state.InScope(location.Append(name)) && (!child.Valid || childRequired && !child.Present || state.Draft && !child.Present &&
                FieldDefinition.EffectiveSensitivity(childSchema, sensitivity) == FieldSensitivity.Secret))
                localUnknown.Add(name);
            if (containerPresent)
            {
                if (!child.Present) mapping!.Remove(name);
                else if (!ReferenceEquals(objA: mapping![name], objB: child.Value)) mapping![name] = child.Value;
            }
        }
        if (containerPresent)
        {
            var requiredNames = new HashSet<string>(StringComparer.Ordinal);
            JsonElement keywords = schema.Keywords;
            if (keywords.TryGetProperty("if", out var guard) && predicates.GuardRelevant(keywords, location))
            {
                bool? holds = await EvaluateGuardAsync(guard, mapping!, localUnknown, state.Observations, state.Work, observedPath, state.InvalidLocations);
                if (holds == true) RequireLocal(keywords.GetProperty("then").GetProperty("required"));
                else if (holds == false && keywords.TryGetProperty("else", out var alternative))
                    RequireLocal(alternative.GetProperty("required"));
                else if (holds is null)
                {
                    if (state.Observations is null) state.UnresolvedLocations.Add(DefinitionPath.FromSegments(location));
                    else await state.EmitAsync(new(code: DefinitionDiagnosticCodes.ConditionUnobserved, fieldId: fieldId,
                        new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
                }
            }
            if (keywords.TryGetProperty("dependentRequired", out var relationships))
                foreach (JsonProperty dependency in relationships.EnumerateObject())
                    if (localUnknown.Contains(dependency.Name)) state.UnresolvedLocations.Add(DefinitionPath.FromSegments(location));
                    else if (mapping!.ContainsKey(dependency.Name)) RequireLocal(dependency.Value);
            foreach (string name in requiredNames)
            {
                string[] requiredPath = [.. safePath, name];
                int nodeIndex = -1;
                for (int candidate = start; candidate < state.Nodes.Count; candidate++)
                {
                    if (state.Work is not null) await state.Work.VisitAsync();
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
                    foreach (DefinitionNodeState descendant in state.Nodes.Skip(start))
                    {
                        if (state.Work is not null) await state.Work.VisitAsync();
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
                if (localUnknown.Contains(name))
                {
                    if (state.Observations is not null) await state.EmitAsync(new(code: DefinitionDiagnosticCodes.ValueUnobserved, fieldId: fieldId,
                        new DefinitionCorrectionLocation(state.Answers.InputRevision, [.. correction, DefinitionLocationSegment.Property(name)])));
                    continue;
                }
                if (mapping!.ContainsKey(name)) continue;
                state.UncertainLocations.Add(DefinitionPath.FromSegments(location.Append(name)));
                DefinitionNode child = schema.Properties[name];
                if (state.Draft && FieldDefinition.EffectiveSensitivity(child, sensitivity) == FieldSensitivity.Secret)
                {
                    state.Deferred.Add(location[0]);
                    state.NestedDeferred.Add(DefinitionPath.FromSegments(location.Append(name)));
                    state.DeferredLocations.Add(DefinitionPath.FromSegments(location.Append(name)));
                }
                else state.Missing.Add((location[0], fieldId, [.. safePath, name],
                    [.. correction, DefinitionLocationSegment.Property(name)]));
            }
            void RequireLocal(JsonElement names)
            {
                foreach (JsonElement name in names.EnumerateArray())
                    if (state.InScope(location.Append(name.GetString()!))) requiredNames.Add(name.GetString()!);
            }
        }
        if (containerPresent && schema.AdditionalProperties is { } mapSchema)
        {
            int entry = 0;
            foreach ((string name, JsonNode? childValue) in mapping!.ToArray())
            {
                if (schema.Properties.ContainsKey(name)) continue;
                state.Budget.Scalar(name);
                var child = await values.ResolveAsync(mapSchema, childValue, present: true, [.. location, name], fieldId,
                    [.. safePath, "@entry", entry.ToString(CultureInfo.InvariantCulture)], active: true, @required: true, sensitivity,
                    row, rowUnknown, [.. correction, DefinitionLocationSegment.MapEntry(entry)], rowLocation);
                childrenValid &= child.Valid;
                if (!ReferenceEquals(objA: mapping![name], objB: child.Value)) mapping[name] = child.Value;
                entry++;
            }
        }
        if (active && present)
        {
            resolvedElement = await ElementAsync(value, state.Work);
            valid = childrenValid && await LocalValueValidAsync(schema, resolvedElement, complete, state.Work);
        }
        return (resolvedElement, valid);
    }
}
