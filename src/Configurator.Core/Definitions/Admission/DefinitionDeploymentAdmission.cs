namespace Configurator.Core.Definitions;

using System.Collections.ObjectModel;
using System.Text.Json;
using static Configurator.Core.Definitions.DefinitionAdmission;

internal static class DefinitionDeploymentAdmission
{
    internal static void ValidateArtifactUsage(JsonElement artifact, SortedSet<string> capabilities)
    {
        if (artifact.TryGetProperty("title", out var title)) Text(title, 256);
        if (artifact.TryGetProperty("description", out var description)) Text(description, 4096);
        if (artifact.TryGetProperty("consumerIds", out var consumers))
            foreach (string consumer in DeploymentStrings(consumers, 64)) DeploymentIdentifier(consumer);
        bool dotenv = artifact.GetProperty("format").GetString() == "dotenv";
        string? dialect = null;
        if (artifact.TryGetProperty("environmentDialect", out var dialectValue))
        {
            if (!dotenv) throw new DefinitionException(DefinitionDiagnosticCodes.EnvironmentDialectFormat);
            Choice(artifact, "environmentDialect", "docker-run", "compose");
            dialect = dialectValue.GetString();
            capabilities.Add("environment." + dialect);
        }
        if (artifact.TryGetProperty("surface", out var surface))
        {
            if (!dotenv) throw new DefinitionException(DefinitionDiagnosticCodes.EnvironmentSurfaceFormat);
            Choice(artifact, "surface", "process-environment", "compose-input");
            if ((surface.GetString() == "compose-input") != (dialect == "compose"))
                throw new DefinitionException(DefinitionDiagnosticCodes.EnvironmentDialectSurface);
        }
    }

    internal static DefinitionDeployment Admit(JsonElement deployment, DefinitionNode root, JsonElement artifacts,
        SortedSet<string> capabilities)
    {
        Only(deployment, "recipePointer", "scopePointer", "when", "components", "recipes");
        string recipePointer = deployment.GetProperty("recipePointer").GetString()!;
        string scopePointer = deployment.GetProperty("scopePointer").GetString()!;
        if (recipePointer == scopePointer) throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentSelector);
        DefinitionPath recipePath = DefinitionPath.Parse(recipePointer);
        DefinitionNode recipeSelector = DeploymentSelector(recipePath, root);
        DefinitionPath scopePath = DefinitionPath.Parse(scopePointer);
        DefinitionNode scopeSelector = DeploymentSelector(scopePath, root);
        if (deployment.TryGetProperty("when", out var condition))
        {
            ValidateCondition(condition, root, capabilities);
            CheckBootstrapCondition(condition, root, recipePointer: recipePointer, scopePointer: scopePointer);
        }

        var componentIds = AdmitComponents(deployment.GetProperty("components"));
        var outputs = AdmitConsumers(artifacts, componentIds);
        var recipes = new RecipeCatalog(root, componentIds, outputs);
        var admittedRecipes = recipes.Admit(deployment.GetProperty("recipes"), recipeSelector: recipeSelector, scopeSelector: scopeSelector);
        capabilities.Add("deployment.scope");
        return new(deployment, recipePath: recipePath, scopePath: scopePath, admittedRecipes);
    }

    private static HashSet<string> AdmitComponents(JsonElement components)
    {
        if (components.GetArrayLength() is < 1 or > 64) throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentLimit);
        var componentIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement component in components.EnumerateArray())
        {
            Only(component, "id", "title", "description");
            if (!componentIds.Add(DeploymentMetadata(component))) throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentDuplicate);
        }
        return componentIds;
    }

    private static Dictionary<string, JsonElement> AdmitConsumers(JsonElement artifacts, HashSet<string> componentIds)
    {
        var outputs = artifacts.EnumerateArray().ToDictionary(artifact => artifact.GetProperty("id").GetString()!,
            StringComparer.Ordinal);
        foreach (JsonElement artifact in outputs.Values)
            if (artifact.TryGetProperty("consumerIds", out var consumers))
                foreach (string consumer in DeploymentStrings(consumers, 64))
                    if (!componentIds.Contains(consumer)) throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentReference);
        return outputs;
    }

    /// <summary>Scope IDs are unique per recipe. The prerequisite quota and selector coverage span all recipes.</summary>
    private sealed class RecipeCatalog(DefinitionNode root, HashSet<string> componentIds, Dictionary<string, JsonElement> outputs)
    {
        private readonly HashSet<string> _recipeIds = new(StringComparer.Ordinal);
        private readonly HashSet<string> _allScopeIds = new(StringComparer.Ordinal);
        private int _prerequisites;
        private bool _compatibleDefault;

        internal ReadOnlyCollection<DefinitionDeploymentRecipe> Admit(JsonElement recipes,
            DefinitionNode recipeSelector, DefinitionNode scopeSelector)
        {
            if (recipes.GetArrayLength() is < 1 or > 16) throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentLimit);
            string initialRecipe = recipeSelector.Keywords.GetProperty("x-configurator").GetProperty("initialValue").GetString()!;
            string initialScope = scopeSelector.Keywords.GetProperty("x-configurator").GetProperty("initialValue").GetString()!;
            var admittedRecipes = new List<DefinitionDeploymentRecipe>(recipes.GetArrayLength());
            foreach (JsonElement recipe in recipes.EnumerateArray())
                admittedRecipes.Add(AdmitRecipe(recipe, initialRecipe: initialRecipe, initialScope: initialScope));
            if (!_compatibleDefault || !_recipeIds.SetEquals(recipeSelector.Keywords.GetProperty("enum").EnumerateArray()
                    .Select(value => value.GetString()!))
                || !_allScopeIds.SetEquals(scopeSelector.Keywords.GetProperty("enum").EnumerateArray()
                    .Select(value => value.GetString()!)))
                throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentDefault);
            return admittedRecipes.AsReadOnly();
        }

        private DefinitionDeploymentRecipe AdmitRecipe(JsonElement recipe, string initialRecipe, string initialScope)
        {
            Only(recipe, "id", "title", "description", "scopes");
            string recipeId = DeploymentMetadata(recipe);
            if (!_recipeIds.Add(recipeId)) throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentDuplicate);
            JsonElement scopes = recipe.GetProperty("scopes");
            if (scopes.GetArrayLength() is < 1 or > 16) throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentLimit);
            var scopeIds = new HashSet<string>(StringComparer.Ordinal);
            var admittedScopes = new List<DefinitionDeploymentScope>(scopes.GetArrayLength());
            foreach (JsonElement scope in scopes.EnumerateArray())
                admittedScopes.Add(AdmitScope(scope, scopeIds, recipeId == initialRecipe, initialScope));
            return new(recipe, admittedScopes.AsReadOnly());
        }

        private DefinitionDeploymentScope AdmitScope(JsonElement scope, HashSet<string> scopeIds, bool defaultRecipe, string initialScope)
        {
            Only(scope, "id", "title", "description", "componentIds", "artifactIds", "primaryArtifactId", "prerequisitePointers");
            string scopeId = DeploymentMetadata(scope);
            if (!scopeIds.Add(scopeId)) throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentDuplicate);
            _allScopeIds.Add(scopeId);
            if (defaultRecipe && scopeId == initialScope) _compatibleDefault = true;
            HashSet<string> selectedComponents = DeploymentStrings(scope.GetProperty("componentIds"), 64)
                .ToHashSet(StringComparer.Ordinal);
            if (!selectedComponents.IsSubsetOf(componentIds)) throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentReference);
            string[] selectedArtifacts = DeploymentStrings(scope.GetProperty("artifactIds"), 64);
            foreach (string artifactId in selectedArtifacts)
                ValidateArtifact(artifactId, selectedComponents);
            if (scope.TryGetProperty("primaryArtifactId", out var primary)
                && !selectedArtifacts.Contains(primary.GetString(), StringComparer.Ordinal))
                throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentReference);
            return new(scope, AdmitPrerequisites(scope, root, ref _prerequisites));
        }

        private void ValidateArtifact(string artifactId, HashSet<string> selectedComponents)
        {
            if (!outputs.TryGetValue(artifactId, out JsonElement artifact)
                || !artifact.TryGetProperty("consumerIds", out var consumers)
                || !DeploymentStrings(consumers, 64).All(selectedComponents.Contains))
                throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentConsumers);
            if (artifact.GetProperty("format").GetString() == "dotenv"
                && (!artifact.TryGetProperty("surface", out _) || !artifact.TryGetProperty("environmentDialect", out _)))
                throw new DefinitionException(DefinitionDiagnosticCodes.EnvironmentDestinationRequired);
        }
    }

    private static void CheckBootstrapCondition(JsonElement predicate, DefinitionNode root, string recipePointer, string scopePointer)
    {
        if (predicate.TryGetProperty("operands", out var operands))
        {
            foreach (JsonElement operand in operands.EnumerateArray())
                CheckBootstrapCondition(operand, root, recipePointer: recipePointer, scopePointer: scopePointer);
            return;
        }
        JsonElement reference = predicate.GetProperty("reference");
        string pointer = reference.GetProperty("path").GetString()!;
        if (reference.GetProperty("scope").GetString() != "root" || pointer == recipePointer || pointer == scopePointer)
            throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentSelectorCycle);
        ValidateBootstrapPath(root, pointer);
    }

    private static void ValidateBootstrapPath(DefinitionNode root, string pointer)
    {
        DefinitionNode node = root;
        if (!DeploymentPublic(node)) throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentSelector);
        foreach (string segment in DefinitionPath.Parse(pointer).Segments)
        {
            if (!node.Properties.TryGetValue(segment, out DefinitionNode? child) || !DeploymentPublic(child)
                || child.Keywords.GetProperty("x-configurator").TryGetProperty("applicableWhen", out _))
                throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentSelector);
            node = child;
        }
        if (FieldDefinition.EffectiveSensitivity(node) != FieldSensitivity.Public)
            throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentSelector);
    }

    private static ReadOnlyCollection<DefinitionPath> AdmitPrerequisites(JsonElement scope, DefinitionNode root, ref int total)
    {
        if (!scope.TryGetProperty("prerequisitePointers", out var pointers)) return ReadOnlyCollection<DefinitionPath>.Empty;
        total += pointers.GetArrayLength();
        if (total > 1024) throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentLimit);
        var paths = new List<DefinitionPath>(pointers.GetArrayLength());
        var seen = new HashSet<DefinitionPath>();
        foreach (JsonElement value in pointers.EnumerateArray())
        {
            DefinitionPath path = DefinitionPath.Parse(value.GetString()!);
            if (path.Segments.Count == 0 || !seen.Add(path))
                throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentReference);
            _ = ResolveReferencePath(root, path);
            paths.Add(path);
        }
        return paths.AsReadOnly();
    }

    private static DefinitionNode DeploymentSelector(DefinitionPath path, DefinitionNode root)
    {
        if (!TryStableSelector(root, path, out DefinitionNode? field) || !DeploymentPublic(field)
            || !field.Keywords.TryGetProperty("enum", out var enumeration) || enumeration.GetArrayLength() is < 1 or > 256
            || !field.Keywords.GetProperty("x-configurator").TryGetProperty("initialValue", out var initial)
            || initial.ValueKind != JsonValueKind.String)
            throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentSelector);
        return field;
    }

    private static bool DeploymentPublic(DefinitionNode node) =>
        FieldDefinition.SensitivityOf(node) == FieldSensitivity.Public
        && node.Keywords.TryGetProperty("x-configurator", out var metadata)
        && metadata.TryGetProperty("sensitivity", out var sensitivity) && sensitivity.GetString() == "public"
        && (!node.Keywords.TryGetProperty("readOnly", out var readOnly) || !readOnly.GetBoolean())
        && (!node.Keywords.TryGetProperty("writeOnly", out var writeOnly) || !writeOnly.GetBoolean());

    private static string DeploymentMetadata(JsonElement item)
    {
        string id = DeploymentIdentifier(Text(item.GetProperty("id"), 128));
        Text(item.GetProperty("title"), 256);
        if (item.TryGetProperty("description", out var description)) Text(description, 4096);
        return id;
    }

    private static string DeploymentIdentifier(string id)
    {
        if (id.Length is < 1 or > 128 || !char.IsAsciiLetter(id[0])
            || !id.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_'))
            throw new DefinitionException(DefinitionDiagnosticCodes.DeploymentIdentifier);
        return id;
    }

    private static string[] DeploymentStrings(JsonElement array, int maximum)
    {
        Strings(array, maximum: maximum, textMaximum: 128, nonempty: true);
        return array.EnumerateArray().Select(value => value.GetString()!).ToArray();
    }
}
