namespace Configurator.Browser.Models;

using System.Collections.Frozen;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Presentation;

/// <summary>Captures the exact admitted document, not a mutable registry lookup.</summary>
internal sealed record BrowserLaunchSelection
{
    public required Definition Definition { get; init; }
    public required string Entry { get; init; }
    public required string Locale { get; init; }
    public required bool EntryExplicit { get; init; }
    public string Mode { get; init; } = "fresh";

    internal static IReadOnlySet<string> EditingCapabilities { get; } = new[]
    {
        "predicate.compare", "predicate.item", "predicate.reference", "predicate.root",
        "projection.copy", "projection.dotenv-compound", "projection.index", "projection.list",
        "projection.literal", "projection.object", "projection.omit", "projection.repeat", "relationship.constraints",
        "relationship.presence",
        "schema.array", "schema.boolean", "schema.bounds", "schema.const", "schema.enum", "schema.integer",
        "schema.notBlank", "schema.nullable", "schema.number", "schema.object", "schema.string",
        "schema.uniqueBy", "schema.map", "schema.variant", "schema.localRef", "schema.multipleOf",
        "schema.uniqueItems", "schema.secret", "schema.literalAffixes", "schema.urlOptions",
        "schema.isoDate", "schema.isoDateTime", "schema.ianaTimezone",
        "values.initial", "values.suggested", "values.suggested-from", "values.expression", "projection.derive",
        "presentation.next-actions", "presentation.tags",
        "deployment.scope", "environment.docker-run", "environment.compose"
    }.ToFrozenSet(StringComparer.Ordinal);

    // Prep-only semantics must not implicitly expand what public launch links admit.
    internal static IReadOnlySet<string> LocalEnvSchemaCapabilities { get; } = EditingCapabilities.Concat(
        ["projection.derive", "projection.dotenv-compound", "values.expression"]).ToFrozenSet(StringComparer.Ordinal);

    public static BrowserLaunchSelection Resolve(
        DefinitionRegistry registry, string familyId, string query)
    {
        if (!Guid.TryParseExact(input: familyId, format: "D", out Guid family)
            || family == Guid.Empty || family.ToString("D") != familyId)
            throw new BrowserLaunchException("family-invalid");
        if (query.Length > 1024 || query.Contains('#', StringComparison.Ordinal))
            throw new BrowserLaunchException("query-invalid");
        if (query.StartsWith('?')) query = query[1..];
        var selectors = query.Length == 0 ? new Dictionary<string, string>(StringComparer.Ordinal)
            : BrowserLaunchParameters.ReadQuery(query);
        return Select(ResolveDefinition(registry, family, selectors), selectors);
    }

    private static Definition ResolveDefinition(DefinitionRegistry registry, Guid family, Dictionary<string, string> selectors)
    {
        ArtifactDigest? digest = null;
        if (selectors.TryGetValue("digest", out string? suppliedDigest))
        {
            if (!ArtifactDigest.TryParse(suppliedDigest, out var parsed))
                throw new BrowserLaunchException("digest-invalid");
            digest = parsed;
        }
        try
        {
            return registry.Resolve(family, selectors.GetValueOrDefault("appVersion"), digest);
        }
        catch (DefinitionException exception)
        {
            throw new BrowserLaunchException(exception.Code);
        }
    }

    private static BrowserLaunchSelection Select(Definition definition, Dictionary<string, string> selectors)
    {
        if (definition.Preparation.RequiredCapabilities.Any(capability => !EditingCapabilities.Contains(capability)))
            throw new BrowserLaunchException("capability-unsupported");
        string entry = selectors.GetValueOrDefault("entry") ?? definition.EntryPoints[0];
        string locale = selectors.GetValueOrDefault("locale") ?? definition.Preparation.Localization.DefaultLocale;
        string mode = selectors.GetValueOrDefault("mode") ?? "fresh";
        if (!definition.EntryPoints.Contains(entry, StringComparer.Ordinal))
            throw new BrowserLaunchException("entry-unknown");
        if (!definition.Preparation.Locales.Contains(locale, StringComparer.Ordinal))
            throw new BrowserLaunchException("locale-unsupported");
        return new BrowserLaunchSelection
        {
            Definition = definition,
            Entry = entry,
            Locale = locale,
            EntryExplicit = selectors.ContainsKey("entry"),
            Mode = mode
        };
    }
}
