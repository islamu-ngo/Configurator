namespace Configurator.Core.Definitions;

using System.Text.Json;
using System.Text.Json.Nodes;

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

    internal async ValueTask<bool?> EvaluateAsync(JsonElement condition, IReadOnlySet<string> unknown, JsonElement? item = null,
        IReadOnlySet<string>? itemUnknown = null, DefinitionPath? itemLocation = null)
    {
        IReadOnlyDictionary<string, JsonElement> values = state.Effective;
        if (CurrentRootState is { } ownerState && !state.Effective.ContainsKey(ownerState.Name)
            && ScopedReferences(condition, "root").Contains(ownerState.Name, StringComparer.Ordinal))
        {
            values = new Dictionary<string, JsonElement>(state.Effective, StringComparer.Ordinal)
            {
                [ownerState.Name] = ownerState.Value.Materialize()
            };
        }
        else if (CurrentRoot is { } owner && !state.Effective.ContainsKey(owner.Name)
            && ScopedReferences(condition, "root").Contains(owner.Name, StringComparer.Ordinal))
        {
            values = new Dictionary<string, JsonElement>(state.Effective, StringComparer.Ordinal)
            {
                [owner.Name] = await ElementAsync(owner.Value, state.Work)
            };
        }
        IReadOnlySet<DefinitionPath> undecided = state.NestedDeferred.Count == 0 ? state.UnresolvedLocations
            : state.UnresolvedLocations.Concat(state.NestedDeferred).ToHashSet();
        return await EvaluateConditionAsync(condition, values, unknown, item, itemUnknown, itemLocation: itemLocation,
            observations: state.Observations, work: state.Work, invalidLocations: state.InvalidLocations, unresolvedLocations: undecided, budget: state.Budget);
    }
}
