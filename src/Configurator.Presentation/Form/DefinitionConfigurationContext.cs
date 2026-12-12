namespace Configurator.Presentation;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;

public sealed partial class DefinitionFormModel
{

    public DefinitionConfigurationContext? ConfigurationContext => _lifetime.ContextSelection.ConfigurationContext;
    public IReadOnlyList<DefinitionDeploymentRecipe> ConfigurationRecipes => _lifetime.ContextSelection.ConfigurationRecipes;
    public IReadOnlyList<DefinitionDeploymentScope> ConfigurationScopes => _lifetime.ContextSelection.ConfigurationScopes;
    public IReadOnlyList<ArtifactDefinition> EligibleArtifacts => _lifetime.ContextSelection.EligibleArtifacts;

    /// <summary>Accepts a compatible pair as one input edit. Clients resolve pending document edits first.</summary>
    public bool SelectConfigurationContext(string recipeId, string scopeId, long? expectedInputRevision = null) =>
        _lifetime.ContextSelection.SelectConfigurationContext(recipeId: recipeId, scopeId: scopeId, expectedInputRevision);
    internal bool IsConfigurationSelector(IReadOnlyList<string> path, DefinitionValidationResult? validation = null) =>
        _lifetime.ContextSelection.IsConfigurationSelector(path, validation);
    internal bool IsConfigurationSelectorRoot(DefinitionFieldId fieldId, DefinitionValidationResult? validation = null) =>
        _lifetime.ContextSelection.IsConfigurationSelectorRoot(fieldId, validation);

    private sealed class ContextSelectionCommands(FormLifetime lifetime)
    {
        internal DefinitionConfigurationContext? ConfigurationContext => lifetime.Form.Validate().ConfigurationContext;
        internal IReadOnlyList<DefinitionDeploymentRecipe> ConfigurationRecipes => lifetime.Form.Definition.Deployment?.Recipes ?? [];
        internal IReadOnlyList<DefinitionDeploymentScope> ConfigurationScopes
        {
            get
            {
                string? recipeId = ConfigurationContext?.RecipeId;
                return ConfigurationRecipes.FirstOrDefault(recipe => recipe.Id == recipeId)?.Scopes ?? [];
            }
        }
        internal IReadOnlyList<ArtifactDefinition> EligibleArtifacts
        {
            get
            {
                DefinitionValidationResult validation = lifetime.Form.Validate();
                IReadOnlyList<string>? ids = validation.ConfigurationContext?.EligibleArtifactIds;
                if (ids is null && lifetime.Form.Definition.Presentation?.OutputSelector is { } selector)
                    ids = validation.TryGetEffectiveValue(selector.Location, out JsonElement task)
                        ? selector.Options.FirstOrDefault(option => task.ValueKind == JsonValueKind.String && option.Value == task.GetString())?.ArtifactIds ?? []
                        : [];
                return ids is null ? lifetime.Form.Definition.Artifacts
                    : Array.AsReadOnly(lifetime.Form.Definition.Artifacts.Where(artifact => ids.Contains(artifact.Id, StringComparer.Ordinal)).ToArray());
            }
        }

        internal bool SelectConfigurationContext(string recipeId, string scopeId, long? expectedInputRevision = null)
        {
            ArgumentNullException.ThrowIfNull(recipeId);
            ArgumentNullException.ThrowIfNull(scopeId);
            using var mutation = lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionSelectContext", locale: lifetime.Form.Locale));
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            if (expectedInputRevision is { } expected && expected != lifetime.Form.InputRevision)
                return false;
            if (lifetime.Form.Definition.Deployment is not { } deployment || ConfigurationContext is null ||
                !deployment.Recipes.Any(recipe => recipe.Id == recipeId && recipe.Scopes.Any(scope => scope.Id == scopeId)))
                return false;

            DefinitionPath recipePath = deployment.RecipePath;
            DefinitionPath scopePath = deployment.ScopePath;

            var values = ContextSelection(recipePath, recipeId, scopePath, scopeId);
            if (values is null) return false;
            AdoptContextSelection(values, recipePath: recipePath, scopePath: scopePath);
            return true;
        }

        private Dictionary<string, JsonElement>? ContextSelection(DefinitionPath recipePath, string recipeId,
            DefinitionPath scopePath, string scopeId)
        {
            AnswerSnapshot original = lifetime.Form.Snapshot();
            var values = original.Values.ToDictionary();
            if (!TryWriteContextScalar(values, recipePath, recipeId) ||
                !TryWriteContextScalar(values, scopePath, scopeId))
                return null;

            try
            {
                var candidate = new AnswerSnapshot(lifetime.Form.InputRevision, values,
                    original.Omitted.Where(path => !path.IsPrefixOf(recipePath) && !path.IsPrefixOf(scopePath)));
                return DefinitionScopeResolver.Resolve(lifetime.Form.Definition, candidate) is { IsReady: true } ? values : null;
            }
            catch (DefinitionException) { return null; }
        }

        private void AdoptContextSelection(Dictionary<string, JsonElement> values, DefinitionPath recipePath, DefinitionPath scopePath)
        {
            DefinitionAcceptedEditingState replacement = lifetime.Editing.Capture();
            var changed = new List<int>(2);
            string[] targetRoots = new[] { recipePath.Segments[0], scopePath.Segments[0] }
                .Distinct(StringComparer.Ordinal).ToArray();
            foreach (string rootName in targetRoots)
            {
                int index = FindContextRoot(rootName);
                if (index < 0) continue;

                changed.Add(index);
                DefinitionFieldInput field = lifetime.Form.Fields[index];
                DefinitionFieldState input = replacement.Inputs[index];
                input.Retire();
                JsonElement updatedRoot = values[rootName].Clone();
                input.Value = updatedRoot;
                input.Text = updatedRoot.ValueKind == JsonValueKind.String ? updatedRoot.GetString()! : updatedRoot.GetRawText();

                if (recipePath.Segments[0] == rootName)
                    RecordContextSelectionOrigin(input, field.Definition.Id.ToString(), recipePath);
                if (scopePath.Segments[0] == rootName)
                    RecordContextSelectionOrigin(input, field.Definition.Id.ToString(), scopePath);
                replacement.Omitted.RemoveWhere(path => path.IsPrefixOf(recipePath) || path.IsPrefixOf(scopePath));
            }
            DefinitionFieldState[] retired = changed.Select(lifetime.Editing.Input).ToArray();
            lifetime.Editing.Adopt(replacement);
            foreach (DefinitionFieldState input in retired) input.Retire();
            lifetime.PublishInput();
            foreach (int index in changed) lifetime.Form.Fields[index].NotifyDocumentChanged();
        }

        private int FindContextRoot(string name)
        {
            for (int index = 0; index < lifetime.Form.Fields.Count; index++)
                if (lifetime.Form.Fields[index].Definition.Name == name) return index;
            return -1;
        }

        private static bool TryWriteContextScalar(Dictionary<string, JsonElement> values, DefinitionPath path, string scalarValue)
        {
            if (path.Segments.Count == 1)
            {
                values[path.Segments[0]] = JsonSerializer.SerializeToElement(scalarValue);
                return true;
            }

            string rootName = path.Segments[0];
            JsonObject rootObject = values.TryGetValue(rootName, out JsonElement existing) && existing.ValueKind == JsonValueKind.Object
                ? JsonNode.Parse(existing.GetRawText()) as JsonObject ?? new JsonObject()
                : new JsonObject();

            JsonObject cursor = rootObject;
            for (int index = 1; index < path.Segments.Count - 1; index++)
            {
                string segment = path.Segments[index];
                if (cursor[segment] is not JsonObject next)
                {
                    next = new JsonObject();
                    cursor[segment] = next;
                }
                cursor = next;
            }
            cursor[path.Segments[^1]] = scalarValue;
            values[rootName] = JsonSerializer.SerializeToElement(rootObject);
            return true;
        }

        private static void RecordContextSelectionOrigin(DefinitionFieldState input, string fieldId, DefinitionPath target)
        {
            if (input.Origin == DefinitionAnswerOrigin.Omitted || target.Segments.Count == 1)
                input.Origin = DefinitionAnswerOrigin.Explicit;
            string[] originPath = target.Segments.Count == 1
                ? [fieldId]
                : new[] { fieldId }.Concat(target.Segments.Skip(1)).ToArray();
            input.Origins.RemoveAll(existing => existing.Path.SequenceEqual(originPath));
            input.Origins.Add((originPath, DefinitionAnswerOrigin.Explicit));
            if (target.Segments.Count > 1)
            {
                input.Origins.RemoveAll(existing => existing.Path.SequenceEqual([fieldId]));
                input.Origins.Add(([fieldId], DefinitionAnswerOrigin.Explicit));
            }
        }

        internal bool IsConfigurationSelector(IReadOnlyList<string> path, DefinitionValidationResult? validation = null)
        {
            if (path.Count != 1) return false;
            return lifetime.Index!.FindFieldId(path[0]) is { } id && IsConfigurationSelectorRoot(id, validation);
        }

        internal bool IsConfigurationSelectorRoot(DefinitionFieldId fieldId, DefinitionValidationResult? validation = null)
        {
            if (lifetime.Form.Definition.Deployment is not { } deployment ||
                (validation ?? lifetime.Form.Validate()).ConfigurationContext is null ||
                !lifetime.Index!.FieldPositions.TryGetValue(fieldId, out int position))
                return false;
            string name = lifetime.Form.Fields[position].Definition.Name;
            return name == deployment.RecipePath.Segments[0] || name == deployment.ScopePath.Segments[0];
        }
    }
}
