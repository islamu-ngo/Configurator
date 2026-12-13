namespace Configurator.Browser.Components.Editors;

using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;

public partial class ConfigurationEditor
{
    private long _contextChoiceKey;
    private ElementReference _contextControl;
    private string? _developerArtifactId;
    private long _developerDestinationKey;
    private ElementReference _developerDestinationControl;

    private sealed class DeploymentSelection(ConfigurationEditor editor)
    {
        public async Task ChangeRecipeAsync(ChangeEventArgs args)
        {
            if (args.Value is string recipe && editor.CurrentForm?.ConfigurationContext?.ScopeId is { } scope)
                await SelectContextAsync(recipe: recipe, scope: scope).ConfigureAwait(continueOnCapturedContext: true);
        }

        public async Task ChangeScopeAsync(ChangeEventArgs args)
        {
            if (args.Value is string scope && editor.CurrentForm?.ConfigurationContext?.RecipeId is { } recipe)
                await SelectContextAsync(recipe: recipe, scope: scope).ConfigureAwait(continueOnCapturedContext: true);
        }

        public async Task SelectContextAsync(string recipe, string scope)
        {
            DefinitionFormModel? form = editor.CurrentForm;
            if (editor._disposed || !editor._authority.Ready || form is null) return;
            bool resolved = await editor.ResolvePendingAsync().ConfigureAwait(continueOnCapturedContext: true);
            ++editor._contextChoiceKey;
            if (editor._disposed || !editor._authority.Ready || !ReferenceEquals(objA: form, objB: editor.CurrentForm)) return;
            if (!resolved) { editor._focus.RequestFocus(FocusTarget.Context); return; }
            if (!form.SelectConfigurationContext(recipeId: recipe, scopeId: scope))
            {
                editor._status = new(code: "deployment-context-invalid", resourceKey: "ContextSelectionRejectedStatus");
                editor._focus.RequestFocus(FocusTarget.Context);
                return;
            }
            editor.RetireDeveloper();
            editor._selectedSection = null;
            editor._stages.SelectWorkflowStage(WorkspaceStage.Configure);
            editor._focus.RequestFocus(FocusTarget.Context);
            editor._status = new(code: "deployment-context-changed", resourceKey: "ContextSelectionChangedStatus");
        }

        public string RecipeTitle(DefinitionDeploymentRecipe recipe)
        {
            int index = editor.CurrentForm!.ConfigurationRecipes.ToList().FindIndex(item => item.Id == recipe.Id);
            return editor.CurrentForm.LocalizedText(DefinitionPath.FromSegments(["deployment", "recipes", index.ToString(System.Globalization.CultureInfo.InvariantCulture), "title"]), recipe.Title)!;
        }

        public string ScopeTitle(DefinitionDeploymentRecipe recipe, DefinitionDeploymentScope scope)
        {
            int recipeIndex = editor.CurrentForm!.ConfigurationRecipes.ToList().FindIndex(item => item.Id == recipe.Id);
            int scopeIndex = recipe.Scopes.ToList().FindIndex(item => item.Id == scope.Id);
            return editor.CurrentForm.LocalizedText(DefinitionPath.FromSegments(["deployment", "recipes", recipeIndex.ToString(System.Globalization.CultureInfo.InvariantCulture), "scopes", scopeIndex.ToString(System.Globalization.CultureInfo.InvariantCulture), "title"]), scope.Title)!;
        }

        public ArtifactDefinition[] DeveloperArtifacts =>
            editor.CurrentForm!.EligibleArtifacts.Where(artifact => artifact.Format == DefinitionArtifactFormat.Dotenv).ToArray();

        public string? DeveloperArtifactId
        {
            get
            {
                ArtifactDefinition[] artifacts = DeveloperArtifacts;
                return artifacts.FirstOrDefault(artifact => artifact.Id == editor._developerArtifactId)?.Id
                    ?? artifacts.FirstOrDefault(artifact => artifact.Id == editor.CurrentForm!.ConfigurationContext?.PrimaryArtifactId)?.Id
                    ?? (artifacts.Length == 1 ? artifacts[0].Id : null);
            }
        }

        public async Task ChangeDeveloperDestinationAsync(ChangeEventArgs args)
        {
            DefinitionFormModel? form = editor.CurrentForm;
            if (args.Value is not string id || editor._disposed || !editor._authority.Ready || form is null) return;
            bool resolved = await editor.ResolvePendingAsync().ConfigureAwait(continueOnCapturedContext: true);
            ++editor._developerDestinationKey;
            if (editor._disposed || !editor._authority.Ready || !ReferenceEquals(objA: form, objB: editor.CurrentForm)) return;
            editor._focus.RequestFocus(FocusTarget.DeveloperDestination);
            if (!resolved || !DeveloperArtifacts.Any(artifact => artifact.Id == id)) return;
            editor.RetireDeveloper();
            editor._developerArtifactId = id;
        }
    }
}
