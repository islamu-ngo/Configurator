namespace Configurator.Core.Definitions;

using System.Text.Json;

using static Configurator.Core.Definitions.DefinitionLocalValueRules;

/// <summary>Validates an ordinary root leaf without allocating a recursive traversal or a path for every scalar.</summary>
internal static class DefinitionRootScalar
{
    internal static void Resolve(DefinitionValidationState state, FieldDefinition field, JsonElement scalarElement,
        bool present, bool active)
    {
        state.Budget.Node(1);
        bool required = active && field.Required;
        DefinitionPath? path = ResolvePresence(state, field, active: active, ref present, ref scalarElement);

        bool valid = true;
        if (active && !present) RecordAbsence(state, field, path);
        if (active && present) valid = Validate(state, field, scalarElement, path);
        RecordField(state, field, active: active, required: required, present: present, valid: valid);
    }

    private static DefinitionPath? ResolvePresence(DefinitionValidationState state, FieldDefinition field, bool active,
        ref bool present, ref JsonElement scalarElement)
    {
        DefinitionPath? path = active && state.Answers.Omitted.Count > 0 ? DefinitionPath.FromSegments([field.Name]) : null;
        if (!active || path is not null && state.Answers.Omitted.Contains(path)) present = false;
        else if (!present && field.Node.Keywords.TryGetProperty("x-configurator", out JsonElement metadata)
            && metadata.TryGetProperty("initialValue", out JsonElement initial))
        {
            scalarElement = initial;
            present = true;
        }
        return path;
    }

    private static void RecordAbsence(DefinitionValidationState state, FieldDefinition field, DefinitionPath? path)
    {
        var sensitivity = (FieldSensitivity)Math.Max(val1: (int)state.RootSensitivity, val2: (int)FieldDefinition.SensitivityOf(field.Node));
        if (state.Draft && sensitivity == FieldSensitivity.Secret)
        {
            state.Deferred.Add(field.Name);
            state.RootDeferred.Add(field.Name);
            state.DeferredLocations.Add(path ?? DefinitionPath.FromSegments([field.Name]));
        }
        else if (field.Required)
        {
            state.UncertainLocations.Add(path ?? DefinitionPath.FromSegments([field.Name]));
            state.Missing.Add((field.Name, field.Id.ToString(), [], []));
        }
    }

    private static bool Validate(DefinitionValidationState state, FieldDefinition field, JsonElement scalarElement, DefinitionPath? path)
    {
        state.Effective.Add(field.Name, scalarElement.Clone());
        if (LocalScalarValueValid(field.Node, scalarElement)) return true;
        state.InvalidLocations.Add(path ?? DefinitionPath.FromSegments([field.Name]));
        foreach (string code in FailureCodes(field.Node, scalarElement))
            state.Diagnostics.Add(new(code: code, fieldId: field.Id.ToString(), state.EmptyRootLocation));
        return false;
    }

    private static void RecordField(DefinitionValidationState state, FieldDefinition field, bool active, bool required,
        bool present, bool valid)
    {
        state.Nodes.Add(new(field.Id.ToString(), [], active: active, @required: required, provided: active && present, valid: valid,
            obligation: active && required, obligationReady: present && valid, missing: !present,
            FieldDefinition.EffectiveSensitivity(field.Node, state.RootSensitivity), state.EmptyRootLocation));
        state.States.Add(field.Name, new(field, active: active, @required: required, provided: active && present, error: !valid));
    }
}
