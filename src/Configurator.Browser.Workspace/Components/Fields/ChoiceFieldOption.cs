namespace Configurator.Browser.Components.Fields;

/// <summary>One declared enumeration member rendered by a choice widget; <paramref name="Identity"/> is its ordinal, never a label.</summary>
public sealed record ChoiceFieldOption(string Identity, string Value, string Title, string? Explanation);
