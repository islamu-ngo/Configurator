namespace Configurator.Core.Definitions;

using System.Text.Json;
using Configurator.Core.Artifacts;
using Configurator.Core.Composition;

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
    internal static ValueTask<DefinitionValidationResult> RunAsync(PreparationDefinition definition, AnswerSnapshot answers,
        bool draft, CancellationToken cancellationToken, DefinitionImportEvidence? observations = null,
        DefinitionImportWork? work = null, Func<DefinitionDiagnostic, ValueTask>? diagnosticObserved = null,
        DefinitionConfigurationContext? scopeObservation = null, CompositionBudget? sharedBudget = null,
        CooperativeYieldGate? yieldGate = null)
    {
        ArgumentNullException.ThrowIfNull(answers);
        return RunAsync(definition, new DefinitionEvaluationInput(answers), draft, cancellationToken,
            observations, work, diagnosticObserved, scopeObservation, sharedBudget, yieldGate);
    }

    internal static async ValueTask<DefinitionValidationResult> RunAsync(PreparationDefinition definition, DefinitionEvaluationInput answers,
        bool draft, CancellationToken cancellationToken, DefinitionImportEvidence? observations = null,
        DefinitionImportWork? work = null, Func<DefinitionDiagnostic, ValueTask>? diagnosticObserved = null,
        DefinitionConfigurationContext? scopeObservation = null, CompositionBudget? sharedBudget = null,
        CooperativeYieldGate? yieldGate = null)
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
            {
                var diagnostic = new DefinitionDiagnostic(Code: observations?.State(DefinitionPath.FromSegments([discriminator])) ==
                    DefinitionImportObservationState.Unobserved ? DefinitionDiagnosticCodes.ValueUnobserved : DefinitionDiagnosticCodes.ValueVariant, FieldId: "");
                if (diagnosticObserved is not null) await diagnosticObserved(diagnostic);
                return new([], [diagnostic], new(StringComparer.Ordinal));
            }
            rootSchema = branch;
        }
        var rootSensitivity = (FieldSensitivity)Math.Max(
            val1: (int)FieldDefinition.SensitivityOf(definition.Configuration), val2: (int)FieldDefinition.SensitivityOf(rootSchema));
        IReadOnlyList<FieldDefinition> rootFields = ReferenceEquals(objA: rootSchema, objB: definition.Configuration) ? definition.Fields
            : Array.AsReadOnly(rootSchema.Properties.Select(property => new FieldDefinition(property.Key, property.Value,
                rootSchema.RequiredSet.Contains(property.Key), rootSensitivity)).ToArray());
        var state = new DefinitionValidationState(definition, answers, rootSchema, rootFields, rootSensitivity, draft,
            observations, work, diagnosticObserved, sharedBudget ?? new(CompositionLimits.Default), yieldGate, cancellationToken);
        var constraints = new DefinitionValidationConstraints(state);
        var predicates = new DefinitionValidationPredicates(state);
        var values = new DefinitionValidationRootValues(state, constraints, predicates);
        var requirements = new DefinitionValidationRequirements(state, predicates);
        try
        {
            state.ConfigurationContext = scopeObservation ?? DefinitionScopeResolver.Resolve(state.Definition, state.Answers, state.Budget, state.CancellationToken);
            if (state.ConfigurationContext is { IsReady: false }) await state.EmitAsync(new(Code: DefinitionDiagnosticCodes.DeploymentContext, FieldId: ""));
            if (state.ConfigurationContext is { HasUnresolvedDependencies: true }) await state.EmitAsync(new(Code: DefinitionDiagnosticCodes.ScopeDependencyUnresolved, FieldId: ""));
            if (state.RootSchema.AdditionalProperties is null && state.Answers.Values.Keys.Any(name => !state.Fields.ContainsKey(name)))
                await state.EmitAsync(new(Code: DefinitionDiagnosticCodes.FieldUnknown, FieldId: ""));
            if (state.ConfigurationContext is not null && scopeObservation is null)
                foreach ((string name, JsonElement value) in state.Answers.Values)
                    if (state.Fields.TryGetValue(name, out FieldDefinition? field)) await CheckStructureAsync(state, field.Node, value, field.Id, 1);
            await CheckOmissionsAsync(state);
            await values.ResolveRootsAsync();
            await requirements.SettleAsync();
            constraints.Track(state.Definition.Configuration, "", [], []);
            if (!ReferenceEquals(objA: state.RootSchema, objB: state.Definition.Configuration)) constraints.Track(state.RootSchema, "", [], []);
            await constraints.CheckAsync();
            bool rootComplete = state.Observations is null || state.Observations.Complete(DefinitionPath.Parse(""));
            if (!rootComplete && (state.RootSchema.Keywords.TryGetProperty("minProperties", out _) ||
                state.RootSchema.Keywords.TryGetProperty("maxProperties", out _)))
                await state.EmitAsync(new(Code: DefinitionDiagnosticCodes.ValuePartiallyObserved, FieldId: ""));
            if (scopeObservation is null && !PropertyCountValid(state.RootSchema, state.Effective.Count, rootComplete))
                await state.EmitAsync(new(Code: DefinitionDiagnosticCodes.ValueInvalid, FieldId: ""));
            if (scopeObservation is null)
                DefinitionArtifactComposer.ObservePreparation("ValidationCompleted", state.Draft);
            return new(state.RootFields.Select(field => state.States[field.Name]), state.Diagnostics, state.Effective, deferred: state.Deferred, unresolved: state.Unresolved, state.Nodes,
                state.DeferredLocations, state.ConfigurationContext, uncertainLocations: state.UncertainLocations.Concat(state.InvalidLocations).Concat(state.DeferredLocations).ToHashSet(),
                unresolvedLocations: state.UnresolvedLocations);
        }
        catch (CompositionException)
        {
            if (diagnosticObserved is not null) await diagnosticObserved(new(Code: DefinitionDiagnosticCodes.ValidationLimit, FieldId: ""));
            return new([], [new(Code: DefinitionDiagnosticCodes.ValidationLimit, FieldId: "")], new(StringComparer.Ordinal));
        }
        catch (DefinitionException exception) when (exception.Code == "path-limit")
        {
            if (diagnosticObserved is not null) await diagnosticObserved(new(Code: DefinitionDiagnosticCodes.ValidationLimit, FieldId: ""));
            return new([], [new(Code: DefinitionDiagnosticCodes.ValidationLimit, FieldId: "")], new(StringComparer.Ordinal));
        }
    }

    private static async ValueTask CheckOmissionsAsync(DefinitionValidationState state)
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
                else { await state.EmitAsync(new(Code: DefinitionDiagnosticCodes.AnswerOmission, FieldId: "")); break; }
            }
        }
    }

    private static async ValueTask CheckStructureAsync(DefinitionValidationState state, DefinitionNode schema, JsonElement value, string fieldId, int depth)
    {
        state.CancellationToken.ThrowIfCancellationRequested();
        state.Budget.Node(depth);
        if (schema.Variants.Count > 0)
        {
            DefinitionNode? branch = SelectVariant(schema, value);
            if (branch is not null) await CheckStructureAsync(state, branch, value, fieldId, depth);
            else await state.EmitAsync(new(Code: DefinitionDiagnosticCodes.ValueVariant, FieldId: fieldId));
            return;
        }
        if (schema.Type == DefinitionNodeType.Mapping && value.ValueKind == JsonValueKind.Object)
            foreach (JsonProperty property in value.EnumerateObject())
            {
                DefinitionNode? child = schema.Properties.GetValueOrDefault(property.Name) ?? schema.AdditionalProperties;
                if (child is null) await state.EmitAsync(new(Code: DefinitionDiagnosticCodes.FieldUnknown, FieldId: fieldId));
                else await CheckStructureAsync(state, child, property.Value, fieldId, depth + 1);
            }
        if (schema.Type == DefinitionNodeType.Sequence && value.ValueKind == JsonValueKind.Array)
            foreach (JsonElement item in value.EnumerateArray()) await CheckStructureAsync(state, schema.Items!, item, fieldId, depth + 1);
    }
}
