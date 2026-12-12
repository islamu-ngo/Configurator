namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;

using static Configurator.Core.Definitions.DefinitionLocalValueRules;
using static Configurator.Core.Definitions.DefinitionValidator;

internal sealed class DefinitionValidationElementValues(DefinitionValidationState state, DefinitionValidationConstraints constraints,
    DefinitionValidationPredicates predicates)
{
    // Child traversals are drained before their result is read; the next child can reuse the same slot.
    internal sealed class Resolution
    {
        internal (bool Present, JsonElement Value, bool Modified, bool Valid) Result { get; set; }
    }

    // A null step requests the existing cooperative checkpoint before the node is charged.
    internal IEnumerator<DefinitionDiagnostic?> ResolveSteps(Resolution resolution,
        DefinitionNode schema, JsonElement? value, bool present, string[] location, string fieldId,
        string[] safePath, bool active, bool required, FieldSensitivity inherited,
        DefinitionValidationMappingOverlay? row = null, HashSet<string>? rowUnknown = null,
        DefinitionLocationSegment[]? correction = null, DefinitionPath? rowLocation = null) =>
        new Node(this, state, constraints, predicates, resolution, schema, value, present,
            location, fieldId, safePath, active: active, @required: required, inherited, row, rowUnknown, correction ?? [], rowLocation).Resolve();

    private sealed class Node(DefinitionValidationElementValues values, DefinitionValidationState state,
        DefinitionValidationConstraints constraints, DefinitionValidationPredicates predicates, Resolution resolution,
        DefinitionNode schema, JsonElement? value, bool present, string[] location, string fieldId, string[] safePath,
        bool active, bool required, FieldSensitivity inherited, DefinitionValidationMappingOverlay? row,
        HashSet<string>? rowUnknown, DefinitionLocationSegment[] correction, DefinitionPath? rowLocation)
    {
        private FieldSensitivity _sensitivity;
        private DefinitionPath _observedPath = null!;
        private bool _modified;
        private bool _valid;
        private JsonElement _resolved;

        internal IEnumerator<DefinitionDiagnostic?> Resolve()
        {
            active &= state.InScope(location);
            required &= active;
            state.CancellationToken.ThrowIfCancellationRequested();
            if (state.YieldGate is not null) yield return null;
            state.Budget.Node(location.Length);
            _observedPath = DefinitionPath.FromSegments(location);
            int diagnosticsBefore = state.Diagnostics.Count;
            _sensitivity = (FieldSensitivity)Math.Max(val1: (int)inherited, val2: (int)FieldDefinition.SensitivityOf(schema));
            ResolvePresence();
            if (IsVariant())
            {
                foreach (var diagnostic in ResolveVariant(value!.Value)) yield return diagnostic;
                yield break;
            }
            int start = state.Nodes.Count;
            state.Nodes.Add(default!);
            RecordAbsence();
            foreach (var diagnostic in ResolveValue(start)) yield return diagnostic;
            foreach (var diagnostic in Failures(diagnosticsBefore)) yield return diagnostic;
            values.CompleteNode(start, schema, _resolved, fieldId, safePath, correction, inherited,
                active: active, present: present, required: required, valid: _valid);
            resolution.Result = (active && present, _resolved, _modified, _valid);
        }

        private bool IsVariant() =>
            active && present && value is { ValueKind: not JsonValueKind.Null } && schema.Variants.Count > 0;

        private void ResolvePresence()
        {
            if (!active || state.Answers.Omitted.Count > 0 && state.Answers.Omitted.Contains(_observedPath))
            {
                _modified = present;
                present = false;
                return;
            }
            if (!present && schema.Keywords.TryGetProperty("x-configurator", out JsonElement metadata)
                && metadata.TryGetProperty("initialValue", out JsonElement initial))
            {
                value = initial;
                present = true;
                _modified = true;
            }
            if (present && value is { ValueKind: JsonValueKind.Object })
                constraints.Track(schema, fieldId, location, correction);
        }

        private IEnumerable<DefinitionDiagnostic?> ResolveVariant(JsonElement variantCandidate)
        {
            DefinitionNode? branch = SelectVariant(schema, variantCandidate);
            if (branch is null)
            {
                state.InvalidLocations.Add(_observedPath);
                yield return new(code: DefinitionDiagnosticCodes.ValueVariant, fieldId: fieldId,
                    new DefinitionCorrectionLocation(state.Answers.InputRevision, correction));
                state.Nodes.Add(new(fieldId, safePath, active: true, required, provided: true, valid: false, required, obligationReady: false, missing: false,
                    FieldDefinition.EffectiveSensitivity(schema, inherited),
                    new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
                resolution.Result = (true, variantCandidate, _modified, false);
                yield break;
            }
            using (var steps = values.ResolveSteps(resolution, branch, variantCandidate, present: true, location, fieldId, safePath,
                active: true, required, _sensitivity, row, rowUnknown, correction, rowLocation))
                while (steps.MoveNext()) yield return steps.Current;
            var resolvedBranch = resolution.Result;
            if (resolvedBranch.Valid && !LocalValueValid(schema, resolvedBranch.Value, complete: true))
            {
                yield return new(code: DefinitionDiagnosticCodes.ValueInvalid, fieldId: fieldId,
                    new DefinitionCorrectionLocation(state.Answers.InputRevision, correction));
                resolvedBranch.Valid = false;
            }
            resolution.Result = (resolvedBranch.Present, resolvedBranch.Value, _modified || resolvedBranch.Modified, resolvedBranch.Valid);
        }

        private void RecordAbsence()
        {
            if (!active || present) return;
            if (state.Draft && _sensitivity == FieldSensitivity.Secret &&
                schema.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence))
            {
                state.Deferred.Add(location[0]);
                if (location.Length == 1) state.RootDeferred.Add(location[0]);
                else state.NestedDeferred.Add(_observedPath);
                state.DeferredLocations.Add(_observedPath);
            }
            else if (required)
            {
                state.UncertainLocations.Add(_observedPath);
                state.Missing.Add((location[0], fieldId, safePath, correction));
            }
        }

        private IEnumerable<DefinitionDiagnostic?> ResolveValue(int start)
        {
            _valid = !active || !present;
            if (schema.Type == DefinitionNodeType.Mapping)
            {
                var mapping = new DefinitionValidationElementMapping(state, predicates, values, resolution, schema,
                    value, present, location, fieldId, safePath, active, _sensitivity, row, rowUnknown, correction,
                    rowLocation: rowLocation, observedPath: _observedPath, start, _modified);
                using var steps = mapping.ResolveSteps();
                while (steps.MoveNext()) yield return steps.Current;
                (_, _resolved, _modified, _valid) = resolution.Result;
            }
            else if (active && present)
            {
                if (schema.Type == DefinitionNodeType.Sequence && value is { ValueKind: JsonValueKind.Array } array)
                {
                    foreach (var diagnostic in ResolveSequence(array)) yield return diagnostic;
                }
                else
                {
                    _resolved = value!.Value;
                    _valid = LocalScalarValueValid(schema, _resolved);
                }
            }
        }

        private IEnumerable<DefinitionDiagnostic?> ResolveSequence(JsonElement arrayValue)
        {
            _valid = true;
            List<(bool Present, JsonElement Value)>? updatedItems = null;
            int index = 0;
            foreach (JsonElement itemElement in arrayValue.EnumerateArray())
            {
                using var steps = ResolveItem(itemElement, index);
                while (steps.MoveNext()) yield return steps.Current;
                var child = resolution.Result;
                _valid &= child.Valid;
                bool itemChanged = !child.Present || child.Modified;
                if (itemChanged && updatedItems is null) updatedItems = CopyPrefix(arrayValue, index);
                updatedItems?.Add((child.Present, child.Present ? child.Value : default));
                index++;
            }
            _modified |= updatedItems is not null;
            _resolved = updatedItems is null ? arrayValue : MaterializeArray(updatedItems);
            _valid &= LocalValueValid(schema, _resolved, complete: true);
            int duplicate = DuplicateIndex(schema, _resolved);
            if (duplicate >= 0)
            {
                JsonElement uniqueBy = schema.Keywords.GetProperty("x-configurator").GetProperty("uniqueBy");
                yield return new(code: DefinitionDiagnosticCodes.ValueDuplicate, fieldId: fieldId, new DefinitionCorrectionLocation(state.Answers.InputRevision,
                    [.. correction, DefinitionLocationSegment.ArrayRow(duplicate),
                     .. DefinitionUniqueKey.Paths(uniqueBy)[0].Segments.Select(DefinitionLocationSegment.Property)]));
            }
        }

        private IEnumerator<DefinitionDiagnostic?> ResolveItem(JsonElement item, int index)
        {
            string ordinal = index.ToString(CultureInfo.InvariantCulture);
            DefinitionPath itemPath = DefinitionPath.FromSegments([.. location, ordinal]);
            DefinitionValidationMappingOverlay? itemRow = item.ValueKind == JsonValueKind.Object ? new(item) : null;
            return values.ResolveSteps(resolution, schema.Items!, item, present: true, [.. location, ordinal], fieldId,
                [.. safePath, ordinal], active: true, @required: true, _sensitivity, itemRow,
                new(StringComparer.Ordinal), [.. correction, DefinitionLocationSegment.ArrayRow(index)], itemPath);
        }

        private static List<(bool Present, JsonElement Value)> CopyPrefix(JsonElement array, int index)
        {
            var items = new List<(bool Present, JsonElement Value)>(array.GetArrayLength());
            foreach (JsonElement prior in array.EnumerateArray())
            {
                if (items.Count == index) break;
                items.Add((true, prior));
            }
            return items;
        }

        private IEnumerable<DefinitionDiagnostic> Failures(int diagnosticsBefore)
        {
            if (!active || !present || _valid) yield break;
            if (!LocalValueValid(schema, _resolved, complete: true)) state.InvalidLocations.Add(_observedPath);
            if (state.Diagnostics.Count != diagnosticsBefore) yield break;
            foreach (string code in FailureCodes(schema, _resolved))
                yield return new(code: code, fieldId: fieldId, new DefinitionCorrectionLocation(state.Answers.InputRevision, correction));
        }
    }

    private void CompleteNode(int start, DefinitionNode schema, JsonElement resolvedElement,
        string fieldId, string[] safePath, DefinitionLocationSegment[] correction, FieldSensitivity inherited,
        bool active, bool present, bool required, bool valid)
    {
        bool obligation = active && required;
        if (obligation && schema.Type == DefinitionNodeType.Mapping)
        {
            for (int nodeIndex = start + 1; nodeIndex < state.Nodes.Count; nodeIndex++)
            {
                if (!state.Nodes[nodeIndex].IsObligation) continue;
                obligation = false;
                break;
            }
        }
        bool obligationReady = present && (schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence
            ? LocalValueValid(schema, resolvedElement, complete: true) : valid);
        state.Nodes[start] = new(fieldId, safePath, active: active, @required: required, provided: active && present, valid: valid,
            obligation: obligation, obligationReady: obligationReady, missing: !present, FieldDefinition.EffectiveSensitivity(schema, inherited),
            new DefinitionCorrectionLocation(state.Answers.InputRevision, correction));
    }

    private static JsonElement MaterializeArray(List<(bool Present, JsonElement Value)> items)
    {
        using var buffer = new ZeroingByteBufferWriter();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            for (int index = 0; index < items.Count; index++)
            {
                if (items[index].Present) items[index].Value.WriteTo(writer);
                else writer.WriteNullValue();
            }
            writer.WriteEndArray();
        }
        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }
}
