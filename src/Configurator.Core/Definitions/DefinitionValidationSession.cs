namespace Configurator.Core.Definitions;

using System.Text.Json;
using Configurator.Core.Artifacts;
using Configurator.Core.Composition;

using static Configurator.Core.Definitions.DefinitionLocalValueRules;
using static Configurator.Core.Definitions.DefinitionValidator;

/// <summary>
/// Borrows values for one private evaluation. Restricted callers own their lifetime; this bridge never
/// publishes an ordinary answer snapshot or validation result containing retained profile values.
/// </summary>
internal sealed record DefinitionEvaluationInput(long InputRevision,
    IReadOnlyDictionary<string, JsonElement> Values, IReadOnlySet<DefinitionPath> Omitted)
{
    internal DefinitionEvaluationInput(AnswerSnapshot answers) : this(
        answers.InputRevision, answers.Values, answers.Omitted)
    { }
}

internal static class DefinitionValidationSession
{
    internal static DefinitionValidationResult Run(PreparationDefinition definition, AnswerSnapshot answers, bool draft,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(answers);
        return Run(definition, new DefinitionEvaluationInput(answers), draft, cancellationToken);
    }

    internal static DefinitionValidationResult Run(PreparationDefinition definition, DefinitionEvaluationInput answers,
        bool draft, CancellationToken cancellationToken, DefinitionConfigurationContext? scopeObservation = null,
        CompositionBudget? sharedBudget = null, DefinitionImportEvidence? observations = null,
        DefinitionImportWork? work = null, Action<DefinitionDiagnostic>? diagnosticObserved = null)
    {
        var (state, refusal) = Start(definition, answers, draft, cancellationToken, observations, work,
            scopeObservation: scopeObservation, sharedBudget: sharedBudget, synchronousObserver: diagnosticObserved);
        if (state is null) return NotifyRefusal(refusal!);
        var constraints = new DefinitionValidationConstraints(state);
        var predicates = new DefinitionValidationPredicates(state);
        var values = new DefinitionValidationRootValues(state, constraints, predicates);
        var requirements = new DefinitionValidationRequirements(state, predicates);
        try
        {
            using (var checks = CheckInputs(state, scopeObservation))
                while (checks.MoveNext()) state.Emit(checks.Current);
            values.ResolveRoots();
            requirements.Settle();
            TrackRootConstraints(state, constraints);
            constraints.Check();
            using (var checks = CheckResult(state, scopeObservation))
                while (checks.MoveNext()) state.Emit(checks.Current);
            return Complete(state, scopeObservation);
        }
        catch (CompositionException)
        {
            return NotifyRefusal(LimitDiagnostic());
        }
        catch (DefinitionException exception) when (exception.Code == "path-limit")
        {
            return NotifyRefusal(LimitDiagnostic());
        }

        DefinitionValidationResult NotifyRefusal(DefinitionDiagnostic diagnostic)
        {
            diagnosticObserved?.Invoke(diagnostic);
            return Refuse(diagnostic);
        }
    }

    internal static async ValueTask<DefinitionValidationResult> RunAsync(PreparationDefinition definition, AnswerSnapshot answers,
        bool draft, DefinitionImportEvidence? observations, DefinitionImportWork? work,
        Func<DefinitionDiagnostic, ValueTask>? diagnosticObserved, CooperativeYieldGate? yieldGate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(answers);
        var (state, refusal) = Start(definition, new DefinitionEvaluationInput(answers), draft, cancellationToken,
            observations, work, diagnosticObserved, yieldGate: yieldGate);
        if (state is null)
        {
            if (diagnosticObserved is not null)
                await diagnosticObserved(refusal!).ConfigureAwait(continueOnCapturedContext: false);
            return Refuse(refusal!);
        }
        var constraints = new DefinitionValidationConstraints(state);
        var predicates = new DefinitionValidationPredicates(state);
        var values = new DefinitionValidationRootValues(state, constraints, predicates);
        var requirements = new DefinitionValidationRequirements(state, predicates);
        try
        {
            using (var checks = CheckInputs(state, null))
                while (checks.MoveNext())
                    await state.EmitAsync(checks.Current).ConfigureAwait(continueOnCapturedContext: false);
            await values.ResolveRootsAsync().ConfigureAwait(continueOnCapturedContext: false);
            await requirements.SettleAsync().ConfigureAwait(continueOnCapturedContext: false);
            TrackRootConstraints(state, constraints);
            await constraints.CheckAsync().ConfigureAwait(continueOnCapturedContext: false);
            using (var checks = CheckResult(state, null))
                while (checks.MoveNext())
                    await state.EmitAsync(checks.Current).ConfigureAwait(continueOnCapturedContext: false);
            return Complete(state, null);
        }
        catch (CompositionException)
        {
            if (diagnosticObserved is not null)
                await diagnosticObserved(LimitDiagnostic()).ConfigureAwait(continueOnCapturedContext: false);
            return Refuse(LimitDiagnostic());
        }
        catch (DefinitionException exception) when (exception.Code == "path-limit")
        {
            if (diagnosticObserved is not null)
                await diagnosticObserved(LimitDiagnostic()).ConfigureAwait(continueOnCapturedContext: false);
            return Refuse(LimitDiagnostic());
        }
    }

    private static (DefinitionValidationState? State, DefinitionDiagnostic? Refusal) Start(
        PreparationDefinition definition, DefinitionEvaluationInput answers, bool draft, CancellationToken cancellationToken,
        DefinitionImportEvidence? observations = null, DefinitionImportWork? work = null,
        Func<DefinitionDiagnostic, ValueTask>? diagnosticObserved = null, DefinitionConfigurationContext? scopeObservation = null,
        CompositionBudget? sharedBudget = null, CooperativeYieldGate? yieldGate = null,
        Action<DefinitionDiagnostic>? synchronousObserver = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(answers);
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        if (scopeObservation is null)
            DefinitionArtifactComposer.ObservePreparation("ValidationStarted");
#endif
        DefinitionNode rootSchema = definition.Configuration;
        if (rootSchema.Discriminator is { } discriminator)
        {
            if (!answers.Values.TryGetValue(discriminator, out JsonElement selection) ||
                DiscriminatedBranch(rootSchema, selection) is not { } branch)
                return (null, new(Code: observations?.State(DefinitionPath.FromSegments([discriminator])) ==
                    DefinitionImportObservationState.Unobserved ? DefinitionDiagnosticCodes.ValueUnobserved : DefinitionDiagnosticCodes.ValueVariant, FieldId: ""));
            rootSchema = branch;
        }
        var rootSensitivity = (FieldSensitivity)Math.Max(
            val1: (int)FieldDefinition.SensitivityOf(definition.Configuration), val2: (int)FieldDefinition.SensitivityOf(rootSchema));
        IReadOnlyList<FieldDefinition> rootFields = ReferenceEquals(objA: rootSchema, objB: definition.Configuration) ? definition.Fields
            : Array.AsReadOnly(rootSchema.Properties.Select(property => new FieldDefinition(property.Key, property.Value,
                rootSchema.RequiredSet.Contains(property.Key), rootSensitivity)).ToArray());
        return (new(definition, answers, rootSchema, rootFields, rootSensitivity, draft, observations, work,
            diagnosticObserved, sharedBudget ?? new(CompositionLimits.Default), yieldGate, cancellationToken)
            { SynchronousObserver = synchronousObserver }, null);
    }

    private static IEnumerator<DefinitionDiagnostic> CheckInputs(DefinitionValidationState state, DefinitionConfigurationContext? scopeObservation)
    {
        state.ConfigurationContext = scopeObservation ?? DefinitionScopeResolver.Resolve(state.Definition, state.Answers, state.Budget, state.CancellationToken);
        if (state.ConfigurationContext is { IsReady: false })
            yield return new(Code: DefinitionDiagnosticCodes.DeploymentContext, FieldId: "");
        if (state.ConfigurationContext is { HasUnresolvedDependencies: true })
            yield return new(Code: DefinitionDiagnosticCodes.ScopeDependencyUnresolved, FieldId: "");
        if (state.RootSchema.AdditionalProperties is null && state.Answers.Values.Keys.Any(name => !state.Fields.ContainsKey(name)))
            yield return new(Code: DefinitionDiagnosticCodes.FieldUnknown, FieldId: "");
        if (state.ConfigurationContext is not null && scopeObservation is null)
            foreach (DefinitionDiagnostic diagnostic in CheckSuppliedFields(state)) yield return diagnostic;
        using var omissions = CheckOmissions(state);
        while (omissions.MoveNext()) yield return omissions.Current;
    }

    private static IEnumerable<DefinitionDiagnostic> CheckSuppliedFields(DefinitionValidationState state)
    {
        foreach ((string name, JsonElement value) in state.Answers.Values)
        {
            if (!state.Fields.TryGetValue(name, out FieldDefinition? field)) continue;
            using var checks = CheckStructure(state, field.Node, value, field.Id.ToString(), 1);
            while (checks.MoveNext()) yield return checks.Current;
        }
    }

    private static void TrackRootConstraints(DefinitionValidationState state, DefinitionValidationConstraints constraints)
    {
        constraints.Track(state.Definition.Configuration, "", [], []);
        if (!ReferenceEquals(objA: state.RootSchema, objB: state.Definition.Configuration))
            constraints.Track(state.RootSchema, "", [], []);
    }

    private static IEnumerator<DefinitionDiagnostic> CheckResult(DefinitionValidationState state, DefinitionConfigurationContext? scopeObservation)
    {
        bool rootComplete = state.Observations is null || state.Observations.Complete(DefinitionPath.Parse(""));
        if (!rootComplete && (state.RootSchema.Keywords.TryGetProperty("minProperties", out _) ||
            state.RootSchema.Keywords.TryGetProperty("maxProperties", out _)))
            yield return new(Code: DefinitionDiagnosticCodes.ValuePartiallyObserved, FieldId: "");
        if (scopeObservation is null && !PropertyCountValid(state.RootSchema, state.Effective.Count, rootComplete))
            yield return new(Code: DefinitionDiagnosticCodes.ValueInvalid, FieldId: "");
    }

    private static DefinitionValidationResult Complete(DefinitionValidationState state, DefinitionConfigurationContext? scopeObservation)
    {
        if (scopeObservation is null)
            DefinitionArtifactComposer.ObservePreparation("ValidationCompleted", state.Draft);
        return new(state.RootFields.Select(field => state.States[field.Name]), state.Diagnostics, state.Effective, deferred: state.Deferred,
            unresolved: state.Unresolved, state.Nodes, state.DeferredLocations, state.ConfigurationContext,
            uncertainLocations: state.UncertainLocations.Concat(state.InvalidLocations).Concat(state.DeferredLocations).ToHashSet(),
            unresolvedLocations: state.UnresolvedLocations);
    }

    private static DefinitionDiagnostic LimitDiagnostic() => new(Code: DefinitionDiagnosticCodes.ValidationLimit, FieldId: "");

    private static DefinitionValidationResult Refuse(DefinitionDiagnostic diagnostic) => new([], [diagnostic], new(StringComparer.Ordinal));

    private static IEnumerator<DefinitionDiagnostic> CheckOmissions(DefinitionValidationState state)
    {
        foreach (DefinitionPath omission in state.Answers.Omitted)
        {
            DefinitionNode current = state.RootSchema;
            for (int index = 0; index < omission.Segments.Count; index++)
            {
                if (current.Type == DefinitionNodeType.Mapping &&
                    current.Properties.TryGetValue(omission.Segments[index], out DefinitionNode? child))
                    current = child;
                else if (current.Type == DefinitionNodeType.Sequence && omission.TryGetArrayIndex(index, out int row) &&
                    row < CompositionLimits.DefaultSequenceEntries) current = current.Items!;
                else if (current.Type == DefinitionNodeType.Mapping && current.AdditionalProperties is { } map)
                    current = map;
                else
                {
                    yield return new(Code: DefinitionDiagnosticCodes.AnswerOmission, FieldId: "");
                    break;
                }
            }
        }
    }

    // Yield each refusal before charging or visiting the next node so observation stays ordered.
    private static IEnumerator<DefinitionDiagnostic> CheckStructure(DefinitionValidationState state,
        DefinitionNode schema, JsonElement value, string fieldId, int depth)
    {
        state.CancellationToken.ThrowIfCancellationRequested();
        state.Budget.Node(depth);
        if (schema.Variants.Count > 0)
        {
            DefinitionNode? branch = SelectVariant(schema, value);
            if (branch is null)
                yield return new(Code: DefinitionDiagnosticCodes.ValueVariant, FieldId: fieldId);
            else
            {
                using var checks = CheckStructure(state, branch, value, fieldId, depth);
                while (checks.MoveNext()) yield return checks.Current;
            }
            yield break;
        }
        if (schema.Type == DefinitionNodeType.Mapping && value.ValueKind == JsonValueKind.Object)
            foreach (DefinitionDiagnostic diagnostic in CheckProperties(state, schema, value, fieldId, depth))
                yield return diagnostic;
        if (schema.Type == DefinitionNodeType.Sequence && value.ValueKind == JsonValueKind.Array)
            foreach (DefinitionDiagnostic diagnostic in CheckItems(state, schema.Items!, value, fieldId, depth))
                yield return diagnostic;
    }

    private static IEnumerable<DefinitionDiagnostic> CheckItems(DefinitionValidationState state,
        DefinitionNode itemSchema, JsonElement value, string fieldId, int depth)
    {
        foreach (JsonElement item in value.EnumerateArray())
        {
            using var checks = CheckStructure(state, itemSchema, item, fieldId, depth + 1);
            while (checks.MoveNext()) yield return checks.Current;
        }
    }

    private static IEnumerable<DefinitionDiagnostic> CheckProperties(DefinitionValidationState state,
        DefinitionNode schema, JsonElement value, string fieldId, int depth)
    {
        foreach (JsonProperty property in value.EnumerateObject())
        {
            DefinitionNode? child = schema.Properties.GetValueOrDefault(property.Name) ?? schema.AdditionalProperties;
            if (child is null)
            {
                yield return new(Code: DefinitionDiagnosticCodes.FieldUnknown, FieldId: fieldId);
                continue;
            }
            using var checks = CheckStructure(state, child, property.Value, fieldId, depth + 1);
            while (checks.MoveNext()) yield return checks.Current;
        }
    }
}
