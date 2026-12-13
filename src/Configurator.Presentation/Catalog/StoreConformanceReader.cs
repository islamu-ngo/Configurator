namespace Configurator.Presentation.Store;

using System.Globalization;
using System.Text.Json;
using Configurator.Core;
using static StoreIndexJson;

internal static class StoreConformanceReader
{
    private static readonly string[] ForgedAuthorityPhrases =
    [
        "cryptographically signed",
        "signed release",
        "grants apply",
        "grants target apply",
        "publisher authenticated",
        "authenticates the publisher"
    ];

    internal static DefinitionStoreConformance Parse(JsonElement element, string latestRevisionDigest)
    {
        RequireMembers(element,
            requiredNames: ["evidenceKind", "definitionDigest", "engineVersion", "recordedAt", "claimBoundary"],
            optionalNames: ["fixtureDigest"]);

        string evidenceKind = ReadStringProperty(element, "evidenceKind", 32, trimmed: true);
        if (evidenceKind is not ("format-only" or "fixture-verified" or "target-runtime-verified"))
            throw InvalidIndex();

        string definitionDigest = ReadStringProperty(element, "definitionDigest", 64, trimmed: true);
        if (!ArtifactDigest.TryParse(definitionDigest, out ArtifactDigest parsedDefDigest)
            || parsedDefDigest.Value != definitionDigest
            || !string.Equals(a: definitionDigest, b: latestRevisionDigest, StringComparison.Ordinal))
            throw InvalidIndex();

        string? fixtureDigest = ReadFixtureDigest(element, evidenceKind);

        string engineVersion = ReadStringProperty(element, "engineVersion", 64, trimmed: true);
        string recordedAt = ReadStringProperty(element, "recordedAt", 32, trimmed: true);
        if (!DateOnly.TryParseExact(s: recordedAt, format: "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            && !DateTimeOffset.TryParseExact(input: recordedAt, format: "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _))
            throw InvalidIndex();

        string claimBoundary = ReadClaimBoundary(element);

        return new DefinitionStoreConformance
        {
            EvidenceKind = evidenceKind,
            DefinitionDigest = definitionDigest,
            FixtureDigest = fixtureDigest,
            EngineVersion = engineVersion,
            RecordedAt = recordedAt,
            ClaimBoundary = claimBoundary
        };
    }

    private static string? ReadFixtureDigest(JsonElement element, string evidenceKind)
    {
        string? fixtureDigest = null;
        if (element.TryGetProperty("fixtureDigest", out JsonElement fixtureElement))
        {
            fixtureDigest = ReadString(fixtureElement, 64, trimmed: true);
            if (!ArtifactDigest.TryParse(fixtureDigest, out ArtifactDigest parsedFixtureDigest)
                || parsedFixtureDigest.Value != fixtureDigest)
                throw InvalidIndex();
        }
        else if (evidenceKind == "fixture-verified")
        {
            throw InvalidIndex();
        }
        return fixtureDigest;
    }

    private static string ReadClaimBoundary(JsonElement element)
    {
        string claimBoundary = ReadStringProperty(element, "claimBoundary", 512, trimmed: true);
        if (claimBoundary.Length < 16)
            throw InvalidIndex();
        foreach (string phrase in ForgedAuthorityPhrases)
            if (claimBoundary.Contains(phrase, StringComparison.OrdinalIgnoreCase))
                throw InvalidIndex();
        return claimBoundary;
    }
}
