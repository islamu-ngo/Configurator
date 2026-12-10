namespace Configurator.Core.Definitions;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Secrets;

using static Configurator.Core.Definitions.DefinitionValidator;

internal sealed class DefinitionValidationRootValues(DefinitionValidationState state, DefinitionValidationConstraints constraints,
    DefinitionValidationPredicates predicates)
{
    private readonly HashSet<string> _visiting = new(StringComparer.Ordinal);
    private readonly DefinitionValidationElementValues _elements = new(state, constraints, predicates);
    private readonly DefinitionValidationObservedValues _observed = new(state, constraints, predicates);

    internal async ValueTask ResolveRootsAsync()
    {
        foreach (FieldDefinition field in state.RootFields) await ActivateAsync(field);
        if (state.RootSchema.AdditionalProperties is { } rootMap)
        {
            int entry = 0;
            foreach ((string name, JsonElement supplied) in state.Answers.Values)
            {
                if (state.Fields.ContainsKey(name)) continue;
                if (state.Observations is null && state.Work is null)
                {
                    var resolved = await _elements.ResolveAsync(rootMap, supplied, present: true, [name], "",
                        ["@entry", entry.ToString(CultureInfo.InvariantCulture)], active: true, @required: true, state.RootSensitivity,
                        correction: [DefinitionLocationSegment.MapEntry(entry)]);
                    if (resolved.Present) state.Effective.Add(name, resolved.Modified ? resolved.Value : resolved.Value.Clone());
                }
                else
                {
                    var resolved = await _observed.ResolveAsync(rootMap, JsonNode.Parse(supplied.GetRawText()), present: true, [name], "",
                        ["@entry", entry.ToString(CultureInfo.InvariantCulture)], active: true, @required: true, state.RootSensitivity,
                        correction: [DefinitionLocationSegment.MapEntry(entry)]);
                    if (resolved.Present) state.Effective.Add(name, await ElementAsync(resolved.Value, state.Work));
                }
                entry++;
            }
        }
    }

    private async ValueTask ActivateAsync(FieldDefinition field)
    {
        state.CancellationToken.ThrowIfCancellationRequested();
        if (state.Work is not null) await state.Work.VisitAsync();
        if (state.States.ContainsKey(field.Name)) return;
        if (!_visiting.Add(field.Name)) throw new DefinitionException(DefinitionDiagnosticCodes.ActivationCycle);
        foreach (string dependency in await SchemaReferencesAsync(field.Node, "root", state.Work))
            if (dependency != field.Name && state.Fields.TryGetValue(dependency, out FieldDefinition? controller)) await ActivateAsync(controller);
        bool inScope = state.InScope([field.Name]);
        bool? applies = field.ActiveWhen is { } condition ? await predicates.EvaluateAsync(condition, state.Unknown()) : true;
        if (applies is null && inScope)
        {
            state.Unresolved.Add(field.Name);
            state.UncertainLocations.Add(DefinitionPath.FromSegments([field.Name]));
        }
        bool active = applies == true && inScope;
        bool supplied = state.Answers.Values.TryGetValue(field.Name, out JsonElement source);
        int before = state.Diagnostics.Count;
        if (state.Observations is null && state.Work is null &&
            field.Node.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence) &&
            field.Node.Variants.Count == 0)
        {
            if (state.YieldGate is not null) await state.YieldGate.StepAsync();
            ResolveRootScalar(field, source, present: supplied, active: active, @required: active && field.Required);
        }
        else if (state.Observations is null && state.Work is null)
        {
            var resolved = await _elements.ResolveAsync(field.Node, supplied ? source : null, supplied, [field.Name],
                field.Id, [], active: active, @required: active && field.Required, state.RootSensitivity);
            predicates.CurrentRootState = null;
            if (active && resolved.Present) state.Effective.Add(field.Name, resolved.Modified ? resolved.Value : resolved.Value.Clone());
            state.States.Add(field.Name, new(field, active: active, @required: active && field.Required, provided: active && resolved.Present, error: state.Diagnostics.Count != before));
        }
        else
        {
            JsonNode? value = supplied ? JsonNode.Parse(source.GetRawText()) : null;
            var resolved = await _observed.ResolveAsync(field.Node, value, supplied, [field.Name], field.Id, [], active: active,
                @required: active && field.Required, state.RootSensitivity);
            predicates.CurrentRoot = null;
            if (active && resolved.Present) state.Effective.Add(field.Name, await ElementAsync(resolved.Value, state.Work));
            state.States.Add(field.Name, new(field, active: active, @required: active && field.Required, provided: active && resolved.Present, error: state.Diagnostics.Count != before));
        }
        if (state.Diagnostics.Count != before) state.InvalidControllers.Add(field.Name);
        _visiting.Remove(field.Name);
    }

    private void ResolveRootScalar(FieldDefinition field, JsonElement scalarElement, bool present, bool active, bool required)
    {
        DefinitionNode schema = field.Node;
        state.Budget.Node(1);
        DefinitionPath? observedPath = null;
        DefinitionPath GetPath() => observedPath ??= DefinitionPath.FromSegments([field.Name]);

        if (!active || (state.Answers.Omitted.Count > 0 && state.Answers.Omitted.Contains(GetPath())))
        {
            present = false;
        }
        else if (!present && schema.Keywords.TryGetProperty("x-configurator", out JsonElement metadata)
            && metadata.TryGetProperty("initialValue", out JsonElement initial))
        {
            scalarElement = initial;
            present = true;
        }

        var sensitivity = (FieldSensitivity)Math.Max(val1: (int)state.RootSensitivity, val2: (int)FieldDefinition.SensitivityOf(schema));
        bool missingSecret = active && !present && state.Draft && sensitivity == FieldSensitivity.Secret;
        if (missingSecret)
        {
            DefinitionPath path = GetPath();
            state.Deferred.Add(field.Name);
            state.RootDeferred.Add(field.Name);
            state.DeferredLocations.Add(path);
        }

        if (active && !present && required && !missingSecret)
        {
            state.UncertainLocations.Add(GetPath());
            state.Missing.Add((field.Name, field.Id, [], []));
        }

        bool valid = true;
        if (active && present)
        {
            state.Effective.Add(field.Name, scalarElement.Clone());
            valid = LocalScalarValueValid(schema, scalarElement);
            if (!valid)
            {
                state.InvalidLocations.Add(GetPath());
                IReadOnlyList<string> secretFailures = schema.Secret is { } secret && scalarElement.ValueKind == JsonValueKind.String
                    ? SecretValueValidator.Validate(secret, scalarElement.GetString()!) : [];
                IReadOnlyList<string> codes = secretFailures.Count != 0 ? secretFailures
                    : FormatInvalid(schema, scalarElement) ? [DefinitionDiagnosticCodes.FormatInvalid] : [DefinitionDiagnosticCodes.ValueInvalid];
                foreach (string code in codes)
                    state.Diagnostics.Add(new(code: code, fieldId: field.Id, state.EmptyRootLocation));
            }
        }

        bool obligation = active && required;
        bool obligationReady = present && valid;
        state.Nodes.Add(new(field.Id, [], active: active, @required: required, provided: active && present, valid: valid,
            obligation: obligation, obligationReady: obligationReady, missing: !present, FieldDefinition.EffectiveSensitivity(schema, state.RootSensitivity),
            state.EmptyRootLocation));
        state.States.Add(field.Name, new(field, active: active, @required: required, provided: active && present, error: !valid));
    }
}
