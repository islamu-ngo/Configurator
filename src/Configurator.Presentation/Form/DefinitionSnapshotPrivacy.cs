namespace Configurator.Presentation;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

/// <summary>Compares private edits and removes private data before a snapshot can be replayed.</summary>
internal sealed class DefinitionSnapshotPrivacy(
    PreparationDefinition definition,
    IReadOnlyList<DefinitionFieldInput> fields,
    DefinitionFormUndoHistory.SnapshotPurge purge,
    Func<IReadOnlyList<string>, bool> isPrivatePath)
{
    private bool SecretsOnly => purge == DefinitionFormUndoHistory.SnapshotPurge.Secrets;

    // Checkpoints preserve public siblings. History conservatively retires an entire protected tree.
    private bool ConfigurationLocked { get; } = purge switch
    {
        DefinitionFormUndoHistory.SnapshotPurge.Secrets => DefinitionSecretPolicy.IsSecret(definition.Configuration),
        DefinitionFormUndoHistory.SnapshotPurge.ProtectedBaseline => DefinitionSecretPolicy.DeclaresProtected(definition.Configuration),
        _ => DefinitionSecretPolicy.IsProtected(definition.Configuration)
    };

    internal bool TouchesPrivacy(DefinitionAcceptedEditingState before, DefinitionAcceptedEditingState after) =>
        PrivateValues(before) != PrivateValues(after) ||
        PrivateFieldChanged(before: before, after: after) ||
        UnlistedRootChanged(before: before, after: after) ||
        !PrivateDrafts(before).SequenceEqual(PrivateDrafts(after)) ||
        !OmissionsMatch(a: before.Omitted, b: after.Omitted, path => isPrivatePath(path.Segments));

    private IEnumerable<(string Path, string Text)> PrivateDrafts(DefinitionAcceptedEditingState state) =>
        state.RootInput.DraftTexts.Where(d => isPrivatePath(d.Path)).Select(d => (string.Join('\0', d.Path), d.Text));

    private bool MayHoldPrivateData(DefinitionNode node) =>
        SecretsOnly ? ContainsSecretDescendants(node) : DefinitionSecretPolicy.IsProtected(node);

    private bool PrivateFieldChanged(DefinitionAcceptedEditingState before, DefinitionAcceptedEditingState after)
    {
        for (int index = 0; index < fields.Count; index++)
        {
            FieldDefinition field = fields[index].Definition;
            if (!ConfigurationLocked && !MayHoldPrivateData(field.Node)) continue;

            if (!FieldStateEquivalent(a: before.Inputs[index], b: after.Inputs[index]))
                return true;
            string fieldId = field.Id.ToString();
            if (!OmissionsMatch(a: before.Omitted, b: after.Omitted, path => path.Segments.Count > 0 && path.Segments[0] == fieldId))
                return true;
        }
        return false;
    }

    private bool UnlistedRootChanged(DefinitionAcceptedEditingState before, DefinitionAcceptedEditingState after)
    {
        foreach (string name in before.Root.Keys.Concat(after.Root.Keys).Distinct(StringComparer.Ordinal))
        {
            if (fields.Any(field => field.Definition.Name == name)) continue;
            bool beforeHas = before.Root.TryGetValue(name, out JsonElement bv);
            bool afterHas = after.Root.TryGetValue(name, out JsonElement av);
            if (beforeHas == afterHas && (!beforeHas || JsonElement.DeepEquals(element1: bv, element2: av))) continue;
            if (IsPrivateRoot(name)) return true;
        }
        return false;
    }

    private bool IsPrivateRoot(string name) =>
        ConfigurationLocked || isPrivatePath([name]) ||
        definition.Configuration.Properties.TryGetValue(name, out DefinitionNode? property) && MayHoldPrivateData(property);

    private string? PrivateValues(DefinitionAcceptedEditingState state)
    {
        var parts = new List<string>();
        foreach ((string name, JsonElement value) in state.Root.OrderBy(p => p.Key, StringComparer.Ordinal))
            if (ContainsPrivateValue(name, value)) parts.Add(name + ":" + value.GetRawText());
        return parts.Count == 0 ? null : string.Join("|", parts);
    }

    private bool ContainsPrivateValue(string name, JsonElement value)
    {
        if (ConfigurationLocked) return true;
        if (!definition.Configuration.Properties.TryGetValue(name, out DefinitionNode? schema))
            return isPrivatePath([name]);

        JsonNode? node = JsonNode.Parse(value.GetRawText());
        JsonNode? scrubbed = SecretsOnly
            ? DefinitionSecretPolicy.RemoveSecrets(schema, node?.DeepClone())
            : (DefinitionSecretPolicy.RemoveProtected(schema, node?.DeepClone()) ? null : node?.DeepClone());
        return node?.ToJsonString() != scrubbed?.ToJsonString();
    }

    internal void Scrub(DefinitionAcceptedEditingState state)
    {
        if (ConfigurationLocked)
        {
            state.Retire();
            return;
        }

        ScrubRoot(state);
        for (int index = 0; index < fields.Count; index++)
            ScrubField(fields[index].Definition, state.Inputs[index]);

        state.RootInput.ScrubPrivate(isPrivatePath);
        state.Omitted.RemoveWhere(path => isPrivatePath(path.Segments));
    }

    private void ScrubRoot(DefinitionAcceptedEditingState state)
    {
        JsonNode? rootNode = JsonSerializer.SerializeToNode(state.Root);
        JsonNode? scrubbedRoot = SecretsOnly
            ? DefinitionSecretPolicy.RemoveSecrets(definition.Configuration, rootNode)
            : (DefinitionSecretPolicy.RemoveProtected(definition.Configuration, rootNode) ? null : rootNode);

        state.Root.Clear();
        if (scrubbedRoot is JsonObject mapping)
        {
            foreach ((string key, JsonNode? val) in mapping)
                state.Root.Add(key, JsonSerializer.SerializeToElement(val));
        }
    }

    private void ScrubField(FieldDefinition field, DefinitionFieldState fieldState)
    {
        bool wholePrivate = SecretsOnly
            ? DefinitionSecretPolicy.IsSecret(field.Node)
            : DefinitionSecretPolicy.DeclaresProtected(field.Node);
        if (wholePrivate)
        {
            fieldState.Retire();
            return;
        }

        if (fieldState.Value is { } supplied)
            fieldState.Text = DisplayValue(supplied);
        else if (MayHoldPrivateData(field.Node) || isPrivatePath([field.Id.ToString()]))
        {
            fieldState.Text = string.Empty;
            fieldState.InputDiagnosticCode = null;
            fieldState.Origin = DefinitionAnswerOrigin.Omitted;
        }

        fieldState.ScrubPrivate(isPrivatePath);
    }

    private static string DisplayValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        _ => value.GetRawText()
    };

    private static bool ContainsSecretDescendants(DefinitionNode node) =>
        DefinitionSecretPolicy.IsSecret(node) ||
        node.Properties.Values.Any(ContainsSecretDescendants) ||
        node.Items is not null && ContainsSecretDescendants(node.Items) ||
        node.AdditionalProperties is not null && ContainsSecretDescendants(node.AdditionalProperties) ||
        node.Variants.Any(ContainsSecretDescendants);

    private static bool OmissionsMatch(HashSet<DefinitionPath> a, HashSet<DefinitionPath> b, Func<DefinitionPath, bool> filter)
    {
        var first = a.Where(filter).OrderBy(p => p.ToString(), StringComparer.Ordinal);
        var second = b.Where(filter).OrderBy(p => p.ToString(), StringComparer.Ordinal);
        return first.SequenceEqual(second);
    }

    internal static bool SnapshotsEquivalent(DefinitionAcceptedEditingState a, DefinitionAcceptedEditingState b)
    {
        if (a.Root.Count != b.Root.Count || !a.Omitted.SetEquals(b.Omitted)) return false;
        foreach ((string key, JsonElement value) in a.Root)
            if (!b.Root.TryGetValue(key, out JsonElement other) || !JsonElement.DeepEquals(element1: value, element2: other)) return false;
        for (int index = 0; index < a.Inputs.Length; index++)
            if (!FieldStateEquivalent(a: a.Inputs[index], b: b.Inputs[index])) return false;
        return FieldStateEquivalent(a: a.RootInput, b: b.RootInput);
    }

    private static bool FieldStateEquivalent(DefinitionFieldState a, DefinitionFieldState b) =>
        a.Text == b.Text &&
        a.Origin == b.Origin &&
        a.InputDiagnosticCode == b.InputDiagnosticCode &&
        DefinitionFieldState.EqualCollections(left: a, right: b);
}
