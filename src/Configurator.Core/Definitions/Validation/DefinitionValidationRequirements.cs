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
        internal HashSet<string> Required { get; } = new(StringComparer.Ordinal);
        internal HashSet<string> Witnesses { get; } = new(StringComparer.Ordinal);
        internal HashSet<string> DiagnosticFields { get; } = new(StringComparer.Ordinal);
        internal HashSet<(string FieldId, DefinitionPath Path)> DiagnosticPaths { get; } = [];
        internal HashSet<string> ChildObligations { get; } = new(StringComparer.Ordinal);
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
                    settlement.Verdict = await DefinitionValidationGuards.EvaluateGuardAsync(step.Expression, state.Effective, settlement.Unknown,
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
        foreach (var step in CloseUncertainty(settlement)) yield return step;
        foreach (var step in RegisterMissing(settlement)) yield return step;
        foreach (var step in RegisterRelationships(settlement)) yield return step;
        settlement.Unknown.UnionWith(settlement.Witnesses);
        settlement.Unknown.UnionWith(state.RootDeferred);
        foreach (var step in CloseUncertainty(settlement)) yield return step;
        foreach (var step in IndexFindings(settlement)) yield return step;
        foreach (var step in UpdateFields(settlement)) yield return step;
        state.Unresolved.UnionWith(settlement.Unknown.Except(state.RootDeferred).Except(state.InvalidControllers)
            .Except(state.Observations is null ? [] : settlement.Witnesses));
        foreach (var step in UpdateNodes(settlement)) yield return step;
    }

    private IEnumerable<Step> RegisterMissing(Settlement settlement)
    {
        foreach (var absent in state.Missing)
        {
            if (state.Work is not null) yield return new(StepKind.Visit);
            if (absent.Path.Length > 0 || !settlement.Unknown.Contains(absent.Root))
            {
                // A missing nested member leaves only that member undecided, never its answered siblings.
                if (absent.Path.Length > 0) state.UnresolvedLocations.Add(DefinitionPath.FromSegments([absent.Root, .. absent.Path]));
                else settlement.Witnesses.Add(absent.Root);
                yield return new(StepKind.Diagnostic, Diagnostic: new(code: DefinitionDiagnosticCodes.ValueRequired, fieldId: absent.Id,
                    new DefinitionCorrectionLocation(state.Answers.InputRevision, absent.Correction)));
            }
        }
    }

    private IEnumerable<Step> RegisterRelationships(Settlement settlement)
    {
        foreach (string name in settlement.Required)
        {
            if (state.Work is not null) yield return new(StepKind.Visit);
            if (state.Observations?.State(DefinitionPath.FromSegments([name])) == DefinitionImportObservationState.Unobserved)
            {
                yield return new(StepKind.Diagnostic, Diagnostic: new(Code: DefinitionDiagnosticCodes.ValueUnobserved, FieldId: state.Fields[name].Id.ToString()));
                continue;
            }
            if (!state.Effective.ContainsKey(name) && !settlement.Unknown.Contains(name) && state.States[name].IsActive)
            {
                state.UncertainLocations.Add(DefinitionPath.FromSegments([name]));
                if (state.Draft && FieldDefinition.EffectiveSensitivity(state.Fields[name].Node) == FieldSensitivity.Secret)
                {
                    state.Deferred.Add(name);
                    state.RootDeferred.Add(name);
                }
                else
                {
                    settlement.Witnesses.Add(name);
                    yield return new(StepKind.Diagnostic, Diagnostic: new(code: DefinitionDiagnosticCodes.ValueRequired,
                        fieldId: state.Fields[name].Id.ToString(), state.EmptyRootLocation));
                }
            }
        }
    }

    private IEnumerable<Step> IndexFindings(Settlement settlement)
    {
        foreach (DefinitionDiagnostic diagnostic in state.Diagnostics)
        {
            if (state.Work is not null) yield return new(StepKind.Visit);
            settlement.DiagnosticFields.Add(diagnostic.FieldId);
            settlement.DiagnosticPaths.Add((diagnostic.FieldId, DefinitionPath.FromSegments(diagnostic.RelativePath)));
        }
        foreach (DefinitionNodeState node in state.Nodes)
        {
            if (state.Work is not null) yield return new(StepKind.Visit);
            if (node.RelativePath.Count > 0 && node.IsObligation) settlement.ChildObligations.Add(node.FieldId);
        }
    }

    private IEnumerable<Step> UpdateFields(Settlement settlement)
    {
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
            UpdateField(settlement, field, previous, applicable);
        }
    }

    private void UpdateField(Settlement settlement, FieldDefinition field, FieldState previous, bool? applicable)
    {
        bool active = applicable == true && state.InScope([field.Name]);
        if (applicable is null && state.InScope([field.Name])) state.Unresolved.Add(field.Name);
        if (!active) state.Effective.Remove(field.Name);
        bool required = active && (field.Required || settlement.Required.Contains(field.Name));
        state.States[field.Name] = new(field, active: active, @required: required, provided: active && previous.IsProvided,
            error: settlement.DiagnosticFields.Contains(field.Id.ToString()));
    }

    private IEnumerable<Step> UpdateNodes(Settlement settlement)
    {
        var fieldsById = new Dictionary<string, FieldDefinition>(state.RootFields.Count, StringComparer.Ordinal);
        foreach (FieldDefinition rootField in state.RootFields)
            fieldsById.Add(rootField.Id.ToString(), rootField);
        for (int index = 0; index < state.Nodes.Count; index++)
        {
            if (state.Work is not null) yield return new(StepKind.Visit);
            DefinitionNodeState node = state.Nodes[index];
            if (node.FieldId.Length == 0) continue;
            FieldState root = state.States[fieldsById[node.FieldId].Name];
            state.Nodes[index] = UpdateNode(settlement, root, node);
        }
    }

    private static DefinitionNodeState UpdateNode(Settlement settlement, FieldState root, DefinitionNodeState node)
    {
        bool active = root.IsActive && node.IsActive;
        bool required = node.RelativePath.Count == 0 ? root.IsRequired : node.IsRequired;
        bool error = settlement.DiagnosticPaths.Contains((node.FieldId, DefinitionPath.FromSegments(node.RelativePath)));
        bool rootObligation = required && node.RelativePath.Count == 0 &&
            (root.Definition.Node.Type != DefinitionNodeType.Mapping ||
             !settlement.ChildObligations.Contains(node.FieldId));
        return new(node.FieldId, node.RelativePath, active: active, @required: required, provided: active && node.IsProvided,
            valid: !error && node.IsReady, obligation: active && (node.IsObligation || rootObligation),
            obligationReady: node.IsObligationReady, missing: node.IsMissing, node.Sensitivity, node.Location);
    }

    private IEnumerable<Step> CloseUncertainty(Settlement settlement)
    {
        for (int scan = 0; scan <= state.Fields.Count; scan++)
        {
            state.CancellationToken.ThrowIfCancellationRequested();
            int count = settlement.Unknown.Count;
            settlement.Required.Clear();
            foreach (var step in EvaluateFields(settlement)) yield return step;
            JsonElement keywords = state.RootSchema.Keywords;
            if (keywords.TryGetProperty("if", out JsonElement guard))
            {
                yield return new(StepKind.Guard, guard);
                bool? holds = settlement.Verdict;
                Require(settlement, keywords.GetProperty("then").GetProperty("required"), holds);
                if (keywords.TryGetProperty("else", out var alternative))
                    Require(settlement, alternative.GetProperty("required"), !holds);
            }
            ApplyDependencies(settlement, keywords);
            if (settlement.Unknown.Count == count) yield break;
        }
        throw new DefinitionException(DefinitionDiagnosticCodes.ValidationLimit);
    }

    private IEnumerable<Step> EvaluateFields(Settlement settlement)
    {
        foreach (FieldDefinition field in state.RootFields)
        {
            if (state.Work is not null) yield return new(StepKind.Visit);
            if (state.InScope([field.Name]) && field.ActiveWhen is { } condition)
            {
                yield return new(StepKind.Predicate, condition);
                if (settlement.Verdict is null) settlement.Unknown.Add(field.Name);
            }
            if (field.RequiredWhen is { } requirement && state.States[field.Name].IsActive)
            {
                yield return new(StepKind.Predicate, requirement);
                RequireName(settlement, field.Name, settlement.Verdict);
            }
        }
    }

    private void ApplyDependencies(Settlement settlement, JsonElement keywords)
    {
        if (!keywords.TryGetProperty("dependentRequired", out JsonElement dependencies)) return;
        foreach (JsonProperty dependency in dependencies.EnumerateObject())
            Require(settlement, dependency.Value, settlement.Unknown.Contains(dependency.Name) ||
                state.InvalidControllers.Contains(dependency.Name) ||
                state.Observations?.State(DefinitionPath.FromSegments([dependency.Name])) == DefinitionImportObservationState.Unobserved
                    ? null : state.Effective.ContainsKey(dependency.Name));
    }

    private void Require(Settlement settlement, JsonElement targets, bool? holds)
    {
        if (holds == false) return;
        foreach (JsonElement target in targets.EnumerateArray()) RequireName(settlement, target.GetString()!, holds);
    }

    private void RequireName(Settlement settlement, string name, bool? holds)
    {
        if (holds == false || !state.InScope([name])) return;
        if (holds == true) settlement.Required.Add(name);
        else if (!state.Effective.ContainsKey(name) && state.States[name].IsActive) settlement.Unknown.Add(name);
    }
}
