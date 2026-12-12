namespace Configurator.Core.Definitions;

using System.Text.Json;

/// <summary>Settles mapping obligations after declared members, before additional entries.
/// The first child index excludes any placeholder for the mapping itself.</summary>
internal sealed class DefinitionMappingRequirements(DefinitionValidationState state, DefinitionNode schema,
    string[] location, string fieldId, string[] safePath, DefinitionLocationSegment[] correction,
    FieldSensitivity sensitivity, int firstChild, IReadOnlySet<string> unknown, Func<string, bool> contains)
{
    private readonly HashSet<string> _required = new(StringComparer.Ordinal);

    internal DefinitionDiagnostic? ApplyGuard(bool? holds)
    {
        JsonElement keywords = schema.Keywords;
        if (holds == true) Require(keywords.GetProperty("then").GetProperty("required"));
        else if (holds == false && keywords.TryGetProperty("else", out JsonElement alternative))
            Require(alternative.GetProperty("required"));
        else if (holds is null)
        {
            if (state.Observations is not null)
                return new(code: DefinitionDiagnosticCodes.ConditionUnobserved, fieldId: fieldId,
                    new DefinitionCorrectionLocation(state.Answers.InputRevision, correction));
            state.UnresolvedLocations.Add(DefinitionPath.FromSegments(location));
        }
        return null;
    }

    private void Require(JsonElement names)
    {
        foreach (JsonElement name in names.EnumerateArray())
            if (state.InScope(location.Append(name.GetString()!))) _required.Add(name.GetString()!);
    }

    // Null represents one charged visit. Unobserved members cannot establish a missing-value witness.
    internal IEnumerable<DefinitionDiagnostic?> Settle()
    {
        if (schema.Keywords.TryGetProperty("dependentRequired", out JsonElement relationships))
            foreach (JsonProperty dependency in relationships.EnumerateObject())
                if (unknown.Contains(dependency.Name)) state.UnresolvedLocations.Add(DefinitionPath.FromSegments(location));
                else if (contains(dependency.Name)) Require(dependency.Value);
        foreach (string name in _required)
            foreach (DefinitionDiagnostic? step in SettleMember(name)) yield return step;
    }

    private IEnumerable<DefinitionDiagnostic?> SettleMember(string name)
    {
        string[] requiredPath = [.. safePath, name];
        for (int index = firstChild; index < state.Nodes.Count; index++)
        {
            if (state.Work is not null) yield return null;
            DefinitionNodeState node = state.Nodes[index];
            if (node.FieldId != fieldId || !node.RelativePath.SequenceEqual(requiredPath, StringComparer.Ordinal)) continue;
            if (!node.IsActive) yield break;
            foreach (DefinitionDiagnostic? step in PromoteObligation(index, node, requiredPath)) yield return step;
            break;
        }
        if (unknown.Contains(name))
        {
            if (state.Observations is not null)
                yield return new(code: DefinitionDiagnosticCodes.ValueUnobserved, fieldId: fieldId,
                    new DefinitionCorrectionLocation(state.Answers.InputRevision, [.. correction, DefinitionLocationSegment.Property(name)]));
            yield break;
        }
        if (!contains(name)) RecordAbsence(name, requiredPath);
    }

    private IEnumerable<DefinitionDiagnostic?> PromoteObligation(int index, DefinitionNodeState node, string[] requiredPath)
    {
        bool hasChildObligation = false;
        for (int child = firstChild; child < state.Nodes.Count; child++)
        {
            if (state.Work is not null) yield return null;
            DefinitionNodeState descendant = state.Nodes[child];
            if (descendant.FieldId == fieldId && descendant.IsObligation &&
                descendant.RelativePath.Count > requiredPath.Length &&
                descendant.RelativePath.Take(requiredPath.Length).SequenceEqual(requiredPath, StringComparer.Ordinal))
            {
                hasChildObligation = true;
                break;
            }
        }
        state.Nodes[index] = new(node.FieldId, node.RelativePath, node.IsActive, @required: true, provided: node.IsProvided,
            valid: node.IsReady, obligation: !hasChildObligation, obligationReady: node.IsProvided && node.IsReady,
            missing: node.IsMissing, node.Sensitivity, node.Location);
    }

    private void RecordAbsence(string name, string[] requiredPath)
    {
        DefinitionPath childPath = DefinitionPath.FromSegments([.. location, name]);
        state.UncertainLocations.Add(childPath);
        DefinitionNode child = schema.Properties[name];
        if (state.Draft && FieldDefinition.EffectiveSensitivity(child, sensitivity) == FieldSensitivity.Secret)
        {
            state.Deferred.Add(location[0]);
            state.NestedDeferred.Add(childPath);
            state.DeferredLocations.Add(childPath);
        }
        else state.Missing.Add((location[0], fieldId, requiredPath, [.. correction, DefinitionLocationSegment.Property(name)]));
    }
}
