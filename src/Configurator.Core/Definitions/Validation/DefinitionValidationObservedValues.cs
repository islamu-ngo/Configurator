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

    internal enum Effect { Visit, ValidateNode, Emit, ObserveOnly, Materialize, CheckValue, FindDuplicate, MappingDependencies, MappingPredicate, MappingGuard }

    internal readonly record struct Step(Effect Kind, DefinitionDiagnostic? Diagnostic = null, JsonNode? Node = null,
        DefinitionNode? Schema = null, JsonElement Element = default, bool Complete = false);

    internal sealed class Resolution
    {
        internal (bool Present, JsonNode? Value, bool Valid) Result { get; set; }
        internal JsonElement Element { get; set; }
        internal bool Valid { get; set; }
        internal int Duplicate { get; set; }
        internal IEnumerable<string> Dependencies { get; set; } = [];
        internal bool? Verdict { get; set; }
        internal DefinitionValidationObservedMapping.Context? MappingContext { get; set; }
        internal string? Member { get; set; }
        internal IReadOnlySet<string>? Unknown { get; set; }
    }

    internal (bool Present, JsonNode? Value, bool Valid) Resolve(DefinitionNode schema, JsonNode? value,
        bool present, string[] location, string fieldId, string[] safePath, bool active, bool required,
        FieldSensitivity inherited, DefinitionLocationSegment[]? correction = null)
    {
        var resolution = new Resolution();
        using var steps = ResolveSteps(resolution, schema, value, present, location, fieldId, safePath, active, required, inherited,
            row: null, rowUnknown: null, correction, rowLocation: null);
        while (steps.MoveNext()) Settle(steps.Current, resolution);
        return resolution.Result;
    }

    private void Settle(Step step, Resolution resolution)
    {
        switch (step.Kind)
        {
            case Effect.Visit:
                state.Work!.Visit();
                break;
            case Effect.ValidateNode:
                state.Work!.Validation();
                break;
            case Effect.Emit:
                state.Emit(step.Diagnostic!);
                break;
            case Effect.ObserveOnly:
                state.SynchronousObserver?.Invoke(step.Diagnostic!);
                break;
            case Effect.Materialize:
                resolution.Element = Element(step.Node, state.Work);
                break;
            case Effect.CheckValue:
                resolution.Valid = LocalValueValid(step.Schema!, step.Element, step.Complete, state.Work);
                break;
            case Effect.FindDuplicate:
                resolution.Duplicate = DuplicateIndex(step.Schema!, step.Element, state.Work);
                break;
            case Effect.MappingDependencies:
                var context = resolution.MappingContext!;
                string member = resolution.Member!;
                resolution.Dependencies = context.Row is null
                    ? SiblingDependencies(SchemaReferencePaths(step.Schema!, state.Work), context.Location, member, context.Schema)
                    : SchemaReferences(step.Schema!, "item", state.Work)
                        .Where(dependency => context.Schema.Properties.ContainsKey(dependency) && dependency != member);
                break;
            case Effect.MappingPredicate:
                var predicateContext = resolution.MappingContext!;
                resolution.Verdict = predicates.Evaluate(step.Element, resolution.Unknown!,
                    predicateContext.Row is { } rowValue ? Element(rowValue, state.Work) : null,
                    predicateContext.RowUnknown, predicateContext.RowLocation);
                break;
            case Effect.MappingGuard:
                resolution.Verdict = EvaluateGuard(step.Element, (JsonObject)step.Node!, resolution.Unknown!,
                    resolution.MappingContext!.ObservedPath, state.InvalidLocations, state.Observations, state.Work);
                break;
        }
    }

    internal async ValueTask<(bool Present, JsonNode? Value, bool Valid)> ResolveAsync(DefinitionNode schema,
        JsonNode? value, bool present, string[] location, string fieldId,
        string[] safePath, bool active, bool required, FieldSensitivity inherited,
        JsonObject? row = null, HashSet<string>? rowUnknown = null,
        DefinitionLocationSegment[]? correction = null, DefinitionPath? rowLocation = null)
    {
        var resolution = new Resolution();
        using var steps = ResolveSteps(resolution, schema, value, present, location, fieldId, safePath, active, required, inherited,
            row, rowUnknown, correction, rowLocation);
        while (steps.MoveNext())
        {
            Step step = steps.Current;
            switch (step.Kind)
            {
                case Effect.Visit:
                    await state.Work!.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case Effect.ValidateNode:
                    await state.Work!.ValidationAsync().ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case Effect.Emit:
                    await state.EmitAsync(step.Diagnostic!).ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case Effect.ObserveOnly:
                    if (state.DiagnosticObserved is { } observe)
                        await observe(step.Diagnostic!).ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case Effect.Materialize:
                    resolution.Element = await ElementAsync(step.Node, state.Work).ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case Effect.CheckValue:
                    resolution.Valid = await LocalValueValidAsync(step.Schema!, step.Element, step.Complete, state.Work)
                        .ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case Effect.FindDuplicate:
                    resolution.Duplicate = await DuplicateIndexAsync(step.Schema!, step.Element, state.Work)
                        .ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case Effect.MappingDependencies:
                    var context = resolution.MappingContext!;
                    string member = resolution.Member!;
                    resolution.Dependencies = context.Row is null
                        ? SiblingDependencies(await SchemaReferencePathsAsync(step.Schema!, state.Work).ConfigureAwait(continueOnCapturedContext: false),
                            context.Location, member, context.Schema)
                        : (await SchemaReferencesAsync(step.Schema!, "item", state.Work).ConfigureAwait(continueOnCapturedContext: false))
                            .Where(dependency => context.Schema.Properties.ContainsKey(dependency) && dependency != member);
                    break;
                case Effect.MappingPredicate:
                    var predicateContext = resolution.MappingContext!;
                    resolution.Verdict = await predicates.EvaluateAsync(step.Element, resolution.Unknown!,
                        predicateContext.Row is { } rowValue
                            ? await ElementAsync(rowValue, state.Work).ConfigureAwait(continueOnCapturedContext: false) : null,
                        predicateContext.RowUnknown, predicateContext.RowLocation).ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case Effect.MappingGuard:
                    resolution.Verdict = await EvaluateGuardAsync(step.Element, (JsonObject)step.Node!, resolution.Unknown!,
                        state.Observations, state.Work, resolution.MappingContext!.ObservedPath, state.InvalidLocations)
                        .ConfigureAwait(continueOnCapturedContext: false);
                    break;
            }
        }
        return resolution.Result;
    }

    internal IEnumerator<Step> ResolveSteps(Resolution resolution, DefinitionNode schema,
        JsonNode? value, bool present, string[] location, string fieldId,
        string[] safePath, bool active, bool required, FieldSensitivity inherited,
        JsonObject? row, HashSet<string>? rowUnknown, DefinitionLocationSegment[]? correction, DefinitionPath? rowLocation)
    {
        correction ??= [];
        active &= state.InScope(location);
        required &= active;
        state.CancellationToken.ThrowIfCancellationRequested();
        if (state.Work is not null) yield return new(Effect.ValidateNode);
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
            yield return new(Effect.Materialize, Node: value);
            DefinitionNode? branch = SelectVariant(schema, resolution.Element);
            if (branch is null)
            {
                state.InvalidLocations.Add(observedPath);
                yield return new(Effect.Emit, Diagnostic: NodeDiagnostic(DefinitionDiagnosticCodes.ValueVariant));
                state.Nodes.Add(new(fieldId, safePath, active: true, required, provided: true, valid: false, required, obligationReady: false, missing: false,
                    FieldDefinition.EffectiveSensitivity(schema, inherited),
                    new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
                resolution.Result = (true, value, false);
                yield break;
            }
            using (var steps = ResolveSteps(resolution, branch, value, present: true, location, fieldId, safePath, active: true, required,
                sensitivity, row, rowUnknown, correction, rowLocation))
                while (steps.MoveNext()) yield return steps.Current;
            var resolvedBranch = resolution.Result;
            if (resolvedBranch.Valid)
            {
                yield return new(Effect.Materialize, Node: resolvedBranch.Value);
                yield return Check(resolution.Element);
                if (!resolution.Valid)
                {
                    yield return new(Effect.Emit, Diagnostic: NodeDiagnostic(DefinitionDiagnosticCodes.ValueInvalid));
                    resolvedBranch.Valid = false;
                }
            }
            resolution.Result = resolvedBranch;
            yield break;
        }
        using (var steps = PresenceSteps())
            while (steps.MoveNext()) yield return steps.Current;
        bool valid = !active || !present;
        JsonElement resolvedElement = default;
        bool containerPresent = active && present && value is JsonObject;
        if (schema.Type == DefinitionNodeType.Mapping)
        {
            using var steps = _mapping.ResolveSteps(this, resolution, new()
            {
                Schema = schema, Value = value, Present = present, Location = location, FieldId = fieldId, SafePath = safePath,
                Active = active, Sensitivity = sensitivity, Row = row, RowUnknown = rowUnknown, Correction = correction,
                RowLocation = rowLocation, ObservedPath = observedPath, Start = start, ContainerPresent = containerPresent,
                Complete = complete, Valid = valid
            });
            while (steps.MoveNext()) yield return steps.Current;
            resolvedElement = resolution.Element;
            valid = resolution.Valid;
        }
        else if (schema.Type == DefinitionNodeType.Sequence && active && present
            && value is JsonArray sequence)
        {
            valid = true;
            for (int index = 0; index < sequence.Count; index++)
            {
                string ordinal = index.ToString(CultureInfo.InvariantCulture);
                using var steps = ResolveSteps(resolution, schema.Items!, sequence[index], present: true, [.. location, ordinal], fieldId,
                    [.. safePath, ordinal], active: true, @required: true, sensitivity, sequence[index] as JsonObject,
                    new(StringComparer.Ordinal), [.. correction, DefinitionLocationSegment.ArrayRow(index)],
                    DefinitionPath.FromSegments(location.Append(ordinal)));
                while (steps.MoveNext()) yield return steps.Current;
                var child = resolution.Result;
                valid &= child.Valid;
                if (!child.Present) sequence[index] = null;
                else if (!ReferenceEquals(objA: sequence[index], objB: child.Value)) sequence[index] = child.Value;
            }
            yield return new(Effect.Materialize, Node: value);
            resolvedElement = resolution.Element;
            yield return Check(resolvedElement);
            valid &= resolution.Valid;
            yield return new(Effect.FindDuplicate, Schema: schema, Element: resolvedElement);
            int duplicate = resolution.Duplicate;
            if (duplicate >= 0)
            {
                JsonElement uniqueBy = schema.Keywords.GetProperty("x-configurator").GetProperty("uniqueBy");
                yield return new(Effect.Emit, Diagnostic: new(code: DefinitionDiagnosticCodes.ValueDuplicate, fieldId: fieldId, new DefinitionCorrectionLocation(state.Answers.InputRevision,
                    [.. correction, DefinitionLocationSegment.ArrayRow(duplicate),
                     .. DefinitionUniqueKey.Paths(uniqueBy)[0].Segments.Select(DefinitionLocationSegment.Property)])));
            }
        }
        else if (active && present)
        {
            yield return new(Effect.Materialize, Node: value);
            resolvedElement = resolution.Element;
            yield return Check(resolvedElement);
            valid = resolution.Valid;
        }
        bool childObligation = false;
        if (active && present && !valid)
        {
            yield return Check(resolvedElement);
            if (!resolution.Valid) state.InvalidLocations.Add(observedPath);
        }
        using (var steps = CompletionSteps())
            while (steps.MoveNext()) yield return steps.Current;
        bool obligationReady = present && valid;
        if (present && IsContainer())
        {
            yield return Check(resolvedElement);
            obligationReady = resolution.Valid;
        }
        PublishNode(obligationReady);
        resolution.Result = (active && present, value, valid);

        Step Check(JsonElement element) => new(Effect.CheckValue, Schema: schema, Element: element, Complete: complete);

        IEnumerator<Step> PresenceSteps()
        {
            bool missingSecret = active && !present && state.Draft && sensitivity == FieldSensitivity.Secret && !IsContainer();
            if (missingSecret)
            {
                state.Deferred.Add(location[0]);
                if (location.Length == 1) state.RootDeferred.Add(location[0]);
                else state.NestedDeferred.Add(observedPath);
                state.DeferredLocations.Add(observedPath);
            }
            if (active && required && !observed)
                yield return new(Effect.Emit, Diagnostic: NodeDiagnostic(DefinitionDiagnosticCodes.ValueUnobserved));
            if (active && !present && required && !missingSecret && observed)
            {
                state.UncertainLocations.Add(observedPath);
                state.Missing.Add((location[0], fieldId, safePath, correction));
                // Requirement settlement owns publication, but inspection can record proved absence now.
                if (state.Observations is not null)
                    yield return new(Effect.ObserveOnly, Diagnostic: NodeDiagnostic(DefinitionDiagnosticCodes.ValueRequired));
            }
            if (active && present && !complete && IsContainer())
                yield return new(Effect.Emit, Diagnostic: NodeDiagnostic(DefinitionDiagnosticCodes.ValuePartiallyObserved));
        }

        DefinitionDiagnostic NodeDiagnostic(string code) =>
            new(code: code, fieldId: fieldId, new DefinitionCorrectionLocation(state.Answers.InputRevision, correction));

        IEnumerator<Step> CompletionSteps()
        {
            if (active && present && !valid && state.Diagnostics.Count == diagnosticsBefore)
            {
                IReadOnlyList<string> secretFailures = schema.Secret is { } secret && resolvedElement.ValueKind == JsonValueKind.String
                    ? SecretValueValidator.Validate(secret, resolvedElement.GetString()!) : [];
                IReadOnlyList<string> codes = secretFailures.Count != 0 ? secretFailures
                    : FormatInvalid(schema, resolvedElement) ? [DefinitionDiagnosticCodes.FormatInvalid] : [DefinitionDiagnosticCodes.ValueInvalid];
                foreach (string code in codes)
                    yield return new(Effect.Emit, Diagnostic: NodeDiagnostic(code));
            }
            foreach (DefinitionNodeState node in state.Nodes.Skip(start))
            {
                if (state.Work is not null) yield return new(Effect.Visit);
                if (!node.IsObligation) continue;
                childObligation = true;
                yield break;
            }
        }

        bool IsContainer() => schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence;

        void PublishNode(bool obligationReady)
        {
            bool obligation = active && required && (schema.Type != DefinitionNodeType.Mapping || !childObligation);
            state.Nodes.Insert(start, new(fieldId, safePath, active: active, @required: required, provided: active && present, valid: valid,
                obligation: obligation, obligationReady: obligationReady, missing: !present, FieldDefinition.EffectiveSensitivity(schema, inherited),
                new DefinitionCorrectionLocation(state.Answers.InputRevision, correction)));
        }
    }
}
