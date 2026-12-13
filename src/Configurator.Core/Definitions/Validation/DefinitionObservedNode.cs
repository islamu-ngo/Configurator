namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using static Configurator.Core.Definitions.DefinitionLocalValueRules;
using static Configurator.Core.Definitions.DefinitionValidationObservedValues;
using static Configurator.Core.Definitions.DefinitionValidator;

/// <summary>One observed node. Child traversals share the driver but keep their own presence and completion state.</summary>
internal sealed class DefinitionObservedNode(DefinitionValidationState state, DefinitionValidationConstraints constraints,
    DefinitionValidationPredicates predicates, DefinitionValidationObservedValues values, Resolution resolution,
    DefinitionNode schema, JsonNode? value, bool present, string[] location, string fieldId,
    string[] safePath, bool active, bool required, FieldSensitivity inherited, JsonObject? row, HashSet<string>? rowUnknown,
    DefinitionLocationSegment[] correction, DefinitionPath? rowLocation)
{
    private DefinitionPath _observedPath = null!;
    private bool _observed;
    private bool _complete;
    private int _start;
    private int _diagnosticsBefore;
    private FieldSensitivity _sensitivity;
    private bool _valid;
    private bool _childObligation;
    private JsonElement _resolvedElement;

    internal IEnumerator<Step> Steps()
    {
        active &= state.InScope(location);
        required &= active;
        state.CancellationToken.ThrowIfCancellationRequested();
        if (state.Work is not null) yield return new() { Kind = Effect.ValidateNode };
        state.Budget.Node(location.Length);
        Initialize();
        if (active && present && value is not null && schema.Variants.Count > 0)
        {
            foreach (Step step in ResolveVariant()) yield return step;
            yield break;
        }
        foreach (Step step in PresenceSteps()) yield return step;
        foreach (Step step in ResolveValue()) yield return step;
        foreach (Step step in CompleteNode()) yield return step;
    }

    private void Initialize()
    {
        _observedPath = DefinitionPath.FromSegments(location);
        _observed = state.Observations is null || state.Observations.State(_observedPath) != DefinitionImportObservationState.Unobserved;
        _complete = state.Observations is null || state.Observations.Complete(_observedPath);
        _start = state.Nodes.Count;
        _diagnosticsBefore = state.Diagnostics.Count;
        _sensitivity = (FieldSensitivity)Math.Max(val1: (int)inherited, val2: (int)FieldDefinition.SensitivityOf(schema));
        ResolvePresence();
        if (active && present && value is JsonObject) constraints.Track(schema, fieldId, location, correction);
    }

    private void ResolvePresence()
    {
        if (!active || state.Answers.Omitted.Contains(_observedPath)) present = false;
        else if (state.Observations is null && !present && schema.Keywords.TryGetProperty("x-configurator", out JsonElement metadata)
            && metadata.TryGetProperty("initialValue", out JsonElement initial))
        {
            value = JsonNode.Parse(initial.GetRawText());
            present = true;
        }
    }

    private IEnumerable<Step> ResolveVariant()
    {
        yield return new() { Kind = Effect.Materialize, Node = value };
        DefinitionNode? branch = SelectVariant(schema, resolution.Element);
        if (branch is null)
        {
            state.InvalidLocations.Add(_observedPath);
            yield return Step.Emit(NodeDiagnostic(DefinitionDiagnosticCodes.ValueVariant));
            state.Nodes.Add(new(fieldId, safePath, active: true, required, provided: true, valid: false, required, obligationReady: false, missing: false,
                FieldDefinition.EffectiveSensitivity(schema, inherited),
                new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
            resolution.Result = (true, value, false);
            yield break;
        }
        using (var steps = values.ResolveSteps(resolution, branch, value, present: true, location, fieldId, safePath, active: true, required,
            _sensitivity, row, rowUnknown, correction, rowLocation))
            while (steps.MoveNext()) yield return steps.Current;
        var resolvedBranch = resolution.Result;
        if (resolvedBranch.Valid)
        {
            yield return new() { Kind = Effect.Materialize, Node = resolvedBranch.Value };
            yield return Check(resolution.Element);
            if (!resolution.Valid)
            {
                yield return Step.Emit(NodeDiagnostic(DefinitionDiagnosticCodes.ValueInvalid));
                resolvedBranch.Valid = false;
            }
        }
        resolution.Result = resolvedBranch;
    }

    private IEnumerable<Step> ResolveValue()
    {
        _valid = !active || !present;
        if (schema.Type == DefinitionNodeType.Mapping)
        {
            var mapping = new DefinitionValidationObservedMapping(state, predicates, values, resolution, MappingContext());
            using var steps = mapping.ResolveSteps();
            while (steps.MoveNext()) yield return steps.Current;
            _resolvedElement = resolution.Element;
            _valid = resolution.Valid;
        }
        else if (!active || !present) yield break;
        else if (schema.Type == DefinitionNodeType.Sequence && value is JsonArray sequence)
        {
            foreach (Step step in ResolveSequence(sequence)) yield return step;
        }
        else
        {
            yield return new() { Kind = Effect.Materialize, Node = value };
            _resolvedElement = resolution.Element;
            yield return Check(_resolvedElement);
            _valid = resolution.Valid;
        }
    }

    private DefinitionValidationObservedMapping.Context MappingContext() => new()
    {
        Schema = schema,
        Value = value,
        Present = present,
        Location = location,
        FieldId = fieldId,
        SafePath = safePath,
        Active = active,
        Sensitivity = _sensitivity,
        Row = row,
        RowUnknown = rowUnknown,
        Correction = correction,
        RowLocation = rowLocation,
        ObservedPath = _observedPath,
        Start = _start,
        ContainerPresent = active && present && value is JsonObject,
        Complete = _complete,
        Valid = _valid
    };

    private IEnumerable<Step> ResolveSequence(JsonArray sequence)
    {
        _valid = true;
        for (int index = 0; index < sequence.Count; index++)
        {
            string ordinal = index.ToString(CultureInfo.InvariantCulture);
            using var steps = values.ResolveSteps(resolution, schema.Items!, sequence[index], present: true, [.. location, ordinal], fieldId,
                [.. safePath, ordinal], active: true, @required: true, _sensitivity, sequence[index] as JsonObject,
                new(StringComparer.Ordinal), [.. correction, DefinitionLocationSegment.ArrayRow(index)],
                DefinitionPath.FromSegments(location.Append(ordinal)));
            while (steps.MoveNext()) yield return steps.Current;
            var child = resolution.Result;
            _valid &= child.Valid;
            if (!child.Present) sequence[index] = null;
            else if (!ReferenceEquals(objA: sequence[index], objB: child.Value)) sequence[index] = child.Value;
        }
        yield return new() { Kind = Effect.Materialize, Node = value };
        _resolvedElement = resolution.Element;
        yield return Check(_resolvedElement);
        _valid &= resolution.Valid;
        yield return new() { Kind = Effect.FindDuplicate, Schema = schema, Element = _resolvedElement };
        int duplicate = resolution.Duplicate;
        if (duplicate >= 0)
        {
            JsonElement uniqueBy = schema.Keywords.GetProperty("x-configurator").GetProperty("uniqueBy");
            yield return Step.Emit(new(code: DefinitionDiagnosticCodes.ValueDuplicate, fieldId: fieldId, new DefinitionCorrectionLocation(state.Answers.InputRevision,
                [.. correction, DefinitionLocationSegment.ArrayRow(duplicate),
                 .. DefinitionUniqueKey.Paths(uniqueBy)[0].Segments.Select(DefinitionLocationSegment.Property)])));
        }
    }

    private IEnumerable<Step> CompleteNode()
    {
        if (active && present && !_valid)
        {
            yield return Check(_resolvedElement);
            if (!resolution.Valid) state.InvalidLocations.Add(_observedPath);
        }
        foreach (Step step in CompletionSteps()) yield return step;
        bool obligationReady = present && _valid;
        if (present && IsContainer())
        {
            yield return Check(_resolvedElement);
            obligationReady = resolution.Valid;
        }
        PublishNode(obligationReady);
        resolution.Result = (active && present, value, _valid);
    }

    private Step Check(JsonElement element) => new() { Kind = Effect.CheckValue, Schema = schema, Element = element, Complete = _complete };

    private IEnumerable<Step> PresenceSteps()
    {
        bool missingSecret = DeferMissingSecret();
        if (active && required && !_observed)
            yield return Step.Emit(NodeDiagnostic(DefinitionDiagnosticCodes.ValueUnobserved));
        if (required && !present && !missingSecret && _observed)
        {
            state.UncertainLocations.Add(_observedPath);
            state.Missing.Add((location[0], fieldId, safePath, correction));
            // Requirement settlement owns publication, but inspection can record proved absence now.
            if (state.Observations is not null)
                yield return new() { Kind = Effect.ObserveOnly, Diagnostic = NodeDiagnostic(DefinitionDiagnosticCodes.ValueRequired) };
        }
        if (PartiallyObserved()) yield return Step.Emit(NodeDiagnostic(DefinitionDiagnosticCodes.ValuePartiallyObserved));
    }

    private bool PartiallyObserved() => active && present && !_complete && IsContainer();

    private bool DeferMissingSecret()
    {
        if (!active || present || !state.Draft || _sensitivity != FieldSensitivity.Secret || IsContainer()) return false;
        state.Deferred.Add(location[0]);
        if (location.Length == 1) state.RootDeferred.Add(location[0]);
        else state.NestedDeferred.Add(_observedPath);
        state.DeferredLocations.Add(_observedPath);
        return true;
    }

    private DefinitionDiagnostic NodeDiagnostic(string code) =>
        new(code: code, fieldId: fieldId, new DefinitionCorrectionLocation(state.Answers.InputRevision, correction));

    private IEnumerable<Step> CompletionSteps()
    {
        if (active && present && !_valid && state.Diagnostics.Count == _diagnosticsBefore)
            foreach (string code in FailureCodes(schema, _resolvedElement))
                yield return Step.Emit(NodeDiagnostic(code));
        foreach (DefinitionNodeState node in state.Nodes.Skip(_start))
        {
            if (state.Work is not null) yield return new() { Kind = Effect.Visit };
            if (!node.IsObligation) continue;
            _childObligation = true;
            yield break;
        }
    }

    private bool IsContainer() => schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence;

    private void PublishNode(bool obligationReady)
    {
        bool obligation = active && required && (schema.Type != DefinitionNodeType.Mapping || !_childObligation);
        state.Nodes.Insert(_start, new(fieldId, safePath, active: active, @required: required, provided: active && present, valid: _valid,
            obligation: obligation, obligationReady: obligationReady, missing: !present, FieldDefinition.EffectiveSensitivity(schema, inherited),
            new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
    }
}
