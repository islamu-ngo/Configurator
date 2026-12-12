namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using static Configurator.Core.Definitions.DefinitionValidationObservedValues;

internal sealed class DefinitionValidationObservedMapping(DefinitionValidationState state,
    DefinitionValidationPredicates predicates, DefinitionValidationObservedValues values, Resolution resolution,
    DefinitionValidationObservedMapping.Context context)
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

    private readonly HashSet<string> _resolved = new(context.Schema.Properties.Count, StringComparer.Ordinal);
    private readonly HashSet<string> _unknown = ReferenceEquals(objA: context.Row, objB: context.Value as JsonObject)
        && context.RowUnknown is not null ? context.RowUnknown : new(StringComparer.Ordinal);
    private bool _childrenValid = true;
    private JsonObject? Mapping => context.Value as JsonObject;

    internal IEnumerator<Step> ResolveSteps()
    {
        TrackCurrentRoot();
        if (HasUndeclaredMembers())
        {
            yield return Step.Emit(new(code: DefinitionDiagnosticCodes.ValueInvalid, fieldId: context.FieldId,
                new DefinitionCorrectionLocation(state.Answers.InputRevision, context.Correction)));
            _childrenValid = false;
        }
        MarkUnobserved();
        foreach (string name in context.Schema.Properties.Keys)
            foreach (Step step in ResolveProperty(name)) yield return step;
        if (context.ContainerPresent)
        {
            foreach (Step step in SettleRequirements()) yield return step;
            if (context.Schema.AdditionalProperties is { } mapSchema)
                foreach (Step step in ResolveEntries(mapSchema)) yield return step;
        }
        foreach (Step step in Complete()) yield return step;
    }

    private void TrackCurrentRoot()
    {
        if (context.Row is null && context.Location.Length == 1 && context.ContainerPresent)
            predicates.CurrentRoot = (context.Location[0], Mapping!);
    }

    private bool HasUndeclaredMembers() => context.ContainerPresent && context.Schema.AdditionalProperties is null
        && Mapping!.Any(member => !context.Schema.Properties.ContainsKey(member.Key));

    private void MarkUnobserved()
    {
        if (state.Observations is null) return;
        foreach (string name in context.Schema.Properties.Keys)
            if (state.Observations.State(DefinitionPath.FromSegments(context.Location.Append(name))) == DefinitionImportObservationState.Unobserved)
                _unknown.Add(name);
    }

    private IEnumerable<Step> ResolveProperty(string name)
    {
        if (!_resolved.Add(name)) yield break;
        DefinitionNode child = context.Schema.Properties[name];
        JsonElement? condition = child.Keywords.TryGetProperty("x-configurator", out var extension)
            && extension.TryGetProperty("applicableWhen", out var predicate) ? predicate : null;
        resolution.MappingContext = context;
        resolution.Member = name;
        yield return new() { Kind = Effect.MappingDependencies, Schema = child };
        foreach (string dependency in resolution.Dependencies)
            foreach (Step step in ResolveProperty(dependency)) yield return step;
        bool? applicable = true;
        if (condition is { } test)
        {
            yield return Predicate(test);
            applicable = resolution.Verdict;
            if (UnknownCondition(name, applicable) is { } failure) yield return failure;
        }
        foreach (Step step in ResolveMember(name, child, extension, applicable)) yield return step;
    }

    private IEnumerable<Step> ResolveMember(string name, DefinitionNode child, JsonElement extension, bool? applicable)
    {
        bool? conditionallyRequired = false;
        if (context.ContainerPresent && applicable == true && extension.ValueKind == JsonValueKind.Object
            && extension.TryGetProperty("requiredWhen", out JsonElement requirement))
        {
            yield return Predicate(requirement);
            conditionallyRequired = resolution.Verdict;
            if (UnknownCondition(name, conditionallyRequired) is { } failure) yield return failure;
        }
        bool childRequired = context.ContainerPresent && (context.Schema.RequiredSet.Contains(name) || conditionallyRequired == true);
        foreach (Step step in ResolveChild(name, child, applicable, childRequired)) yield return step;
    }

    private Step? UnknownCondition(string name, bool? verdict)
    {
        if (verdict is not null || !context.Active || !state.InScope(context.Location.Append(name))) return null;
        DefinitionPath childPath = DefinitionPath.FromSegments(context.Location.Append(name));
        state.UncertainLocations.Add(childPath);
        _unknown.Add(name);
        if (state.Observations is null)
        {
            state.UnresolvedLocations.Add(childPath);
            return null;
        }
        return Step.Emit(new(code: DefinitionDiagnosticCodes.ConditionUnobserved, fieldId: context.FieldId,
            new DefinitionCorrectionLocation(state.Answers.InputRevision, [.. context.Correction, DefinitionLocationSegment.Property(name)])));
    }

    private Step Predicate(JsonElement expression)
    {
        resolution.MappingContext = context;
        resolution.Unknown = state.Unknown();
        return new() { Kind = Effect.MappingPredicate, Element = expression };
    }

    private IEnumerable<Step> ResolveChild(string name, DefinitionNode schema, bool? applicable, bool required)
    {
        bool present = context.ContainerPresent && Mapping!.ContainsKey(name);
        using (var steps = values.ResolveSteps(resolution, schema, present ? Mapping![name] : null, present,
            [.. context.Location, name], context.FieldId, [.. context.SafePath, name],
            active: context.ContainerPresent && applicable == true, @required: required, context.Sensitivity,
            context.Row, context.RowUnknown, [.. context.Correction, DefinitionLocationSegment.Property(name)], context.RowLocation))
            while (steps.MoveNext()) yield return steps.Current;
        var child = resolution.Result;
        _childrenValid &= child.Valid;
        if (applicable == true && state.InScope(context.Location.Append(name)) && IsUncertain(schema, required))
            _unknown.Add(name);
        ApplyChild(name);
    }

    private void ApplyChild(string name)
    {
        if (!context.ContainerPresent) return;
        var child = resolution.Result;
        if (!child.Present) Mapping!.Remove(name);
        else if (!ReferenceEquals(objA: Mapping![name], objB: child.Value)) Mapping[name] = child.Value;
    }

    private bool IsUncertain(DefinitionNode schema, bool required) => !resolution.Result.Valid ||
        !resolution.Result.Present && (required || state.Draft &&
            FieldDefinition.EffectiveSensitivity(schema, context.Sensitivity) == FieldSensitivity.Secret);

    private IEnumerable<Step> SettleRequirements()
    {
        var requirements = new DefinitionMappingRequirements(state, context.Schema, context.Location, context.FieldId,
            context.SafePath, context.Correction, context.Sensitivity, context.Start, _unknown, Mapping!.ContainsKey);
        JsonElement keywords = context.Schema.Keywords;
        if (keywords.TryGetProperty("if", out var guard) && predicates.GuardRelevant(keywords, context.Location))
        {
            resolution.MappingContext = context;
            resolution.Unknown = _unknown;
            yield return new() { Kind = Effect.MappingGuard, Node = Mapping, Element = guard };
            if (requirements.ApplyGuard(resolution.Verdict) is { } diagnostic) yield return Step.Emit(diagnostic);
        }
        foreach (DefinitionDiagnostic? step in requirements.Settle())
            yield return step is null ? new() { Kind = Effect.Visit } : Step.Emit(step);
    }

    private IEnumerable<Step> ResolveEntries(DefinitionNode mapSchema)
    {
        int entry = 0;
        foreach ((string name, JsonNode? childValue) in Mapping!.ToArray())
        {
            if (context.Schema.Properties.ContainsKey(name)) continue;
            state.Budget.Scalar(name);
            using var steps = values.ResolveSteps(resolution, mapSchema, childValue, present: true,
                [.. context.Location, name], context.FieldId, [.. context.SafePath, "@entry", entry.ToString(CultureInfo.InvariantCulture)],
                active: true, @required: true, context.Sensitivity, context.Row, context.RowUnknown,
                [.. context.Correction, DefinitionLocationSegment.MapEntry(entry)], context.RowLocation);
            while (steps.MoveNext()) yield return steps.Current;
            var child = resolution.Result;
            _childrenValid &= child.Valid;
            if (!ReferenceEquals(objA: Mapping![name], objB: child.Value)) Mapping[name] = child.Value;
            entry++;
        }
    }

    private IEnumerable<Step> Complete()
    {
        JsonElement resolvedElement = default;
        bool valid = context.Valid;
        if (context.Active && context.Present)
        {
            yield return new() { Kind = Effect.Materialize, Node = context.Value };
            resolvedElement = resolution.Element;
            valid = false;
            if (_childrenValid)
            {
                yield return new() { Kind = Effect.CheckValue, Schema = context.Schema, Element = resolvedElement, Complete = context.Complete };
                valid = resolution.Valid;
            }
        }
        resolution.Element = resolvedElement;
        resolution.Valid = valid;
    }
}
