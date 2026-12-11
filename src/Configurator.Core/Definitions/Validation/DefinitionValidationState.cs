namespace Configurator.Core.Definitions;

using System.Text.Json;
using Configurator.Core.Composition;

/// <summary>Trusted inputs and accumulated facts for one run. Answers and evidence are borrowed for that run only.</summary>
internal sealed class DefinitionValidationState(PreparationDefinition definition, DefinitionEvaluationInput answers,
    DefinitionNode rootSchema, IReadOnlyList<FieldDefinition> rootFields, FieldSensitivity rootSensitivity,
    bool draft, DefinitionImportEvidence? observations, DefinitionImportWork? work,
    Func<DefinitionDiagnostic, ValueTask>? diagnosticObserved, CompositionBudget budget, CooperativeYieldGate? yieldGate,
    CancellationToken cancellationToken)
{
    private static readonly IReadOnlySet<string> EmptyUnknownSet = new HashSet<string>(0, StringComparer.Ordinal);

    internal PreparationDefinition Definition { get; } = definition;
    internal DefinitionEvaluationInput Answers { get; } = answers;
    internal DefinitionNode RootSchema { get; } = rootSchema;
    internal IReadOnlyList<FieldDefinition> RootFields { get; } = rootFields;
    internal FieldSensitivity RootSensitivity { get; } = rootSensitivity;
    internal bool Draft { get; } = draft;
    internal CancellationToken CancellationToken { get; } = cancellationToken;
    internal DefinitionImportEvidence? Observations { get; } = observations;
    internal DefinitionImportWork? Work { get; } = work;
    internal Func<DefinitionDiagnostic, ValueTask>? DiagnosticObserved { get; } = diagnosticObserved;
    internal Action<DefinitionDiagnostic>? SynchronousObserver { get; init; }
    internal CompositionBudget Budget { get; } = budget;
    internal CooperativeYieldGate? YieldGate { get; } = yieldGate;
    internal DefinitionConfigurationContext? ConfigurationContext { get; set; }

    internal Dictionary<string, JsonElement> Effective { get; } = new(rootFields.Count, StringComparer.Ordinal);
    internal List<DefinitionDiagnostic> Diagnostics { get; } = new(Math.Min(val1: rootFields.Count, val2: 64));
    internal Dictionary<string, FieldState> States { get; } = new(rootFields.Count, StringComparer.Ordinal);
    internal List<DefinitionNodeState> Nodes { get; } = new(rootFields.Count);
    internal DefinitionCorrectionLocation EmptyRootLocation { get; } = new(answers.InputRevision, []);
    internal HashSet<string> Deferred { get; } = new(StringComparer.Ordinal);
    internal HashSet<DefinitionPath> DeferredLocations { get; } = [];
    internal HashSet<string> Unresolved { get; } = new(StringComparer.Ordinal);
    // Top-level members whose entire value is deferred, and nested values whose decision is still open. Nested
    // causes stay at path granularity so they never make an answered sibling undecided.
    internal HashSet<string> RootDeferred { get; } = new(StringComparer.Ordinal);
    internal HashSet<DefinitionPath> NestedDeferred { get; } = [];
    internal HashSet<DefinitionPath> UnresolvedLocations { get; } = [];
    internal HashSet<string> InvalidControllers { get; } = new(StringComparer.Ordinal);
    internal HashSet<DefinitionPath> InvalidLocations { get; } = [];
    internal HashSet<DefinitionPath> UncertainLocations { get; } = new(Math.Min(val1: rootFields.Count, val2: 64));
    internal Dictionary<string, FieldDefinition> Fields { get; } = rootFields.ToDictionary(field => field.Name, StringComparer.Ordinal);
    internal List<(string Root, string Id, string[] Path, DefinitionLocationSegment[] Correction)> Missing { get; } = new(Math.Min(val1: rootFields.Count, val2: 64));

    internal void Emit(DefinitionDiagnostic diagnostic)
    {
        Diagnostics.Add(diagnostic);
        SynchronousObserver?.Invoke(diagnostic);
    }

    internal async ValueTask EmitAsync(DefinitionDiagnostic diagnostic)
    {
        Diagnostics.Add(diagnostic);
        if (DiagnosticObserved is not null)
            await DiagnosticObserved(diagnostic).ConfigureAwait(continueOnCapturedContext: false);
    }

    internal bool InScope(IEnumerable<string> location)
    {
        if (ConfigurationContext is not null) return ConfigurationContext.Includes(location);
        if (Definition.Deployment is not { } deployment) return true;
        DefinitionPath path = DefinitionPath.FromSegments(location);
        return path.ToPointer() != deployment.RecipePointer && path.ToPointer() != deployment.ScopePointer;
    }

    internal IReadOnlySet<string> Unknown()
    {
        if (RootDeferred.Count == 0 && Unresolved.Count == 0 && (Observations is not null || InvalidControllers.Count == 0))
            return EmptyUnknownSet;
        return CreateUnknownSet();
    }

    internal HashSet<string> CreateUnknownSet() => RootDeferred.Concat(Unresolved)
        .Concat(Observations is null ? InvalidControllers : []).ToHashSet(StringComparer.Ordinal);
}
