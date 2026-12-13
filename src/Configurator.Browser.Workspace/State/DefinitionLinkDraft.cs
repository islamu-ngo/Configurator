namespace Configurator.Browser.State;

/// <summary>Untrusted selector input. Only the route may request admission of a parsed pointer.</summary>
public sealed record DefinitionLinkDraft
{
    public string SourceText { get; init; } = string.Empty;
    public string Digest { get; init; } = string.Empty;
    public string AppVersion { get; init; } = string.Empty;
    public string Entry { get; init; } = string.Empty;
    public string Locale { get; init; } = string.Empty;

    internal static DefinitionLinkDraft FromPointer(BrowserDefinitionPointer pointer) => new()
    {
        SourceText = pointer.Source.AbsoluteUri,
        Digest = pointer.Digest ?? string.Empty,
        AppVersion = pointer.AppVersion ?? string.Empty,
        Entry = pointer.Entry ?? string.Empty,
        Locale = pointer.Locale ?? string.Empty
    };

    internal BrowserDefinitionPointer Parse()
    {
        string fragment = "#src=" + Uri.EscapeDataString(SourceText.Trim());
        var selectors = new[] { ("digest", Digest), ("appVersion", AppVersion), ("entry", Entry), ("locale", Locale) };
        foreach ((string name, string value) in selectors)
            if (!string.IsNullOrWhiteSpace(value)) fragment += "&" + name + "=" + Uri.EscapeDataString(value.Trim());
        return BrowserDefinitionPointer.Parse(fragment);
    }

    public override string ToString() => nameof(DefinitionLinkDraft);
}
