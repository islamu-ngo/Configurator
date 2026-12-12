namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;

using static Configurator.Core.Definitions.DefinitionValidator;

internal sealed class DefinitionValidationRootValues(DefinitionValidationState state, DefinitionValidationConstraints constraints,
    DefinitionValidationPredicates predicates)
{
    private readonly HashSet<string> _visiting = new(StringComparer.Ordinal);
    private readonly DefinitionValidationElementValues _elements = new(state, constraints, predicates);
    private readonly DefinitionObservedRootReader _observed = new(state, constraints, predicates);

    private enum RootEffect { Visit, Dependencies, Applicability, ResolveField, ResolveEntry }

    private readonly record struct RootStep
    {
        internal required RootEffect Effect { get; init; }
        internal FieldDefinition? Field { get; init; }
        internal string? EntryName { get; init; }
        internal JsonElement Value { get; init; }
        internal int EntryIndex { get; init; }
    }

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
                    resolution.Present = _observed.ResolveField(step.Field!, resolution.Active);
                    break;
                case RootEffect.ResolveEntry:
                    _observed.ResolveEntry(step.EntryName!, step.Value, step.EntryIndex);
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
        await ResolveObservedRootsAsync().ConfigureAwait(continueOnCapturedContext: false);
    }

    private async ValueTask ResolveObservedRootsAsync()
    {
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
                    resolution.Dependencies = await DefinitionValidationReferences.SchemaReferencesAsync(step.Field!.Node, "root", state.Work)
                        .ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case RootEffect.Applicability:
                    resolution.Applies = await predicates.EvaluateAsync(step.Value, state.Unknown())
                        .ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case RootEffect.ResolveField:
                    resolution.Present = await _observed.ResolveFieldAsync(step.Field!, resolution.Active)
                        .ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case RootEffect.ResolveEntry:
                    await _observed.ResolveEntryAsync(step.EntryName!, step.Value, step.EntryIndex)
                        .ConfigureAwait(continueOnCapturedContext: false);
                    break;
            }
        }
    }

    private IEnumerator<RootStep> ObservedSteps(RootResolution resolution)
    {
        foreach (FieldDefinition field in state.RootFields)
        {
            using var steps = ActivateObserved(field, resolution);
            while (steps.MoveNext()) yield return steps.Current;
        }
        if (state.RootSchema.AdditionalProperties is not null)
        {
            int entry = 0;
            foreach ((string name, JsonElement supplied) in state.Answers.Values)
            {
                if (state.Fields.ContainsKey(name)) continue;
                yield return new() { Effect = RootEffect.ResolveEntry, EntryName = name, Value = supplied, EntryIndex = entry };
                entry++;
            }
        }
    }

    private IEnumerator<RootStep> ActivateObserved(FieldDefinition field, RootResolution resolution)
    {
        state.CancellationToken.ThrowIfCancellationRequested();
        if (state.Work is not null) yield return new() { Effect = RootEffect.Visit };
        if (!BeginActivation(field)) yield break;
        yield return new() { Effect = RootEffect.Dependencies, Field = field };
        foreach (string dependency in resolution.Dependencies)
            if (dependency != field.Name && state.Fields.TryGetValue(dependency, out FieldDefinition? controller))
            {
                using var steps = ActivateObserved(controller, resolution);
                while (steps.MoveNext()) yield return steps.Current;
            }
        bool inScope = state.InScope([field.Name]);
        bool? applies = true;
        if (field.ActiveWhen is { } condition)
        {
            yield return new() { Effect = RootEffect.Applicability, Value = condition };
            applies = resolution.Applies;
        }
        bool active = RecordApplicability(field, inScope, applies);
        int before = state.Diagnostics.Count;
        resolution.Active = active;
        yield return new() { Effect = RootEffect.ResolveField, Field = field };
        RecordField(field, active: active, present: resolution.Present, before);
        FinishActivation(field, before);
    }

    private IEnumerator<DefinitionDiagnostic?> OrdinarySteps()
    {
        var resolution = new DefinitionValidationElementValues.Resolution();
        foreach (FieldDefinition field in state.RootFields)
        {
            using var steps = ActivateOrdinary(field, resolution);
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
    }

    private IEnumerator<DefinitionDiagnostic?> ActivateOrdinary(FieldDefinition field, DefinitionValidationElementValues.Resolution resolution)
    {
        state.CancellationToken.ThrowIfCancellationRequested();
        if (!BeginActivation(field)) yield break;
        foreach (string dependency in SchemaReferences(field.Node, "root"))
            if (dependency != field.Name && state.Fields.TryGetValue(dependency, out FieldDefinition? controller))
            {
                using var steps = ActivateOrdinary(controller, resolution);
                while (steps.MoveNext()) yield return steps.Current;
            }
        bool inScope = state.InScope([field.Name]);
        bool? applies = field.ActiveWhen is { } condition ? predicates.Evaluate(condition, state.Unknown()) : true;
        bool active = RecordApplicability(field, inScope, applies);
        bool supplied = state.Answers.Values.TryGetValue(field.Name, out JsonElement source);
        int before = state.Diagnostics.Count;
        using var fieldSteps = ResolveOrdinaryField(field, resolution, source, supplied: supplied, active: active, before);
        while (fieldSteps.MoveNext()) yield return fieldSteps.Current;
        FinishActivation(field, before);
    }

    private IEnumerator<DefinitionDiagnostic?> ResolveOrdinaryField(FieldDefinition field,
        DefinitionValidationElementValues.Resolution resolution, JsonElement source, bool supplied, bool active, int before)
    {
        if (field.Node.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence) && field.Node.Variants.Count == 0)
        {
            if (state.YieldGate is not null) yield return null;
            DefinitionRootScalar.Resolve(state, field, source, present: supplied, active: active);
        }
        else
        {
            using var steps = _elements.ResolveSteps(resolution, field.Node, supplied ? source : null, supplied, [field.Name],
                field.Id.ToString(), [], active: active, @required: active && field.Required, state.RootSensitivity);
            while (steps.MoveNext()) yield return steps.Current;
            var resolved = resolution.Result;
            predicates.CurrentRootState = null;
            if (active && resolved.Present) state.Effective.Add(field.Name, resolved.Modified ? resolved.Value : resolved.Value.Clone());
            RecordField(field, active: active, present: resolved.Present, before);
        }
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
}
