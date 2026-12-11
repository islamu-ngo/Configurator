namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Secrets;

using static Configurator.Core.Definitions.DefinitionValidator;

internal sealed class DefinitionValidationRootValues(DefinitionValidationState state, DefinitionValidationConstraints constraints,
    DefinitionValidationPredicates predicates)
{
    private readonly HashSet<string> _visiting = new(StringComparer.Ordinal);
    private readonly DefinitionValidationElementValues _elements = new(state, constraints, predicates);
    private readonly DefinitionValidationObservedValues _observed = new(state, constraints, predicates);

    private enum RootEffect { Visit, Dependencies, Applicability, ResolveField, ResolveEntry }

    private readonly record struct RootStep(RootEffect Effect, FieldDefinition? Field = null,
        string? EntryName = null, JsonElement Value = default, int EntryIndex = 0);

    private sealed class RootResolution
    {
        internal IEnumerable<string> Dependencies { get; set; } = [];
        internal bool? Applies { get; set; }
        internal bool Active { get; set; }
        internal bool Present { get; set; }
    }

    internal void ResolveRoots()
    {
        if (state.Observations is not null || state.Work is not null)
        {
            ResolveObservedRoots();
            return;
        }
        using var steps = OrdinarySteps();
        while (steps.MoveNext())
            state.Diagnostics.Add(steps.Current ?? throw new InvalidOperationException("unexpected-synchronous-root-yield"));
    }

    private void ResolveObservedRoots()
    {
        var resolution = new RootResolution();
        using var steps = ObservedSteps(resolution);
        while (steps.MoveNext())
        {
            RootStep step = steps.Current;
            switch (step.Effect)
            {
                case RootEffect.Visit:
                    state.Work!.Visit();
                    break;
                case RootEffect.Dependencies:
                    resolution.Dependencies = SchemaReferences(step.Field!.Node, "root", state.Work);
                    break;
                case RootEffect.Applicability:
                    resolution.Applies = predicates.Evaluate(step.Value, state.Unknown());
                    break;
                case RootEffect.ResolveField:
                    resolution.Present = ResolveObservedField(step.Field!, resolution.Active);
                    break;
                case RootEffect.ResolveEntry:
                    ResolveObservedEntry(step.EntryName!, step.Value, step.EntryIndex);
                    break;
            }
        }
    }

    internal async ValueTask ResolveRootsAsync()
    {
        if (state.Observations is null && state.Work is null)
        {
            using var steps = OrdinarySteps();
            while (steps.MoveNext())
            {
                if (steps.Current is { } diagnostic)
                    await state.EmitAsync(diagnostic).ConfigureAwait(continueOnCapturedContext: false);
                else
                    await state.YieldGate!.StepAsync().ConfigureAwait(continueOnCapturedContext: false);
            }
            return;
        }

        var resolution = new RootResolution();
        using var observed = ObservedSteps(resolution);
        while (observed.MoveNext())
        {
            RootStep step = observed.Current;
            switch (step.Effect)
            {
                case RootEffect.Visit:
                    await state.Work!.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case RootEffect.Dependencies:
                    resolution.Dependencies = await SchemaReferencesAsync(step.Field!.Node, "root", state.Work)
                        .ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case RootEffect.Applicability:
                    resolution.Applies = await predicates.EvaluateAsync(step.Value, state.Unknown())
                        .ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case RootEffect.ResolveField:
                    resolution.Present = await ResolveObservedFieldAsync(step.Field!, resolution.Active)
                        .ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case RootEffect.ResolveEntry:
                    await ResolveObservedEntryAsync(step.EntryName!, step.Value, step.EntryIndex)
                        .ConfigureAwait(continueOnCapturedContext: false);
                    break;
            }
        }
    }

    private IEnumerator<RootStep> ObservedSteps(RootResolution resolution)
    {
        foreach (FieldDefinition field in state.RootFields)
        {
            using var steps = Activate(field);
            while (steps.MoveNext()) yield return steps.Current;
        }
        if (state.RootSchema.AdditionalProperties is not null)
        {
            int entry = 0;
            foreach ((string name, JsonElement supplied) in state.Answers.Values)
            {
                if (state.Fields.ContainsKey(name)) continue;
                yield return new(RootEffect.ResolveEntry, EntryName: name, Value: supplied, EntryIndex: entry);
                entry++;
            }
        }

        IEnumerator<RootStep> Activate(FieldDefinition field)
        {
            state.CancellationToken.ThrowIfCancellationRequested();
            if (state.Work is not null) yield return new(RootEffect.Visit);
            if (!BeginActivation(field)) yield break;
            yield return new(RootEffect.Dependencies, Field: field);
            foreach (string dependency in resolution.Dependencies)
                if (dependency != field.Name && state.Fields.TryGetValue(dependency, out FieldDefinition? controller))
                {
                    using var steps = Activate(controller);
                    while (steps.MoveNext()) yield return steps.Current;
                }
            bool inScope = state.InScope([field.Name]);
            bool? applies = true;
            if (field.ActiveWhen is { } condition)
            {
                yield return new(RootEffect.Applicability, Value: condition);
                applies = resolution.Applies;
            }
            bool active = RecordApplicability(field, inScope, applies);
            int before = state.Diagnostics.Count;
            resolution.Active = active;
            yield return new(RootEffect.ResolveField, Field: field);
            RecordField(field, active: active, present: resolution.Present, diagnosticCountBefore: before);
            FinishActivation(field, before);
        }
    }

    private IEnumerator<DefinitionDiagnostic?> OrdinarySteps()
    {
        var resolution = new DefinitionValidationElementValues.Resolution();
        foreach (FieldDefinition field in state.RootFields)
        {
            using var steps = Activate(field);
            while (steps.MoveNext()) yield return steps.Current;
        }
        if (state.RootSchema.AdditionalProperties is { } rootMap)
        {
            int entry = 0;
            foreach ((string name, JsonElement supplied) in state.Answers.Values)
            {
                if (state.Fields.ContainsKey(name)) continue;
                using var steps = _elements.ResolveSteps(resolution, rootMap, supplied, present: true, [name], "",
                    ["@entry", entry.ToString(CultureInfo.InvariantCulture)], active: true, @required: true, state.RootSensitivity,
                    correction: [DefinitionLocationSegment.MapEntry(entry)]);
                while (steps.MoveNext()) yield return steps.Current;
                var resolved = resolution.Result;
                if (resolved.Present) state.Effective.Add(name, resolved.Modified ? resolved.Value : resolved.Value.Clone());
                entry++;
            }
        }

        IEnumerator<DefinitionDiagnostic?> Activate(FieldDefinition field)
        {
            state.CancellationToken.ThrowIfCancellationRequested();
            if (!BeginActivation(field)) yield break;
            foreach (string dependency in SchemaReferences(field.Node, "root"))
                if (dependency != field.Name && state.Fields.TryGetValue(dependency, out FieldDefinition? controller))
                {
                    using var steps = Activate(controller);
                    while (steps.MoveNext()) yield return steps.Current;
                }
            bool inScope = state.InScope([field.Name]);
            bool? applies = field.ActiveWhen is { } condition ? predicates.Evaluate(condition, state.Unknown()) : true;
            bool active = RecordApplicability(field, inScope, applies);
            bool supplied = state.Answers.Values.TryGetValue(field.Name, out JsonElement source);
            int before = state.Diagnostics.Count;
            if (field.Node.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence) && field.Node.Variants.Count == 0)
            {
                if (state.YieldGate is not null) yield return null;
                ResolveRootScalar(field, source, present: supplied, active: active, @required: active && field.Required);
            }
            else
            {
                using var steps = _elements.ResolveSteps(resolution, field.Node, supplied ? source : null, supplied, [field.Name],
                    field.Id, [], active: active, @required: active && field.Required, state.RootSensitivity);
                while (steps.MoveNext()) yield return steps.Current;
                var resolved = resolution.Result;
                predicates.CurrentRootState = null;
                if (active && resolved.Present) state.Effective.Add(field.Name, resolved.Modified ? resolved.Value : resolved.Value.Clone());
                RecordField(field, active: active, present: resolved.Present, diagnosticCountBefore: before);
            }
            FinishActivation(field, before);
        }
    }

    private bool ResolveObservedField(FieldDefinition field, bool active)
    {
        bool supplied = state.Answers.Values.TryGetValue(field.Name, out JsonElement source);
        var resolved = _observed.Resolve(field.Node, supplied ? JsonNode.Parse(source.GetRawText()) : null,
            supplied, [field.Name], field.Id, [], active: active, @required: active && field.Required, state.RootSensitivity);
        predicates.CurrentRoot = null;
        if (active && resolved.Present)
            state.Effective.Add(field.Name, Element(resolved.Value, state.Work));
        return resolved.Present;
    }

    private void ResolveObservedEntry(string name, JsonElement supplied, int entry)
    {
        var resolved = _observed.Resolve(state.RootSchema.AdditionalProperties!, JsonNode.Parse(supplied.GetRawText()),
            present: true, [name], "", ["@entry", entry.ToString(CultureInfo.InvariantCulture)], active: true, @required: true,
            state.RootSensitivity, correction: [DefinitionLocationSegment.MapEntry(entry)]);
        if (resolved.Present)
            state.Effective.Add(name, Element(resolved.Value, state.Work));
    }

    private async ValueTask<bool> ResolveObservedFieldAsync(FieldDefinition field, bool active)
    {
        bool supplied = state.Answers.Values.TryGetValue(field.Name, out JsonElement source);
        JsonNode? value = supplied ? JsonNode.Parse(source.GetRawText()) : null;
        var resolved = await _observed.ResolveAsync(field.Node, value, supplied, [field.Name], field.Id, [], active: active,
            @required: active && field.Required, state.RootSensitivity).ConfigureAwait(continueOnCapturedContext: false);
        predicates.CurrentRoot = null;
        if (active && resolved.Present)
            state.Effective.Add(field.Name, await ElementAsync(resolved.Value, state.Work).ConfigureAwait(continueOnCapturedContext: false));
        return resolved.Present;
    }

    private async ValueTask ResolveObservedEntryAsync(string name, JsonElement supplied, int entry)
    {
        var resolved = await _observed.ResolveAsync(state.RootSchema.AdditionalProperties!, JsonNode.Parse(supplied.GetRawText()),
            present: true, [name], "", ["@entry", entry.ToString(CultureInfo.InvariantCulture)], active: true, @required: true,
            state.RootSensitivity, correction: [DefinitionLocationSegment.MapEntry(entry)]).ConfigureAwait(continueOnCapturedContext: false);
        if (resolved.Present)
            state.Effective.Add(name, await ElementAsync(resolved.Value, state.Work).ConfigureAwait(continueOnCapturedContext: false));
    }

    private bool BeginActivation(FieldDefinition field)
    {
        if (state.States.ContainsKey(field.Name)) return false;
        if (!_visiting.Add(field.Name)) throw new DefinitionException(DefinitionDiagnosticCodes.ActivationCycle);
        return true;
    }

    private bool RecordApplicability(FieldDefinition field, bool inScope, bool? applies)
    {
        if (applies is null && inScope)
        {
            state.Unresolved.Add(field.Name);
            state.UncertainLocations.Add(DefinitionPath.FromSegments([field.Name]));
        }
        return applies == true && inScope;
    }

    private void RecordField(FieldDefinition field, bool active, bool present, int diagnosticCountBefore) =>
        state.States.Add(field.Name, new(field, active: active, @required: active && field.Required,
            provided: active && present, error: state.Diagnostics.Count != diagnosticCountBefore));

    private void FinishActivation(FieldDefinition field, int diagnosticCountBefore)
    {
        if (state.Diagnostics.Count != diagnosticCountBefore) state.InvalidControllers.Add(field.Name);
        _visiting.Remove(field.Name);
    }

    private void ResolveRootScalar(FieldDefinition field, JsonElement scalarElement, bool present, bool active, bool required)
    {
        DefinitionNode schema = field.Node;
        state.Budget.Node(1);
        DefinitionPath? observedPath = null;
        DefinitionPath GetPath() => observedPath ??= DefinitionPath.FromSegments([field.Name]);

        if (!active || (state.Answers.Omitted.Count > 0 && state.Answers.Omitted.Contains(GetPath())))
        {
            present = false;
        }
        else if (!present && schema.Keywords.TryGetProperty("x-configurator", out JsonElement metadata)
            && metadata.TryGetProperty("initialValue", out JsonElement initial))
        {
            scalarElement = initial;
            present = true;
        }

        var sensitivity = (FieldSensitivity)Math.Max(val1: (int)state.RootSensitivity, val2: (int)FieldDefinition.SensitivityOf(schema));
        bool missingSecret = active && !present && state.Draft && sensitivity == FieldSensitivity.Secret;
        if (missingSecret)
        {
            DefinitionPath path = GetPath();
            state.Deferred.Add(field.Name);
            state.RootDeferred.Add(field.Name);
            state.DeferredLocations.Add(path);
        }

        if (active && !present && required && !missingSecret)
        {
            state.UncertainLocations.Add(GetPath());
            state.Missing.Add((field.Name, field.Id, [], []));
        }

        bool valid = true;
        if (active && present)
        {
            state.Effective.Add(field.Name, scalarElement.Clone());
            valid = LocalScalarValueValid(schema, scalarElement);
            if (!valid)
            {
                state.InvalidLocations.Add(GetPath());
                IReadOnlyList<string> secretFailures = schema.Secret is { } secret && scalarElement.ValueKind == JsonValueKind.String
                    ? SecretValueValidator.Validate(secret, scalarElement.GetString()!) : [];
                IReadOnlyList<string> codes = secretFailures.Count != 0 ? secretFailures
                    : FormatInvalid(schema, scalarElement) ? [DefinitionDiagnosticCodes.FormatInvalid] : [DefinitionDiagnosticCodes.ValueInvalid];
                foreach (string code in codes)
                    state.Diagnostics.Add(new(code: code, fieldId: field.Id, state.EmptyRootLocation));
            }
        }

        bool obligation = active && required;
        bool obligationReady = present && valid;
        state.Nodes.Add(new(field.Id, [], active: active, @required: required, provided: active && present, valid: valid,
            obligation: obligation, obligationReady: obligationReady, missing: !present, FieldDefinition.EffectiveSensitivity(schema, state.RootSensitivity),
            state.EmptyRootLocation));
        state.States.Add(field.Name, new(field, active: active, @required: required, provided: active && present, error: !valid));
    }
}
