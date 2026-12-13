namespace Configurator.Core.Definitions;

using System.Text.Json;

/// <summary>Admitted public deployment choices; selected answers remain workspace-owned.</summary>
public sealed class DefinitionDeployment
{
    internal DefinitionDeployment(JsonElement data, DefinitionPath recipePath, DefinitionPath scopePath,
        IReadOnlyList<DefinitionDeploymentRecipe> recipes)
    {
        RecipePath = recipePath;
        ScopePath = scopePath;
        When = data.TryGetProperty("when", out var when) ? when.Clone() : null;
        Components = Array.AsReadOnly(data.GetProperty("components").EnumerateArray().Select(item => new DefinitionDeploymentComponent(item)).ToArray());
        Recipes = recipes;
    }
    public DefinitionPath RecipePath { get; }
    public DefinitionPath ScopePath { get; }
    public JsonElement? When { get; }
    public IReadOnlyList<DefinitionDeploymentComponent> Components { get; }
    public IReadOnlyList<DefinitionDeploymentRecipe> Recipes { get; }
}

public sealed class DefinitionDeploymentComponent
{
    internal DefinitionDeploymentComponent(JsonElement data)
    {
        Id = data.GetProperty("id").GetString()!;
        Title = data.GetProperty("title").GetString()!;
        Description = data.TryGetProperty("description", out var text) ? text.GetString() : null;
    }
    public string Id { get; }
    public string Title { get; }
    public string? Description { get; }
}

public sealed class DefinitionDeploymentRecipe
{
    internal DefinitionDeploymentRecipe(JsonElement data, IReadOnlyList<DefinitionDeploymentScope> scopes)
    {
        Id = data.GetProperty("id").GetString()!;
        Title = data.GetProperty("title").GetString()!;
        Description = data.TryGetProperty("description", out var text) ? text.GetString() : null;
        Scopes = scopes;
    }
    public string Id { get; }
    public string Title { get; }
    public string? Description { get; }
    public IReadOnlyList<DefinitionDeploymentScope> Scopes { get; }
}

public sealed class DefinitionDeploymentScope
{
    internal DefinitionDeploymentScope(JsonElement data, IReadOnlyList<DefinitionPath> prerequisitePaths)
    {
        Id = data.GetProperty("id").GetString()!;
        Title = data.GetProperty("title").GetString()!;
        Description = data.TryGetProperty("description", out var text) ? text.GetString() : null;
        ComponentIds = Strings(data, "componentIds");
        ArtifactIds = Strings(data, "artifactIds");
        PrimaryArtifactId = data.TryGetProperty("primaryArtifactId", out var primary) ? primary.GetString() : null;
        PrerequisitePaths = prerequisitePaths;
    }
    public string Id { get; }
    public string Title { get; }
    public string? Description { get; }
    public IReadOnlyList<string> ComponentIds { get; }
    public IReadOnlyList<string> ArtifactIds { get; }
    public string? PrimaryArtifactId { get; }
    public IReadOnlyList<DefinitionPath> PrerequisitePaths { get; }
    private static IReadOnlyList<string> Strings(JsonElement data, string name) => data.TryGetProperty(name, out var array)
        ? Array.AsReadOnly(array.EnumerateArray().Select(item => item.GetString()!).ToArray()) : Array.Empty<string>();
}
