namespace Configurator.Browser.Components.Panels;

using Configurator.Presentation;

public sealed record ConfigurationSection(
    string Id,
    string Title,
    DefinitionFormProgress Progress,
    SectionStatusProjection? Status = null);
