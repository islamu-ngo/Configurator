namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using static Configurator.Core.Definitions.DefinitionValidationElements;

internal sealed class DefinitionObservedRootReader(DefinitionValidationState state, DefinitionValidationConstraints constraints,
    DefinitionValidationPredicates predicates)
{
    private readonly DefinitionValidationObservedValues _observed = new(state, constraints, predicates);

    internal bool ResolveField(FieldDefinition field, bool active)
    {
        bool supplied = state.Answers.Values.TryGetValue(field.Name, out JsonElement source);
        var resolved = _observed.Resolve(field.Node, supplied ? JsonNode.Parse(source.GetRawText()) : null,
            supplied, [field.Name], field.Id.ToString(), [], active: active, @required: active && field.Required, state.RootSensitivity);
        predicates.CurrentRoot = null;
        if (active && resolved.Present)
            state.Effective.Add(field.Name, Element(resolved.Value, state.Work));
        return resolved.Present;
    }

    internal void ResolveEntry(string name, JsonElement supplied, int entry)
    {
        var resolved = _observed.Resolve(state.RootSchema.AdditionalProperties!, JsonNode.Parse(supplied.GetRawText()),
            present: true, [name], "", ["@entry", entry.ToString(CultureInfo.InvariantCulture)], active: true, @required: true,
            state.RootSensitivity, [DefinitionLocationSegment.MapEntry(entry)]);
        if (resolved.Present)
            state.Effective.Add(name, Element(resolved.Value, state.Work));
    }

    internal async ValueTask<bool> ResolveFieldAsync(FieldDefinition field, bool active)
    {
        bool supplied = state.Answers.Values.TryGetValue(field.Name, out JsonElement source);
        JsonNode? value = supplied ? JsonNode.Parse(source.GetRawText()) : null;
        var resolved = await _observed.ResolveAsync(field.Node, value, supplied, [field.Name], field.Id.ToString(), [], active: active,
            @required: active && field.Required, state.RootSensitivity).ConfigureAwait(continueOnCapturedContext: false);
        predicates.CurrentRoot = null;
        if (active && resolved.Present)
            state.Effective.Add(field.Name, await ElementAsync(resolved.Value, state.Work).ConfigureAwait(continueOnCapturedContext: false));
        return resolved.Present;
    }

    internal async ValueTask ResolveEntryAsync(string name, JsonElement supplied, int entry)
    {
        var resolved = await _observed.ResolveAsync(state.RootSchema.AdditionalProperties!, JsonNode.Parse(supplied.GetRawText()),
            present: true, [name], "", ["@entry", entry.ToString(CultureInfo.InvariantCulture)], active: true, @required: true,
            state.RootSensitivity, correction: [DefinitionLocationSegment.MapEntry(entry)]).ConfigureAwait(continueOnCapturedContext: false);
        if (resolved.Present)
            state.Effective.Add(name, await ElementAsync(resolved.Value, state.Work).ConfigureAwait(continueOnCapturedContext: false));
    }
}
