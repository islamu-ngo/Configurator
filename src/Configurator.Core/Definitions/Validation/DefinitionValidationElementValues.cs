namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Secrets;

using static Configurator.Core.Definitions.DefinitionValidator;

internal sealed class DefinitionValidationElementValues(DefinitionValidationState state, DefinitionValidationConstraints constraints,
    DefinitionValidationPredicates predicates)
{
    private readonly DefinitionValidationElementMapping _mapping = new(state, predicates);

    internal async ValueTask<(bool Present, JsonElement Value, bool Modified, bool Valid)> ResolveAsync(
        DefinitionNode schema, JsonElement? value, bool present, string[] location, string fieldId,
        string[] safePath, bool active, bool required, FieldSensitivity inherited,
        DefinitionValidationMappingOverlay? row = null, HashSet<string>? rowUnknown = null,
        DefinitionLocationSegment[]? correction = null, DefinitionPath? rowLocation = null)
    {
        correction ??= [];
        active &= state.InScope(location);
        required &= active;
        state.CancellationToken.ThrowIfCancellationRequested();
        if (state.Work is not null) await state.Work.ValidationAsync();
        if (state.YieldGate is not null) await state.YieldGate.StepAsync();
        state.Budget.Node(location.Length);
        DefinitionPath observedPath = DefinitionPath.FromSegments(location);
        int diagnosticsBefore = state.Diagnostics.Count;
        var sensitivity = (FieldSensitivity)Math.Max(val1: (int)inherited, val2: (int)FieldDefinition.SensitivityOf(schema));
        bool modified = false;
        if (!active || (state.Answers.Omitted.Count > 0 && state.Answers.Omitted.Contains(observedPath)))
        {
            if (present) modified = true;
            present = false;
        }
        else if (!present && schema.Keywords.TryGetProperty("x-configurator", out JsonElement metadata)
            && metadata.TryGetProperty("initialValue", out JsonElement initial))
        {
            value = initial;
            present = true;
            modified = true;
        }
        if (active && present && value is { ValueKind: JsonValueKind.Object })
            constraints.Track(schema, fieldId, location, correction);
        if (active && present && value is { ValueKind: not JsonValueKind.Null } variantCandidate && schema.Variants.Count > 0)
        {
            DefinitionNode? branch = SelectVariant(schema, variantCandidate);
            if (branch is null)
            {
                state.InvalidLocations.Add(observedPath);
                await state.EmitAsync(new(code: DefinitionDiagnosticCodes.ValueVariant, fieldId: fieldId, new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
                state.Nodes.Add(new(fieldId, safePath, active: true, required, provided: true, valid: false, required, obligationReady: false, missing: false,
                    FieldDefinition.EffectiveSensitivity(schema, inherited),
                    new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
                return (true, variantCandidate, modified, false);
            }
            var resolvedBranch = await ResolveAsync(branch, variantCandidate, present: true, location, fieldId, safePath,
                active: true, required, sensitivity, row, rowUnknown, correction, rowLocation);
            if (resolvedBranch.Valid && !await LocalValueValidAsync(schema, resolvedBranch.Value, complete: true, state.Work))
            {
                await state.EmitAsync(new(code: DefinitionDiagnosticCodes.ValueInvalid, fieldId: fieldId, new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
                return (resolvedBranch.Present, resolvedBranch.Value, modified || resolvedBranch.Modified, false);
            }
            return (resolvedBranch.Present, resolvedBranch.Value, modified || resolvedBranch.Modified, resolvedBranch.Valid);
        }
        int start = state.Nodes.Count;
        state.Nodes.Add(default!);
        bool missingSecret = active && !present && state.Draft && sensitivity == FieldSensitivity.Secret
            && schema.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence);
        if (missingSecret)
        {
            state.Deferred.Add(location[0]);
            if (location.Length == 1) state.RootDeferred.Add(location[0]);
            else state.NestedDeferred.Add(observedPath);
            state.DeferredLocations.Add(observedPath);
        }
        bool valid = !active || !present;
        if (active && !present && required && !missingSecret)
        {
            state.UncertainLocations.Add(observedPath);
            state.Missing.Add((location[0], fieldId, safePath, correction));
        }
        JsonElement resolvedElement = default;
        bool containerPresent = active && present && value is { ValueKind: JsonValueKind.Object };
        if (schema.Type == DefinitionNodeType.Mapping)
        {
            (resolvedElement, valid, modified) = await _mapping.ResolveAsync(this, schema, value, present, location, fieldId,
                safePath, active, sensitivity, row, rowUnknown, correction, rowLocation: rowLocation, observedPath: observedPath, start, containerPresent: containerPresent,
                modified: modified, valid: valid);
        }
        else if (schema.Type == DefinitionNodeType.Sequence && active && present
            && value is { ValueKind: JsonValueKind.Array } arrayValue)
        {
            valid = true;
            int length = arrayValue.GetArrayLength();
            List<(bool Present, JsonElement Value)>? updatedItems = null;
            int index = 0;
            foreach (JsonElement itemElement in arrayValue.EnumerateArray())
            {
                string ordinal = index.ToString(CultureInfo.InvariantCulture);
                DefinitionPath itemPath = DefinitionPath.FromSegments([.. location, ordinal]);
                DefinitionValidationMappingOverlay? itemRow = itemElement.ValueKind == JsonValueKind.Object ? new DefinitionValidationMappingOverlay(itemElement) : null;
                var child = await ResolveAsync(schema.Items!, itemElement, present: true, [.. location, ordinal], fieldId,
                    [.. safePath, ordinal], active: true, @required: true, sensitivity, itemRow,
                    new(StringComparer.Ordinal), [.. correction, DefinitionLocationSegment.ArrayRow(index)],
                    itemPath);
                valid &= child.Valid;
                bool itemChanged = !child.Present || child.Modified;
                if (itemChanged && updatedItems is null)
                {
                    updatedItems = new List<(bool Present, JsonElement Value)>(length);
                    int copy = 0;
                    foreach (JsonElement prior in arrayValue.EnumerateArray())
                    {
                        if (copy++ == index) break;
                        updatedItems.Add((true, prior));
                    }
                }
                if (updatedItems is not null)
                {
                    updatedItems.Add((child.Present, child.Present ? child.Value : default));
                }
                index++;
            }
            if (updatedItems is not null)
            {
                modified = true;
                resolvedElement = MaterializeArray(updatedItems);
            }
            else
            {
                resolvedElement = arrayValue;
            }
            valid &= await LocalValueValidAsync(schema, resolvedElement, complete: true, state.Work);
            int duplicate = await DuplicateIndexAsync(schema, resolvedElement, state.Work);
            if (duplicate >= 0)
            {
                JsonElement uniqueBy = schema.Keywords.GetProperty("x-configurator").GetProperty("uniqueBy");
                await state.EmitAsync(new(code: DefinitionDiagnosticCodes.ValueDuplicate, fieldId: fieldId, new DefinitionCorrectionLocation(state.Answers.InputRevision,
                    [.. correction, DefinitionLocationSegment.ArrayRow(duplicate),
                     .. DefinitionUniqueKey.Paths(uniqueBy)[0].Segments.Select(DefinitionLocationSegment.Property)])));
            }
        }
        else if (active && present)
        {
            resolvedElement = value!.Value;
            valid = state.Work is null
                ? LocalScalarValueValid(schema, resolvedElement)
                : await LocalValueValidAsync(schema, resolvedElement, complete: true, state.Work);
        }
        if (active && present && !valid && !(state.Work is null && schema.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)
            ? LocalScalarValueValid(schema, resolvedElement)
            : await LocalValueValidAsync(schema, resolvedElement, complete: true, state.Work)))
            state.InvalidLocations.Add(observedPath);
        if (active && present && !valid && state.Diagnostics.Count == diagnosticsBefore)
        {
            IReadOnlyList<string> secretFailures = schema.Secret is { } secret && resolvedElement.ValueKind == JsonValueKind.String
                ? SecretValueValidator.Validate(secret, resolvedElement.GetString()!) : [];
            IReadOnlyList<string> codes = secretFailures.Count != 0 ? secretFailures
                : FormatInvalid(schema, resolvedElement) ? [DefinitionDiagnosticCodes.FormatInvalid] : [DefinitionDiagnosticCodes.ValueInvalid];
            foreach (string code in codes)
                await state.EmitAsync(new(code: code, fieldId: fieldId, new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
        }
        bool childObligation = false;
        for (int nodeIndex = start + 1; nodeIndex < state.Nodes.Count; nodeIndex++)
        {
            if (state.Work is not null) await state.Work.VisitAsync();
            if (!state.Nodes[nodeIndex].IsObligation) continue;
            childObligation = true;
            break;
        }
        bool obligation = active && required && (schema.Type != DefinitionNodeType.Mapping || !childObligation);
        bool obligationReady = present && (schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence
            ? await LocalValueValidAsync(schema, resolvedElement, complete: true, state.Work) : valid);
        state.Nodes[start] = new(fieldId, safePath, active: active, @required: required, provided: active && present, valid: valid,
            obligation: obligation, obligationReady: obligationReady, missing: !present, FieldDefinition.EffectiveSensitivity(schema, inherited),
            new DefinitionCorrectionLocation(state.Answers.InputRevision, correction));
        return (active && present, resolvedElement, modified, valid);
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
