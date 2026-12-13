namespace Configurator.Desktop.ViewModels.Items;

/// <summary>A declared compatible pair; selection is accepted atomically by Presentation.</summary>
internal sealed record ConfigurationContextChoice(string RecipeId, string ScopeId, string Title);
