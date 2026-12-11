namespace Configurator.Core.Definitions;

public sealed record DefinitionGuidanceLink(string Title, Uri Url)
{
    // Link identity includes the authored spelling and fragment, not just the normalized URI.
    public bool Equals(DefinitionGuidanceLink? other) =>
        other is not null && string.Equals(Title, other.Title, StringComparison.Ordinal)
        && string.Equals(Url?.OriginalString, other.Url?.OriginalString, StringComparison.Ordinal);

    public override int GetHashCode() => HashCode.Combine(Title, Url?.OriginalString);
}
