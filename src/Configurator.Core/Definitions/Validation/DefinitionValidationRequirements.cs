namespace Configurator.Core.Definitions;

using System.Text.Json;

using static Configurator.Core.Definitions.DefinitionValidator;

internal sealed class DefinitionValidationRequirements(DefinitionValidationState state, DefinitionValidationPredicates predicates)
{
    private enum StepKind { Visit, Predicate, Guard, Diagnostic }
    private readonly record struct Step(StepKind Kind, JsonElement Expression = default, DefinitionDiagnostic? Diagnostic = null);

    private sealed class Settlement(HashSet<string> unknown)
    {
        internal HashSet<string> Unknown { get; } = unknown;
        internal bool? Verdict { get; set; }
    }

    internal void Settle()
    {
        var settlement = new Settlement(state.CreateUnknownSet());
        using var steps = Steps(settlement);
        while (steps.MoveNext())
        {
            Step step = steps.Current;
            switch (step.Kind)
            {
                case StepKind.Visit:
                    state.Work!.Visit();
                    break;
                case StepKind.Predicate:
                    settlement.Verdict = predicates.Evaluate(step.Expression, settlement.Unknown);
                    break;
                case StepKind.Guard:
                    settlement.Verdict = EvaluateGuard(step.Expression, state.Effective, settlement.Unknown,
                        DefinitionPath.Parse(""), state.InvalidLocations, state.Observations, state.Work);
                    break;
                case StepKind.Diagnostic:
                    state.Emit(step.Diagnostic!);
                    break;
                default:
                    throw new InvalidOperationException("unexpected-synchronous-requirement-step");
            }
        }
    }

    internal async ValueTask SettleAsync()
    {
        var settlement = new Settlement(state.CreateUnknownSet());
        using var steps = Steps(settlement);
        while (steps.MoveNext())
        {
            Step step = steps.Current;
            switch (step.Kind)
            {
                case StepKind.Visit:
                    await state.Work!.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case StepKind.Predicate:
                    settlement.Verdict = await predicates.EvaluateAsync(step.Expression, settlement.Unknown)
                        .ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case StepKind.Guard:
                    settlement.Verdict = await EvaluateGuardAsync(step.Expression, state.Effective, settlement.Unknown,
                        state.Observations, state.Work, DefinitionPath.Parse(""), state.InvalidLocations)
                        .ConfigureAwait(continueOnCapturedContext: false);
                    break;
                case StepKind.Diagnostic:
                    await state.EmitAsync(step.Diagnostic!).ConfigureAwait(continueOnCapturedContext: false);
                    break;
            }
        }
    }

    // The driver settles each yielded effect before the traversal advances.
    private IEnumerator<Step> Steps(Settlement settlement)
    {
        HashSet<string> unknown = settlement.Unknown;
        var relationshipRequired = new HashSet<string>(StringComparer.Ordinal);
        var witnesses = new HashSet<string>(StringComparer.Ordinal);
        using (var closure = CloseUncertainty())
            while (closure.MoveNext()) yield return closure.Current;
        foreach (var absent in state.Missing)
        {
            if (state.Work is not null) yield return new(StepKind.Visit);
            if (absent.Path.Length > 0 || !unknown.Contains(absent.Root))
            {
                // A missing nested member leaves only that member undecided, never its answered siblings.
                if (absent.Path.Length > 0) state.UnresolvedLocations.Add(DefinitionPath.FromSegments([absent.Root, .. absent.Path]));
                else witnesses.Add(absent.Root);
                yield return new(StepKind.Diagnostic, Diagnostic: new(code: DefinitionDiagnosticCodes.ValueRequired, fieldId: absent.Id,
                    new DefinitionCorrectionLocation(state.Answers.InputRevision, absent.Correction)));
            }
        }
        foreach (string name in relationshipRequired)
        {
            if (state.Work is not null) yield return new(StepKind.Visit);
            if (state.Observations?.State(DefinitionPath.FromSegments([name])) == DefinitionImportObservationState.Unobserved)
            {
                yield return new(StepKind.Diagnostic, Diagnostic: new(Code: DefinitionDiagnosticCodes.ValueUnobserved, FieldId: state.Fields[name].Id));
                continue;
            }
            if (!state.Effective.ContainsKey(name) && !unknown.Contains(name) && state.States[name].IsActive)
            {
                state.UncertainLocations.Add(DefinitionPath.FromSegments([name]));
                if (state.Draft && FieldDefinition.EffectiveSensitivity(state.Fields[name].Node) == FieldSensitivity.Secret)
                {
                    state.Deferred.Add(name);
                    state.RootDeferred.Add(name);
                }
                else
                {
                    witnesses.Add(name);
                    yield return new(StepKind.Diagnostic, Diagnostic: new(code: DefinitionDiagnosticCodes.ValueRequired,
                        fieldId: state.Fields[name].Id, state.EmptyRootLocation));
                }
            }
        }
        unknown.UnionWith(witnesses);
        unknown.UnionWith(state.RootDeferred);
        using (var closure = CloseUncertainty())
            while (closure.MoveNext()) yield return closure.Current;
        var diagnosticFields = new HashSet<string>(state.Diagnostics.Count, StringComparer.Ordinal);
        var diagnosticPaths = new HashSet<(string FieldId, DefinitionPath Path)>(state.Diagnostics.Count);
        foreach (DefinitionDiagnostic diagnostic in state.Diagnostics)
        {
            if (state.Work is not null) yield return new(StepKind.Visit);
            diagnosticFields.Add(diagnostic.FieldId);
            diagnosticPaths.Add((diagnostic.FieldId, DefinitionPath.FromSegments(diagnostic.RelativePath)));
        }
        var childObligations = new HashSet<string>(StringComparer.Ordinal);
        foreach (DefinitionNodeState node in state.Nodes)
        {
            if (state.Work is not null) yield return new(StepKind.Visit);
            if (node.RelativePath.Count > 0 && node.IsObligation) childObligations.Add(node.FieldId);
        }
        var fieldsById = new Dictionary<string, FieldDefinition>(state.RootFields.Count, StringComparer.Ordinal);
        foreach (FieldDefinition rootField in state.RootFields)
            fieldsById.Add(rootField.Id, rootField);
        foreach (FieldDefinition field in state.RootFields)
        {
            FieldState previous = state.States[field.Name];
            if (state.Work is not null) yield return new(StepKind.Visit);
            bool? applicable = true;
            if (field.ActiveWhen is { } condition)
            {
                yield return new(StepKind.Predicate, condition);
                applicable = settlement.Verdict;
            }
            bool active = applicable == true && state.InScope([field.Name]);
            if (applicable is null && state.InScope([field.Name])) state.Unresolved.Add(field.Name);
            if (!active) state.Effective.Remove(field.Name);
            bool required = active && (field.Required || relationshipRequired.Contains(field.Name));
            state.States[field.Name] = new(field, active: active, @required: required, provided: active && previous.IsProvided,
                error: diagnosticFields.Contains(field.Id));
        }
        state.Unresolved.UnionWith(unknown.Except(state.RootDeferred).Except(state.InvalidControllers)
            .Except(state.Observations is null ? [] : witnesses));
        for (int index = 0; index < state.Nodes.Count; index++)
        {
            if (state.Work is not null) yield return new(StepKind.Visit);
            DefinitionNodeState node = state.Nodes[index];
            if (node.FieldId.Length == 0) continue;
            FieldState root = state.States[fieldsById[node.FieldId].Name];
            bool active = root.IsActive && node.IsActive;
            bool required = node.RelativePath.Count == 0 ? root.IsRequired : node.IsRequired;
            bool error = diagnosticPaths.Contains((node.FieldId, DefinitionPath.FromSegments(node.RelativePath)));
            bool rootObligation = required && node.RelativePath.Count == 0 &&
                (root.Definition.Node.Type != DefinitionNodeType.Mapping ||
                 !childObligations.Contains(node.FieldId));
            state.Nodes[index] = new(node.FieldId, node.RelativePath, active: active, @required: required, provided: active && node.IsProvided,
                valid: !error && node.IsReady, obligation: active && (node.IsObligation || rootObligation),
                obligationReady: node.IsObligationReady, missing: node.IsMissing, node.Sensitivity, node.Location);
        }

        IEnumerator<Step> CloseUncertainty()
        {
            for (int scan = 0; scan <= state.Fields.Count; scan++)
            {
                state.CancellationToken.ThrowIfCancellationRequested();
                int count = unknown.Count;
                relationshipRequired.Clear();
                foreach (FieldDefinition field in state.RootFields)
                {
                    if (state.Work is not null) yield return new(StepKind.Visit);
                    if (state.InScope([field.Name]) && field.ActiveWhen is { } condition)
                    {
                        yield return new(StepKind.Predicate, condition);
                        if (settlement.Verdict is null) unknown.Add(field.Name);
                    }
                    if (field.RequiredWhen is { } requirement && state.States[field.Name].IsActive)
                    {
                        yield return new(StepKind.Predicate, requirement);
                        RequireName(field.Name, settlement.Verdict);
                    }
                }
                JsonElement keywords = state.RootSchema.Keywords;
                if (keywords.TryGetProperty("if", out JsonElement guard))
                {
                    yield return new(StepKind.Guard, guard);
                    bool? holds = settlement.Verdict;
                    Require(keywords.GetProperty("then").GetProperty("required"), holds);
                    if (keywords.TryGetProperty("else", out var alternative))
                        Require(alternative.GetProperty("required"), !holds);
                }
                if (keywords.TryGetProperty("dependentRequired", out JsonElement dependencies))
                    foreach (JsonProperty dependency in dependencies.EnumerateObject())
                        Require(dependency.Value, unknown.Contains(dependency.Name) ||
                            state.InvalidControllers.Contains(dependency.Name) ||
                            state.Observations?.State(DefinitionPath.FromSegments([dependency.Name])) == DefinitionImportObservationState.Unobserved
                                ? null : state.Effective.ContainsKey(dependency.Name));
                if (unknown.Count == count) yield break;
            }
            throw new DefinitionException(DefinitionDiagnosticCodes.ValidationLimit);
        }

        void Require(JsonElement targets, bool? holds)
        {
            if (holds == false) return;
            foreach (JsonElement target in targets.EnumerateArray()) RequireName(target.GetString()!, holds);
        }

        void RequireName(string name, bool? holds)
        {
            if (holds == false || !state.InScope([name])) return;
            if (holds == true) relationshipRequired.Add(name);
            else if (!state.Effective.ContainsKey(name) && state.States[name].IsActive) unknown.Add(name);
        }
    }
}
