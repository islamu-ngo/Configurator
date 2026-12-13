namespace Configurator.Terminal.Views.Windows;

using System.Globalization;
using System.Text;
using Configurator.Core.Definitions;
using Configurator.Terminal.Operations;
using Configurator.Terminal.Presenters;
using Configurator.Terminal.Resources;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

internal sealed class TerminalConfigurationChoices(TerminalWindow window, TerminalArtifactOperation operation,
    TerminalEditorNavigation navigation)
{
    private readonly List<(DefinitionDeploymentRecipe Recipe, DefinitionDeploymentScope Scope,
        DefinitionPath RecipeTitle, DefinitionPath ScopeTitle, Button Button)> _configurationChoices = [];

    internal View[] CreateConfigurationChoices()
    {
        var recipes = operation.Form.ConfigurationRecipes;
        for (int recipeIndex = 0; recipeIndex < recipes.Count; recipeIndex++)
        {
            DefinitionDeploymentRecipe recipe = recipes[recipeIndex];
            for (int scopeIndex = 0; scopeIndex < recipe.Scopes.Count; scopeIndex++)
            {
                DefinitionDeploymentScope scope = recipe.Scopes[scopeIndex];
                Button choice = window.Buttons.Create("Configuration", x: 0, y: 2 + _configurationChoices.Count,
                    () => SelectConfigurationContext(recipeId: recipe.Id, scopeId: scope.Id));
                choice.HotKeySpecifier = (Rune)0xffff;
                string recipePosition = recipeIndex.ToString(CultureInfo.InvariantCulture);
                _configurationChoices.Add((recipe, scope,
                    DefinitionPath.FromSegments(["deployment", "recipes", recipePosition, "title"]),
                    DefinitionPath.FromSegments(["deployment", "recipes", recipePosition, "scopes",
                        scopeIndex.ToString(CultureInfo.InvariantCulture), "title"]), choice));
            }
        }
        return _configurationChoices.Select(choice => (View)choice.Button).ToArray();
    }

    internal void RefreshConfigurationChoices()
    {
        var form = operation.Form;
        DefinitionConfigurationContext? context = form.ConfigurationContext;
        bool visible = !window.TooSmall && context is not null &&
            window.ActiveStage == TerminalWorkbenchStage.Configure;
        foreach (var choice in _configurationChoices)
        {
            bool selected = context?.RecipeId == choice.Recipe.Id && context.ScopeId == choice.Scope.Id;
            choice.Button.Text = TerminalDisplayText.SingleLine(window.LocalizedText(selected ? "Selected" : "Configuration") + ": "
                + form.LocalizedText(choice.RecipeTitle, choice.Recipe.Title) + " / "
                + form.LocalizedText(choice.ScopeTitle, choice.Scope.Title));
            choice.Button.Visible = visible;
            choice.Button.Enabled = !selected && !operation.IsPublishing && !window.Lifetime.IsClosing;
        }
    }

    private void SelectConfigurationContext(string recipeId, string scopeId)
    {
        if (operation.IsPublishing || !window.CommitField()) return;
        if (!operation.Form.SelectConfigurationContext(recipeId: recipeId, scopeId: scopeId)) { window.Status("DraftInvalid"); return; }
        window.Import.CancelImport();
        navigation.MoveToBoundary(TerminalFieldBoundary.First);
        window.ShowField(preserveLocation: false);
        window.Status("InputChanged");
    }
}
