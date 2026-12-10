namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Secrets;

using static Configurator.Core.Definitions.DefinitionValidator;

internal sealed class DefinitionValidationObservedValues(DefinitionValidationState state, DefinitionValidationConstraints constraints,
    DefinitionValidationPredicates predicates)
{
    private readonly DefinitionValidationObservedMapping _mapping = new(state, predicates);

    internal async ValueTask<(bool Present, JsonNode? Value, bool Valid)> ResolveAsync(DefinitionNode schema,
        JsonNode? value, bool present, string[] location, string fieldId,
        string[] safePath, bool active, bool required, FieldSensitivity inherited,
        JsonObject? row = null, HashSet<string>? rowUnknown = null,
        DefinitionLocationSegment[]? correction = null, DefinitionPath? rowLocation = null)
    {
        correction ??= [];
        active &= state.InScope(location);
        required &= active;
        state.CancellationToken.ThrowIfCancellationRequested();
        if (state.Work is not null) await state.Work.ValidationAsync();
        state.Budget.Node(location.Length);
        DefinitionPath observedPath = DefinitionPath.FromSegments(location);
        bool observed = state.Observations is null || state.Observations.State(observedPath) != DefinitionImportObservationState.Unobserved;
        bool complete = state.Observations is null || state.Observations.Complete(observedPath);
        int start = state.Nodes.Count;
        int diagnosticsBefore = state.Diagnostics.Count;
        var sensitivity = (FieldSensitivity)Math.Max(val1: (int)inherited, val2: (int)FieldDefinition.SensitivityOf(schema));
        if (!active || state.Answers.Omitted.Contains(DefinitionPath.FromSegments(location))) present = false;
        else if (state.Observations is null && !present && schema.Keywords.TryGetProperty("x-configurator", out JsonElement metadata)
            && metadata.TryGetProperty("initialValue", out JsonElement initial))
        {
            value = JsonNode.Parse(initial.GetRawText());
            present = true;
        }
        if (active && present && value is JsonObject) constraints.Track(schema, fieldId, location, correction);
        if (active && present && value is not null && schema.Variants.Count > 0)
        {
            DefinitionNode? branch = SelectVariant(schema, await ElementAsync(value, state.Work));
            if (branch is null)
            {
                state.InvalidLocations.Add(observedPath);
                await state.EmitAsync(new(code: DefinitionDiagnosticCodes.ValueVariant, fieldId: fieldId, new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
                state.Nodes.Add(new(fieldId, safePath, active: true, required, provided: true, valid: false, required, obligationReady: false, missing: false,
                    FieldDefinition.EffectiveSensitivity(schema, inherited),
                    new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
                return (true, value, false);
            }
            var resolvedBranch = await ResolveAsync(branch, value, present: true, location, fieldId, safePath, active: true, required, sensitivity,
                row, rowUnknown, correction, rowLocation);
            if (resolvedBranch.Valid && !await LocalValueValidAsync(schema,
                await ElementAsync(resolvedBranch.Value, state.Work), complete, state.Work))
            {
                await state.EmitAsync(new(code: DefinitionDiagnosticCodes.ValueInvalid, fieldId: fieldId, new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
                return (resolvedBranch.Present, resolvedBranch.Value, false);
            }
            return resolvedBranch;
        }
        bool missingSecret = active && !present && state.Draft && sensitivity == FieldSensitivity.Secret
            && schema.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence);
        if (missingSecret)
        {
            state.Deferred.Add(location[0]);
            if (location.Length == 1) state.RootDeferred.Add(location[0]);
            else state.NestedDeferred.Add(DefinitionPath.FromSegments(location));
            state.DeferredLocations.Add(DefinitionPath.FromSegments(location));
        }
        bool valid = !active || !present;
        if (active && required && !observed)
        {
            await state.EmitAsync(new(code: DefinitionDiagnosticCodes.ValueUnobserved, fieldId: fieldId, new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
        }
        if (active && !present && required && !missingSecret && observed)
        {
            state.UncertainLocations.Add(observedPath);
            state.Missing.Add((location[0], fieldId, safePath, correction));
            if (state.Observations is not null && state.DiagnosticObserved is not null)
                await state.DiagnosticObserved(new(code: DefinitionDiagnosticCodes.ValueRequired, fieldId: fieldId,
                    new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
        }
        JsonElement resolvedElement = default;
        bool containerPresent = active && present && value is JsonObject;
        if (active && present && !complete && schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence)
            await state.EmitAsync(new(code: DefinitionDiagnosticCodes.ValuePartiallyObserved, fieldId: fieldId,
                new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
        if (schema.Type == DefinitionNodeType.Mapping)
        {
            (resolvedElement, valid) = await _mapping.ResolveAsync(this, schema, value, present, location, fieldId,
                safePath, active, sensitivity, row, rowUnknown, correction, rowLocation: rowLocation, observedPath: observedPath, start, containerPresent: containerPresent,
                complete: complete, valid: valid);
        }
        else if (schema.Type == DefinitionNodeType.Sequence && active && present
            && value is JsonArray sequence)
        {
            valid = true;
            for (int index = 0; index < sequence.Count; index++)
            {
                string ordinal = index.ToString(CultureInfo.InvariantCulture);
                var child = await ResolveAsync(schema.Items!, sequence[index], present: true, [.. location, ordinal], fieldId,
                    [.. safePath, ordinal], active: true, @required: true, sensitivity, sequence[index] as JsonObject,
                    new(StringComparer.Ordinal), [.. correction, DefinitionLocationSegment.ArrayRow(index)],
                    DefinitionPath.FromSegments(location.Append(ordinal)));
                valid &= child.Valid;
                if (!child.Present) sequence[index] = null;
                else if (!ReferenceEquals(objA: sequence[index], objB: child.Value)) sequence[index] = child.Value;
            }
            resolvedElement = await ElementAsync(value, state.Work);
            valid &= await LocalValueValidAsync(schema, resolvedElement, complete, state.Work);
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
            resolvedElement = await ElementAsync(value, state.Work);
            valid = await LocalValueValidAsync(schema, resolvedElement, complete, state.Work);
        }
        if (active && present && !valid && !await LocalValueValidAsync(schema, resolvedElement, complete, state.Work))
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
        foreach (DefinitionNodeState node in state.Nodes.Skip(start))
        {
            if (state.Work is not null) await state.Work.VisitAsync();
            if (!node.IsObligation) continue;
            childObligation = true;
            break;
        }
        bool obligation = active && required && (schema.Type != DefinitionNodeType.Mapping || !childObligation);
        bool obligationReady = present && (schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence
            ? await LocalValueValidAsync(schema, resolvedElement, complete, state.Work) : valid);
        state.Nodes.Insert(start, new(fieldId, safePath, active: active, @required: required, provided: active && present, valid: valid,
            obligation: obligation, obligationReady: obligationReady, missing: !present, FieldDefinition.EffectiveSensitivity(schema, inherited),
            new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
        return (active && present, value, valid);
    }
}
