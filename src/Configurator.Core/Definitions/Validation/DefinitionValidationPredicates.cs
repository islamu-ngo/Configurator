namespace Configurator.Core.Definitions;

using System.Text.Json;
using System.Text.Json.Nodes;

using static Configurator.Core.Definitions.DefinitionValidationElements;
using static Configurator.Core.Definitions.DefinitionValidator;

internal sealed class DefinitionValidationPredicates(DefinitionValidationState state)
{
    // Root-relative predicates may read a mapping while its siblings are still being resolved.
    internal (string Name, JsonObject Value)? CurrentRoot { private get; set; }
    internal (string Name, DefinitionValidationMappingOverlay Value)? CurrentRootState { private get; set; }

    internal bool GuardRelevant(JsonElement keywords, string[] location)
    {
        if (state.ConfigurationContext is null) return true;
        JsonElement guard = keywords.GetProperty("if");
        IEnumerable<string> names = guard.TryGetProperty("required", out var required)
            ? required.EnumerateArray().Select(item => item.GetString()!) : [];
        if (guard.TryGetProperty("properties", out var properties)) names = names.Concat(properties.EnumerateObject().Select(item => item.Name));
        names = names.Concat(keywords.GetProperty("then").GetProperty("required").EnumerateArray().Select(item => item.GetString()!));
        if (keywords.TryGetProperty("else", out var alternative))
            names = names.Concat(alternative.GetProperty("required").EnumerateArray().Select(item => item.GetString()!));
        return names.Any(name => state.InScope(location.Append(name)));
    }

    internal bool? Evaluate(JsonElement condition, IReadOnlySet<string> unknown, JsonElement? item = null,
        IReadOnlySet<string>? itemUnknown = null, DefinitionPath? itemLocation = null)
    {
        IReadOnlyDictionary<string, JsonElement>? values = WithElementOverlay(condition);
        if (values is null && ObservedRootOverlay(condition) is { } owner)
            values = new Dictionary<string, JsonElement>(state.Effective, StringComparer.Ordinal)
            {
                [owner.Name] = Element(owner.Value, state.Work)
            };
        return EvaluateCondition(condition, values ?? state.Effective, unknown, item, itemUnknown,
            itemLocation: itemLocation, invalidLocations: state.InvalidLocations,
            unresolvedLocations: UndecidedLocations(), budget: state.Budget, observations: state.Observations, work: state.Work);
    }

    internal async ValueTask<bool?> EvaluateAsync(JsonElement condition, IReadOnlySet<string> unknown, JsonElement? item = null,
        IReadOnlySet<string>? itemUnknown = null, DefinitionPath? itemLocation = null)
    {
        IReadOnlyDictionary<string, JsonElement>? values = WithElementOverlay(condition);
        if (values is null && ObservedRootOverlay(condition) is { } owner)
        {
            values = new Dictionary<string, JsonElement>(state.Effective, StringComparer.Ordinal)
            {
                [owner.Name] = await ElementAsync(owner.Value, state.Work).ConfigureAwait(continueOnCapturedContext: false)
            };
        }
        return await EvaluateConditionAsync(condition, values ?? state.Effective, unknown, item, itemUnknown, itemLocation: itemLocation,
            observations: state.Observations, work: state.Work, invalidLocations: state.InvalidLocations,
            unresolvedLocations: UndecidedLocations(), budget: state.Budget)
            .ConfigureAwait(continueOnCapturedContext: false);
    }

    private (string Name, JsonObject Value)? ObservedRootOverlay(JsonElement condition) =>
        CurrentRoot is { } owner && !state.Effective.ContainsKey(owner.Name)
        && ScopedReferences(condition, "root").Contains(owner.Name, StringComparer.Ordinal) ? owner : null;

    private Dictionary<string, JsonElement>? WithElementOverlay(JsonElement condition)
    {
        if (CurrentRootState is not { } owner || state.Effective.ContainsKey(owner.Name)
            || !ScopedReferences(condition, "root").Contains(owner.Name, StringComparer.Ordinal))
            return null;
        return new(state.Effective, StringComparer.Ordinal) { [owner.Name] = owner.Value.Materialize() };
    }

    private HashSet<DefinitionPath> UndecidedLocations() => state.NestedDeferred.Count == 0 ? state.UnresolvedLocations
        : state.UnresolvedLocations.Concat(state.NestedDeferred).ToHashSet();
}
