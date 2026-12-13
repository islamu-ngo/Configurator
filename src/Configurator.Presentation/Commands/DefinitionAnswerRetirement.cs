namespace Configurator.Presentation.Commands;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

/// <summary>Prunes accepted answers and draft state under the form gate, before history and observers see a new revision.</summary>
internal sealed class DefinitionAnswerRetirement(DefinitionFormModel form, DefinitionEditingState editing,
    DefinitionFormIndex index)
{
    internal void ClearProtected(bool configurationProtected)
    {
        HashSet<string[]> retiredOmissions = DefinitionFormRetiredPaths.CreateSet();
        foreach (DefinitionFieldInput field in editing.Fields)
            ClearField(field, configurationProtected, retiredOmissions);
        ClearRoot(retiredOmissions);
    }

    private void ClearField(DefinitionFieldInput field, bool configurationProtected, HashSet<string[]> retiredOmissions)
    {
        FieldDefinition definition = field.Definition;
        if (!configurationProtected && !DefinitionSecretPolicy.IsProtected(definition.Node)) return;
        if (configurationProtected || DefinitionSecretPolicy.DeclaresProtected(definition.Node))
        {
            ClearEntireField(field);
            return;
        }
        JsonNode? original = field.Value is { } supplied ? JsonNode.Parse(supplied.GetRawText()) : null;
        JsonNode? retained = original?.DeepClone();
        if (original is not null && DefinitionSecretPolicy.RemoveProtected(definition.Node, retained))
        {
            ClearEntireField(field);
            return;
        }
        RetainFieldState(field, original: original, retained: retained, retiredOmissions);
    }

    // Location and omission checks resolve rows and branches against the current value, so they run before pruning.
    private void RetainFieldState(DefinitionFieldInput field, JsonNode? original, JsonNode? retained,
        HashSet<string[]> retiredOmissions)
    {
        (HashSet<string[]> drafts, HashSet<string[]> origins) = DefinitionFormRetiredPaths.FindDiscarded(field.PrivateStatePaths(),
            path => form.RequiresMaskingAt(path, literal: false), original: original, retained: retained, 1);
        foreach (DefinitionPath omitted in editing.Omitted.Where(path =>
                     path.Segments.Count > 1 && path.Segments[0] == field.Definition.Name))
        {
            string[] segments = omitted.Segments.ToArray();
            if (DefinitionFormRetiredPaths.Vanished(original: original, retained: retained, segments, 1) ||
                form.RequiresMaskingAt(segments, literal: true))
                retiredOmissions.Add(segments);
        }
        JsonElement? retainedElement = field.Value is { ValueKind: JsonValueKind.Null } nullable ? nullable :
            retained is null ? null : JsonSerializer.SerializeToElement(retained);
        field.RetainPublic(retainedElement, clearDraft: drafts.Contains, forgetOrigin: origins.Contains);
    }

    private void ClearEntireField(DefinitionFieldInput field)
    {
        editing.ClearRows(form.GetEditorIdentity([field.Definition.Id.ToString()]));
        field.Clear();
    }

    private void ClearRoot(HashSet<string[]> retiredOmissions)
    {
        DefinitionFieldState rootInput = editing.RootInput;
        JsonObject rootOriginal = JsonSerializer.SerializeToNode(editing.Root)!.AsObject();
        JsonObject rootRetained = rootOriginal.DeepClone().AsObject();
        foreach (string name in editing.Root.Keys.Where(name => !index.FieldIdsByName.ContainsKey(name)).ToArray())
        {
            bool resolved = form.TryRootMetadata([name], out DefinitionFormIndex.Node node, out _, out bool inheritedProtected);
            if (!resolved || inheritedProtected || DefinitionSecretPolicy.RemoveProtected(node.Schema, rootRetained[name]))
                rootRetained.Remove(name);
        }
        (HashSet<string[]> rootDrafts, HashSet<string[]> rootOrigins) = DefinitionFormRetiredPaths.FindDiscarded(
            rootInput.DraftTexts.Select(draft => draft.Path).Concat(rootInput.InvalidPaths)
                .Concat(rootInput.Origins.Select(origin => origin.Path)),
            path => form.RequiresMaskingAt(path, literal: true), original: rootOriginal, retained: rootRetained, 0);
        RetireRootOmissions(rootOriginal: rootOriginal, rootRetained: rootRetained, retiredOmissions);
        editing.Omitted.RemoveWhere(path => retiredOmissions.Contains(path.Segments.ToArray()));
        rootInput.DraftTexts.RemoveAll(draft => rootDrafts.Contains(draft.Path));
        rootInput.InvalidPaths.RemoveAll(rootDrafts.Contains);
        rootInput.Origins.RemoveAll(origin => rootOrigins.Contains(origin.Path));
        editing.Root.Clear();
        foreach ((string name, JsonNode? value) in rootRetained)
            editing.Root.Add(name, JsonSerializer.SerializeToElement(value));
    }

    private void RetireRootOmissions(JsonObject rootOriginal, JsonObject rootRetained, HashSet<string[]> retiredOmissions)
    {
        foreach (DefinitionPath omitted in editing.Omitted.Where(path =>
                     path.Segments.Count > 0 && !index.FieldIdsByName.ContainsKey(path.Segments[0])))
        {
            string[] segments = omitted.Segments.ToArray();
            if (form.RequiresMaskingAt(segments, literal: true) ||
                segments.Length > 1 && DefinitionFormRetiredPaths.Vanished(original: rootOriginal, retained: rootRetained, segments, 0) ||
                !form.TryRootMetadata([segments[0]], out _, out _, out _))
                retiredOmissions.Add(segments);
        }
    }

    internal void RevokeSecrets()
    {
        foreach (DefinitionFieldInput field in editing.Fields)
        {
            field.ClearDeniedDrafts(form.CanMutate);
            if (field.Value is not { } value)
            {
                if (field.Definition.Sensitivity == FieldSensitivity.Secret) field.Clear();
                continue;
            }
            JsonNode? retained = DefinitionSecretPolicy.RemoveSecrets(field.Definition.Node,
                JsonNode.Parse(value.GetRawText()), DefinitionSecretPolicy.IsSecret(form.Definition.Configuration));
            if (retained is null) field.Clear();
            else field.RetainValue(JsonSerializer.SerializeToElement(retained));
        }
        JsonNode? root = DefinitionSecretPolicy.RemoveSecrets(form.Definition.Configuration,
            JsonSerializer.SerializeToNode(editing.Root));
        editing.Root.Clear();
        if (root is JsonObject mapping)
            foreach ((string name, JsonNode? value) in mapping)
                editing.Root.Add(name, JsonSerializer.SerializeToElement(value));
        editing.RootInput.DraftTexts.RemoveAll(draft => !form.CanMutate(draft.Path));
        editing.RootInput.InvalidPaths.RemoveAll(path => !form.CanMutate(path));
    }
}
