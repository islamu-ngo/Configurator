namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using static Configurator.Core.Definitions.DefinitionValidator;
using static Configurator.Core.Definitions.DefinitionValidationObservedValues;

internal sealed class DefinitionValidationObservedMapping(DefinitionValidationState state, DefinitionValidationPredicates predicates)
{
    internal sealed record Context
    {
        internal required DefinitionNode Schema { get; init; }
        internal required JsonNode? Value { get; init; }
        internal required bool Present { get; init; }
        internal required string[] Location { get; init; }
        internal required string FieldId { get; init; }
        internal required string[] SafePath { get; init; }
        internal required bool Active { get; init; }
        internal required FieldSensitivity Sensitivity { get; init; }
        internal required JsonObject? Row { get; init; }
        internal required HashSet<string>? RowUnknown { get; init; }
        internal required DefinitionLocationSegment[] Correction { get; init; }
        internal required DefinitionPath? RowLocation { get; init; }
        internal required DefinitionPath ObservedPath { get; init; }
        internal required int Start { get; init; }
        internal required bool ContainerPresent { get; init; }
        internal required bool Complete { get; init; }
        internal required bool Valid { get; init; }
    }

    internal IEnumerator<Step> ResolveSteps(DefinitionValidationObservedValues values, Resolution resolution, Context context)
    {
        DefinitionNode schema = context.Schema;
        JsonNode? value = context.Value;
        bool present = context.Present;
        string[] location = context.Location;
        string fieldId = context.FieldId;
        string[] safePath = context.SafePath;
        bool active = context.Active;
        FieldSensitivity sensitivity = context.Sensitivity;
        JsonObject? row = context.Row;
        HashSet<string>? rowUnknown = context.RowUnknown;
        DefinitionLocationSegment[] correction = context.Correction;
        DefinitionPath? rowLocation = context.RowLocation;
        int start = context.Start;
        bool containerPresent = context.ContainerPresent;
        bool valid = context.Valid;
        JsonElement resolvedElement = default;
        var mapping = value as JsonObject;
        // Root-scoped conditions inside this root object read its partially resolved value, so a nested
        // member can depend on a sibling that admission ordered before it.
        if (row is null && location.Length == 1 && containerPresent) predicates.CurrentRoot = (location[0], mapping!);
        bool childrenValid = true;
        if (containerPresent && schema.AdditionalProperties is null && mapping!.Any(member => !schema.Properties.ContainsKey(member.Key)))
        {
            yield return new(Effect.Emit, Diagnostic: new(code: DefinitionDiagnosticCodes.ValueInvalid, fieldId: fieldId,
                new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
            childrenValid = false;
        }
        var resolvedNames = new HashSet<string>(schema.Properties.Count, StringComparer.Ordinal);
        var localUnknown = ReferenceEquals(objA: row, objB: mapping) && rowUnknown is not null
            ? rowUnknown : new HashSet<string>(StringComparer.Ordinal);
        if (state.Observations is not null)
            foreach (string name in schema.Properties.Keys)
                if (state.Observations.State(DefinitionPath.FromSegments(location.Append(name))) == DefinitionImportObservationState.Unobserved)
                    localUnknown.Add(name);
        foreach (string name in schema.Properties.Keys)
        {
            using var steps = ResolveProperty(name);
            while (steps.MoveNext()) yield return steps.Current;
        }

        IEnumerator<Step> ResolveProperty(string name)
        {
            if (!resolvedNames.Add(name)) yield break;
            DefinitionNode childSchema = schema.Properties[name];
            JsonElement? condition = childSchema.Keywords.TryGetProperty("x-configurator", out var extension)
                && extension.TryGetProperty("applicableWhen", out var predicate) ? predicate : null;
            resolution.MappingContext = context;
            resolution.Member = name;
            yield return new(Effect.MappingDependencies, Schema: childSchema);
            foreach (string dependency in resolution.Dependencies)
            {
                using var steps = ResolveProperty(dependency);
                while (steps.MoveNext()) yield return steps.Current;
            }
            bool? applicable = true;
            if (condition is { } test)
            {
                yield return Predicate(test);
                applicable = resolution.Verdict;
            }
            if (applicable is null && active && state.InScope(location.Append(name)))
            {
                state.UncertainLocations.Add(DefinitionPath.FromSegments(location.Append(name)));
                localUnknown.Add(name);
                if (state.Observations is null) state.UnresolvedLocations.Add(DefinitionPath.FromSegments(location.Append(name)));
                else yield return UnobservedCondition(name);
            }
            // A conditional requirement is decided only for a collected member; its uncertainty is reported
            // exactly like an undecided applicability condition.
            bool? conditionallyRequired = false;
            if (containerPresent && applicable == true && extension.ValueKind == JsonValueKind.Object
                && extension.TryGetProperty("requiredWhen", out JsonElement requirement))
            {
                yield return Predicate(requirement);
                conditionallyRequired = resolution.Verdict;
                if (conditionallyRequired is null && active && state.InScope(location.Append(name)))
                {
                    state.UncertainLocations.Add(DefinitionPath.FromSegments(location.Append(name)));
                    localUnknown.Add(name);
                    if (state.Observations is null) state.UnresolvedLocations.Add(DefinitionPath.FromSegments(location.Append(name)));
                    else yield return UnobservedCondition(name);
                }
            }
            bool childPresent = containerPresent && mapping!.ContainsKey(name);
            JsonNode? childValue = childPresent ? mapping![name] : null;
            bool childRequired = containerPresent && (schema.RequiredSet.Contains(name)
                || conditionallyRequired == true);
            using (var steps = values.ResolveSteps(resolution, childSchema, childValue, childPresent, [.. location, name], fieldId,
                [.. safePath, name], active: containerPresent && applicable == true, @required: childRequired, sensitivity,
                row, rowUnknown, [.. correction, DefinitionLocationSegment.Property(name)], rowLocation))
                while (steps.MoveNext()) yield return steps.Current;
            var child = resolution.Result;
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
            using var steps = SettleRequirements();
            while (steps.MoveNext()) yield return steps.Current;
        }
        if (containerPresent && schema.AdditionalProperties is { } mapSchema)
        {
            int entry = 0;
            foreach ((string name, JsonNode? childValue) in mapping!.ToArray())
            {
                if (schema.Properties.ContainsKey(name)) continue;
                state.Budget.Scalar(name);
                using var steps = values.ResolveSteps(resolution, mapSchema, childValue, present: true, [.. location, name], fieldId,
                    [.. safePath, "@entry", entry.ToString(CultureInfo.InvariantCulture)], active: true, @required: true, sensitivity,
                    row, rowUnknown, [.. correction, DefinitionLocationSegment.MapEntry(entry)], rowLocation);
                while (steps.MoveNext()) yield return steps.Current;
                var child = resolution.Result;
                childrenValid &= child.Valid;
                if (!ReferenceEquals(objA: mapping![name], objB: child.Value)) mapping[name] = child.Value;
                entry++;
            }
        }
        if (active && present)
        {
            yield return new(Effect.Materialize, Node: value);
            resolvedElement = resolution.Element;
            valid = false;
            if (childrenValid)
            {
                yield return new(Effect.CheckValue, Schema: schema, Element: resolvedElement, Complete: context.Complete);
                valid = resolution.Valid;
            }
        }
        resolution.Element = resolvedElement;
        resolution.Valid = valid;

        Step Predicate(JsonElement expression)
        {
            resolution.MappingContext = context;
            resolution.Unknown = state.Unknown();
            return new(Effect.MappingPredicate, Element: expression);
        }

        Step UnobservedCondition(string name) =>
            new(Effect.Emit, Diagnostic: new(code: DefinitionDiagnosticCodes.ConditionUnobserved, fieldId: fieldId,
                new DefinitionCorrectionLocation(state.Answers.InputRevision, [.. correction, DefinitionLocationSegment.Property(name)])));

        IEnumerator<Step> SettleRequirements()
        {
            var requiredNames = new HashSet<string>(StringComparer.Ordinal);
            JsonElement keywords = schema.Keywords;
            if (keywords.TryGetProperty("if", out var guard) && predicates.GuardRelevant(keywords, location))
            {
                resolution.MappingContext = context;
                resolution.Unknown = localUnknown;
                yield return new(Effect.MappingGuard, Node: mapping, Element: guard);
                bool? holds = resolution.Verdict;
                if (holds == true) RequireLocal(keywords.GetProperty("then").GetProperty("required"));
                else if (holds == false && keywords.TryGetProperty("else", out var alternative))
                    RequireLocal(alternative.GetProperty("required"));
                else if (holds is null)
                {
                    if (state.Observations is null) state.UnresolvedLocations.Add(DefinitionPath.FromSegments(location));
                    else yield return new(Effect.Emit,
                        Diagnostic: new(code: DefinitionDiagnosticCodes.ConditionUnobserved, fieldId: fieldId,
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
                    if (state.Work is not null) yield return new(Effect.Visit);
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
                        if (state.Work is not null) yield return new(Effect.Visit);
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
                    if (state.Observations is not null) yield return new(Effect.Emit,
                        Diagnostic: new(code: DefinitionDiagnosticCodes.ValueUnobserved, fieldId: fieldId,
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
    }
}
