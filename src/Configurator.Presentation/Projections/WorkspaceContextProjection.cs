namespace Configurator.Presentation;

using System.Collections.ObjectModel;
using System.Globalization;
using Configurator.Core.Definitions;

public sealed record WorkspaceContextProjection
{
    public required string RecipeId { get; init; }
    public required string RecipeTitle { get; init; }
    public required string ScopeId { get; init; }
    public required string ScopeTitle { get; init; }
    public required IReadOnlyList<string> ComponentTitles { get; init; }
    public required IReadOnlyList<string> ArtifactFileNames { get; init; }
    public string Summary => $"{RecipeTitle} · {ScopeTitle}";

    internal static WorkspaceContextProjection? Create(
        PreparationDefinition definition, string locale,
        DefinitionConfigurationContext? context,
        IReadOnlyList<ArtifactDefinition> eligibleArtifacts)
    {
        if (context is not { RecipeId: { } recipeId, ScopeId: { } scopeId } ||
            definition.Deployment is not { } deployment)
            return null;

        int recipeIndex = IndexOf(deployment.Recipes, recipeId, static recipe => recipe.Id);
        if (recipeIndex < 0) return null;
        DefinitionDeploymentRecipe recipe = deployment.Recipes[recipeIndex];
        int scopeIndex = IndexOf(recipe.Scopes, scopeId, static scope => scope.Id);
        if (scopeIndex < 0) return null;
        DefinitionDeploymentScope scope = recipe.Scopes[scopeIndex];

        string recipePath = "/deployment/recipes/" + recipeIndex.ToString(CultureInfo.InvariantCulture);
        string recipeTitle = definition.Localization.Text(locale: locale, schemaPath: recipePath + "/title", baseText: recipe.Title)!;
        string scopeTitle = definition.Localization.Text(locale: locale,
            schemaPath: recipePath + "/scopes/" + scopeIndex.ToString(CultureInfo.InvariantCulture) + "/title", baseText: scope.Title)!;

        ReadOnlyCollection<string> componentTitles = LocalizeComponents(definition.Localization, locale, deployment, scope);
        string[] artifactFileNames = eligibleArtifacts.Select(artifact => artifact.FileName).ToArray();
        return new WorkspaceContextProjection
        {
            RecipeId = recipeId,
            RecipeTitle = recipeTitle,
            ScopeId = scopeId,
            ScopeTitle = scopeTitle,
            ComponentTitles = componentTitles,
            ArtifactFileNames = Array.AsReadOnly(artifactFileNames)
        };
    }

    private static ReadOnlyCollection<string> LocalizeComponents(
        DefinitionLocalization localization, string locale, DefinitionDeployment deployment, DefinitionDeploymentScope scope)
    {
        var titles = new List<string>(scope.ComponentIds.Count);
        foreach (string componentId in scope.ComponentIds)
        {
            int index = IndexOf(deployment.Components, componentId, static component => component.Id);
            if (index < 0) continue;
            titles.Add(localization.Text(locale: locale,
                schemaPath: "/deployment/components/" + index.ToString(CultureInfo.InvariantCulture) + "/title",
                baseText: deployment.Components[index].Title)!);
        }
        return Array.AsReadOnly(titles.ToArray());
    }

    private static int IndexOf<T>(IReadOnlyList<T> items, string id, Func<T, string> selectId)
    {
        for (int index = 0; index < items.Count; index++)
            if (selectId(items[index]) == id) return index;
        return -1;
    }
}
